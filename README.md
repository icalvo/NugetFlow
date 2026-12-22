# NugetFlow

**Intentional SemVer NuGet publishing** for .NET libraries: a Keep a Changelog gate, an explicit operation state machine (not “guess from commits”), Trusted Publishing (OIDC), plus a local interactive CLI and a reusable GitHub Action.

| Surface | What it is |
| --- | --- |
| **.NET tool** `nugetflow` | Interactive publish from your machine; also CI verbs (`next-version`, `cut-changelog`, `set-csproj-version`) |
| **GitHub Action** | One step: resolve version → cut changelog → set csproj version → pack → push → commit + tag |
| **Config** `.nugetflow.json` | Package id, paths, prerelease label, changelog links — overridable with CLI flags |

Package id on nuget.org: [`Ic.NugetFlow`](https://www.nuget.org/packages/Ic.NugetFlow).  
Action: [`icalvo/NugetFlow`](https://github.com/icalvo/NugetFlow) (pin a `v*` tag).

---

## Why NugetFlow

Most NuGet “release” setups either infer versions from git history (MinVer, GitVersion, conventional commits / semantic-release) or are one-off YAML you copy forever. NugetFlow is built for **maintainers who choose the bump**, keep a real **CHANGELOG**, and want CI and local UX to share the same rules.

### Competitive advantages

| vs… | NugetFlow difference |
| --- | --- |
| **MinVer / Nerdbank.GitVersioning / GitVersion** | Those **compute a version** at build time. They do not cut Keep a Changelog, warn on risky `release`/`minor`/`major` paths, pack/push with OIDC, or give you an interactive “pick the next op” CLI. Use them for continuous versioning; use NugetFlow for **deliberate publishes**. |
| **Conventional commits + git-cliff / semantic-release** | Automatic SemVer from commit messages. Great for fully automated mainline releases; weak when you want **human intent** (ship a beta now, hold the stable, skip a bump). NugetFlow never parses commits for version math. |
| **Hand-rolled Actions + API keys** | NugetFlow’s action uses **NuGet Trusted Publishing** (`NuGet/login` + OIDC). No long-lived nuget.org API key in secrets. |
| **Reusable “pack and push” templates** | Templates rarely encode a **strict SemVer state machine** or **beta consolidation** into the stable changelog section. |
| **`dblock/nuget-package-release` and similar** | Closest peers for “release as code.” NugetFlow’s edge is the **operation vocabulary + Unreleased gate + interactive tool** that triggers and watches the same workflow you use in CI. |

**In short:** you pick `patch-prerelease` / `prerelease` / `release` (etc.); the tool and action refuse illegal transitions; empty Unreleased offers only `release`, while non-empty Unreleased offers all version-valid ops (with red confirmation when `release` folds leftover notes).

---

## Concepts

### Current version

Resolved as the SemVer **maximum** of:

1. Latest version of `packageId` on the NuGet flat container (default nuget.org), and  
2. Highest git tag matching `gitTagPrefix` + `X.Y.Z` or `X.Y.Z-{prereleaseLabel}N`  

If neither exists → `0.0.0`.

Prerelease strings look like `1.2.3-beta01` (`prereleaseLabel` + zero-padded number; width from config).

### Version kinds

| Kind | Shape | Example |
| --- | --- | --- |
| **Release** | `X.Y.Z` | `1.4.2` |
| **Patch prerelease** | `X.Y.Z-labelN` with `Z > 0` | `1.4.3-beta02` |
| **Minor prerelease** | `X.Y.0-labelN` with `Y > 0` | `1.5.0-beta01` |
| **Major prerelease** | `X.0.0-labelN` | `2.0.0-beta01` |

### Changelog rules

Keep a Changelog with `## [Unreleased]`:

- **Prerelease / non-`release` ops:** Unreleased must have bullets; they are moved into `## [version] - date`.
- **`release` (stable):** All `X.Y.Z-{label}*` sections for that core version are **merged by category** into `## [X.Y.Z]`, and those beta footer links are dropped. Any leftover Unreleased bullets are merged in as well (interactive marks that path red and confirms).

Interactive mode: when Unreleased is **empty**, only `release` is offered. When Unreleased **has bullets**, all version-valid operations are offered, including `release`.

**Path to a stable release** (e.g. `0.1.0-beta01` → `0.1.0`):

- Preferred: cut Unreleased into a final `prerelease`, then `release` with empty Unreleased (consolidates all `-beta*` sections).
- Direct: choose `release` while Unreleased still has bullets — those notes are merged into the stable section even though they never shipped in a beta package. Interactive marks this in **red** and asks for confirmation.

---

## SemVer operations (state machine)

Fixed operation names (not configurable — workflows, Action inputs, and docs share the same vocabulary):

| Operation | Meaning |
| --- | --- |
| `patch-prerelease` | From a **release**: start next patch as `-label01` |
| `patch` | From a **release**: ship next patch stable immediately |
| `minor-prerelease` | From a **release**: start next minor as `-label01` |
| `major-prerelease` | From a **release**: start next major as `-label01` |
| `prerelease` | Increment the numbered prerelease (`N` → `N+1`) |
| `promote-minor` | From a **patch** prerelease: promote to next **minor** prerelease `-label01` |
| `promote-major` | From a patch/minor prerelease: promote to next **major** prerelease `-label01` |
| `minor` | From a **release**: ship next minor stable immediately (`X.Y.Z` → `X.(Y+1).0`) |
| `major` | From a **release**: ship next major stable immediately (`X.Y.Z` → `(X+1).0.0`) |
| `release` | Promote to stable release (drop the prerelease label → `X.Y.Z`) |

In the interactive tool, these appear in **red** and require confirmation:

- **`minor` / `major`** — skip a prerelease train (no end-to-end soak before the stable).
- **`release` with Unreleased bullets** — folds notes into the stable changelog that never shipped in a beta package.

Illegal transitions fail (CI) or are omitted from the interactive menu.

```mermaid
stateDiagram-v2
  direction LR

  state "Release (X.Y.Z)" as Rel
  state "Patch prerelease (X.Y.Z-labelN)" as PatchPre
  state "Minor prerelease (X.Y.0-labelN)" as MinorPre
  state "Major prerelease (X.0.0-labelN)" as MajorPre

  [*] --> Rel: 0.0.0 or latest stable

  Rel --> PatchPre: patch-prerelease to X.Y.(Z+1)-label01
  Rel --> Rel: patch to X.Y.(Z+1)
  Rel --> Rel: minor to X.(Y+1).0
  Rel --> Rel: major to (X+1).0.0
  Rel --> MinorPre: minor-prerelease to X.(Y+1).0-label01
  Rel --> MajorPre: major-prerelease to (X+1).0.0-label01

  PatchPre --> PatchPre: prerelease increments N
  PatchPre --> MinorPre: promote-minor to X.(Y+1).0-label01
  PatchPre --> MajorPre: promote-major to (X+1).0.0-label01
  PatchPre --> Rel: release to X.Y.Z

  MinorPre --> MinorPre: prerelease increments N
  MinorPre --> MajorPre: promote-major to (X+1).0.0-label01
  MinorPre --> Rel: release to X.Y.0

  MajorPre --> MajorPre: prerelease increments N
  MajorPre --> Rel: release to X.0.0
```

### Example path

Starting from `1.0.0`:

1. `patch-prerelease` → `1.0.1-beta01` (cut Unreleased into that section)  
2. `prerelease` → `1.0.1-beta02`  
3. Clear Unreleased (or leave it empty after the last prerelease cut)  
4. `release` → `1.0.1` (consolidate `1.0.1-beta*` notes into the stable section)

---

## Installation

### Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) **11** (tool and action default to `net11.0` / `11.0.x`)
- For interactive publish: [GitHub CLI](https://cli.github.com/) (`gh`) authenticated to the repo
- For CI publish: nuget.org [Trusted Publishing](https://aka.ms/nuget/trusted-publishing) policy for the repo + workflow file; repo secret `NUGET_USER` = nuget.org **profile name** (not email)

### Run without installing (`dotnet tool exec`)

You do **not** need a global or local tool install. With the .NET SDK, download-and-run from nuget.org in one shot:

```bash
dotnet tool exec Ic.NugetFlow
dotnet tool exec Ic.NugetFlow -- next-version patch-prerelease
```

Pin a version with `@` (optional):

```bash
dotnet tool exec Ic.NugetFlow@0.1.0
```

The package is cached under the NuGet cache; nothing is added to your PATH. Prefer `--yes` / `-y` in non-interactive environments if the SDK prompts to download. Shorthand (when available): `dnx Ic.NugetFlow`.

### Install the .NET tool

For a persistent `nugetflow` command on your PATH:

```bash
dotnet tool install -g Ic.NugetFlow
```

Upgrade later:

```bash
dotnet tool update -g Ic.NugetFlow
```

From a local pack (development):

```bash
dotnet pack src/CommandLine/CommandLine.csproj -c Release -o ./nupkgs
dotnet tool install -g Ic.NugetFlow --add-source ./nupkgs --version 0.0.0
```

From this repo without packing or installing:

```bash
dotnet run --project src/CommandLine -- [args]
```

### Add the GitHub Action to your repo

1. Copy [examples/.nugetflow.json](examples/.nugetflow.json) to your repo root as `.nugetflow.json` and edit `packageId`, `csprojPath`, and the GitHub compare/tag URL prefixes.  
2. Copy [examples/publish.yml](examples/publish.yml) to `.github/workflows/publish.yml` (or merge the job). Pin the action to a released tag, e.g. `icalvo/NugetFlow@v0.0.1`.  
3. On nuget.org → **Trusted Publishing**, allow your owner/repo and workflow file name (`publish.yml`).  
4. Add secret `NUGET_USER`.  
5. Ensure `CHANGELOG.md` has `## [Unreleased]` (Keep a Changelog).  
6. Permissions on the job: `id-token: write`, `contents: write`; checkout with `fetch-depth: 0`.

Minimal job shape:

```yaml
jobs:
  publish:
    runs-on: ubuntu-latest
    permissions:
      id-token: write
      contents: write
    steps:
      - uses: actions/checkout@v7
        with:
          fetch-depth: 0
      - uses: icalvo/NugetFlow@v0.0.1   # pin a real tag
        with:
          operation: ${{ inputs.operation }}
          nuget-user: ${{ secrets.NUGET_USER }}
```

The composite action runs the CLI from **its own checkout** (`github.action_path`), so the tagged action version and CLI logic always match. It does **not** install the NuGet tool on the runner.

---

## Configuration (`.nugetflow.json`)

Placed in the working directory (repo root). CLI flags override file values.

| Field | Role |
| --- | --- |
| `packageId` | NuGet package id (version lookup + push identity) |
| `changelogPath` | Keep a Changelog file |
| `csprojPath` | Project whose `<Version>` is updated and which is `dotnet pack`’d |
| `prereleaseLabel` | Label in versions (`beta` → `1.0.0-beta01`) |
| `prereleaseNumberMinDigits` | Padding for the number (default `2`) |
| `workflowFile` | Workflow file name for interactive `gh workflow run` |
| `changelogCompareLinkPrefix` / `changelogTagLinkPrefix` | Footer link bases |
| `unreleasedSectionHeading` / `unreleasedLabel` | Unreleased heading + footer label |
| `changelogCategories` | Merge order when consolidating betas |
| `gitTagPrefix` | Tag prefix (default `v`) |
| `nuGetFlatContainerBase` | Flat-container API base |

Example flag override:

```bash
nugetflow --package-id Contoso.Lib --csproj-path src/Lib/Lib.csproj next-version patch-prerelease
```

---

## Using the CLI

Invocations are equivalent whether you use an installed tool or one-shot execution. Tool arguments after `dotnet tool exec Ic.NugetFlow` are the same as after `nugetflow`.

```text
nugetflow [--config path] [options…]                 # interactive
nugetflow […] next-version <operation>
nugetflow […] cut-changelog <version> [output-file]
nugetflow […] set-csproj-version <version>
nugetflow -h|--help
```

### `dotnet tool exec` (no install)

```bash
dotnet tool exec Ic.NugetFlow
dotnet tool exec Ic.NugetFlow -- --help
dotnet tool exec Ic.NugetFlow -- next-version patch-prerelease
dotnet tool exec Ic.NugetFlow@0.1.0 -- cut-changelog 0.1.0-beta01
```

Use `--` before tool flags/verbs when you want arguments passed clearly to NugetFlow rather than to `dotnet tool exec`.

### Interactive

From the repo root (with `.nugetflow.json`):

```bash
nugetflow
# or:
dotnet tool exec Ic.NugetFlow
```

Before prompting, refuses to continue if the repo’s **default branch** (from `origin/HEAD`) has local commits not on `origin/<default>` (after `git fetch`), or if that branch is checked out with a dirty working tree.

Then shows current version and Unreleased state, lists **allowed** operations (Esc cancels), and:

1. `gh workflow run <workflowFile> -f operation=…`  
2. Watches the run  
3. On success, updates the local default branch to match `origin/<default>` (fast-forward if checked out; otherwise moves the local ref)  
4. Polls nuget.org until the package version is indexed  

### CI verbs

Same engine the Action uses:

```bash
nugetflow next-version patch-prerelease
nugetflow cut-changelog 1.0.1-beta01
nugetflow set-csproj-version 1.0.1-beta01
```

---

## Using the Action (what it does)

Given `operation` (+ optional `config`, `dotnet-version`, `artifacts-dir`):

1. `setup-dotnet`  
2. Read `csprojPath` / changelog / tag prefix from config (`jq`)  
3. `next-version` → output `version`  
4. `cut-changelog`  
5. `set-csproj-version`  
6. `dotnet pack` → `artifacts/`  
7. `NuGet/login@v1` → `dotnet nuget push`  
8. Commit changelog + csproj, tag `{gitTagPrefix}{version}`, push  

Inputs of note: `operation` (required), `nuget-user` (required), `config` (default `.nugetflow.json`).

---

## Suggested maintainer workflow

1. Land consumer-facing changes; keep bullets under `## [Unreleased]`.  
2. Locally: `nugetflow` → choose e.g. `patch-prerelease` or `prerelease`, or dispatch **Publish to NuGet** in Actions with the same operation.  
3. When ready for stable: ensure Unreleased is empty (last prerelease already cut it), then `release`.  
4. Consumers: bump package reference / reinstall tool; Actions users pin the new `v*` action tag when they want action fixes.

---

## Repository layout

```text
action.yml                 # Composite GitHub Action
.nugetflow.json            # This repo’s config
examples/                  # Consumer workflow + sample config
src/CommandLine/           # PackAsTool → Ic.NugetFlow / nugetflow
src/Library/               # Shared SemVer + changelog logic (not a separate NuGet package)
.github/workflows/publish.yml   # Dogfoods uses: ./
```

---

## License

See the repository for license terms. The tool package metadata uses `PackageLicenseExpression` as configured in the CommandLine project.
