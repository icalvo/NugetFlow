# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.1] - 2026-12-22

### Changed

- Interactive git checks and post-publish sync use the repository default branch (`origin/HEAD`) instead of hard-coded `main`.

## [1.0.0] - 2026-12-22

### Added

- Direct stable `minor` and `major` operations from a release (`X.Y.Z` → `X.(Y+1).0` / `(X+1).0.0`); interactive CLI shows them in red with a warning and confirmation.
- `release` may include leftover Unreleased bullets (merged with consolidated `-beta*` notes); interactive CLI prints the Unreleased section, shows that path in red, and requires confirmation.
- Interactive operation list: press Esc to cancel.
- After a successful interactive publish workflow, updates local `main` to `origin/main` (fast-forward if checked out; otherwise moves the local `main` ref).

### Changed

- README documents running without install via `dotnet tool exec Ic.NugetFlow` (Installation + Using the CLI).
- Stable changelog cuts with no matching `-beta*` sections (direct `patch` / `minor` / `major`) move Unreleased into the new version instead of requiring a prerelease train.

## [0.1.0-beta01] - 2026-12-22

### Added

- Interactive `nugetflow` refuses to publish when local `main` is ahead of `origin/main`, or when `main` is checked out with uncommitted changes.
- Interactive prompt explains when `release` is valid for the current version but hidden because Unreleased still has bullets.

### Changed

- SemVer operation names (`patch-prerelease`, `prerelease`, `release`, …) are fixed constants; they are no longer overridable via `.nugetflow.json` or CLI flags.
- Renamed cross-line bumps from `minor` / `major` to `promote-minor` / `promote-major`; interactive CLI shows descriptive labels (e.g. `Promote to minor prerelease [promote-minor] → …`).

## [0.0.1-beta01] - 2026-12-22

### Added

- `Ic.NugetFlow` .NET global tool (`nugetflow`) for interactive SemVer publish and CI verbs (`next-version`, `cut-changelog`, `set-csproj-version`).
- GitHub composite action (`action.yml`) that publishes from a repo using Trusted Publishing: resolve version, cut changelog, set csproj version, pack, push, commit, and tag.
- `.nugetflow.json` configuration (with CLI `--flag` overrides) for package id, paths, prerelease label, changelog links, and related options.
- Example consumer workflow and sample config under `examples/`.
- README covering installation (tool + Action), SemVer operation state machine, changelog rules, configuration, and competitive positioning.

### Changed

- Renamed the SemVer operation that increments a numbered prerelease from `beta` to `prerelease` (version label in strings such as `1.0.0-beta01` is unchanged and still comes from `prereleaseLabel`).
