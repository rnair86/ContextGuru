# local

## Overview
Windows PowerShell 7.4+ scripts for local validation, packaging, and global `.NET` tool installation of ContextGuru. They provide the canonical developer entry points for running the full restore/build/test/format pipeline and installing the locally built `contextguru` CLI without publishing to a remote NuGet feed.

## Interface
- `[build.ps1]` (`pwsh -File local/build.ps1`): Runs the full local verification pipeline against `ContextGuru.slnx` in four sequential steps: `dotnet restore ContextGuru.slnx`, `dotnet build ContextGuru.slnx -c Release`, `dotnet test ContextGuru.slnx -c Release --no-build`, and `dotnet format ContextGuru.slnx --verify-no-changes`.
- `[install.ps1]` (`pwsh -File local/install.ps1`): Runs `[build.ps1]`, resolves the package version (`[install.ps1:$version]`) via `dotnet msbuild src/ContextGuru -getProperty:Version`, packs `src/ContextGuru` in Release configuration to `[install.ps1:$nupkg]` (`local/nupkg`), replaces any existing global `ContextGuru` tool installation from that local source, runs `contextguru --doctor`, and prints `contextguru install --agent` commands for `claude`, `codex`, `cursor`, `antigravity`, `opencode`, `grok`, and `muse`.
- `[test-install.ps1]` (`pwsh -File local/test-install.ps1`): Resolves the package version (`[test-install.ps1:$version]`) via `dotnet msbuild src/ContextGuru -getProperty:Version`, packs `src/ContextGuru` in Release configuration to a temporary feed under `$env:TEMP` (`contextguru-testinstall-<guid>`), installs with `dotnet tool install ContextGuru --version $version --source <feed> --tool-path <tool-path>`, runs the installed `contextguru --doctor` with `CONTEXTGURU_DB` pointing to a nonexistent file in the temporary folder, asserts exit code 0 and output containing `version: $version`, `database path: <isolated.db full path>` and `write test: skipped`, then asserts that installing from an empty feed fails. It prints a `PASS` line per scenario.
- Subdirectories: None tracked (`local/nupkg/` is gitignored pack output).

## Invariants
- PowerShell 7.4 or newer is required by all three scripts (`[build.ps1:#requires]`, `[install.ps1:#requires]`, `[test-install.ps1:#requires]`).
- All three scripts fail fast on PowerShell errors and non-zero native command exit codes (`[build.ps1:$ErrorActionPreference]`, `[build.ps1:$PSNativeCommandUseErrorActionPreference]`, `[install.ps1:$ErrorActionPreference]`, `[install.ps1:$PSNativeCommandUseErrorActionPreference]`, `[test-install.ps1:$ErrorActionPreference]`, `[test-install.ps1:$PSNativeCommandUseErrorActionPreference]`). `[test-install.ps1]` temporarily disables `$PSNativeCommandUseErrorActionPreference` only to capture the exit code and output of `--doctor` and of the expected-to-fail empty-feed install, then checks them itself.
- All three scripts push the working directory to the repository root (`Split-Path -LiteralPath $PSScriptRoot`) so `global.json` applies, and always restore the caller's original working directory in a `finally` block (`[build.ps1:Push-Location]`, `[build.ps1:Pop-Location]`, `[install.ps1:Push-Location]`, `[install.ps1:Pop-Location]`, `[test-install.ps1:Push-Location]`, `[test-install.ps1:Pop-Location]`).
- `[test-install.ps1]` never touches the global tool: it installs with `--tool-path` (never `-g`) from `--source <feed>` (never `--add-source`) in a temporary folder under `$env:TEMP`, runs `--doctor` with `CONTEXTGURU_DB` pointing to a nonexistent file there (saving and restoring the previous value), and removes the temporary folder in a `finally` block.
- `[install.ps1]` never modifies the user's global `.NET` tool state until `[build.ps1]` and `dotnet pack` succeed.
- `[install.ps1]` pins the exact version from `src/ContextGuru` (`--version $version`) and uses `--source $nupkg` (never `--add-source`) so stale `.nupkg` files in `local/nupkg/` and remote `nuget.org` packages are never picked.

## Side Effects
- `[build.ps1]` writes NuGet restore artifacts, Release build outputs, and test outputs under `src/` and `tests/` (`bin/`, `obj/`), and may access configured NuGet feeds during `dotnet restore`.
- `[install.ps1]` executes `[build.ps1]`, creates or updates `.nupkg` files in `local/nupkg/` (`[install.ps1:$nupkg]`), uninstalls and reinstalls the global `.NET` tool `ContextGuru` (`dotnet tool uninstall -g` / `dotnet tool install -g`), runs `contextguru --doctor`, and writes agent registration instructions to stdout (`Write-Host`).
- `[test-install.ps1]` creates and then removes a temporary folder under `$env:TEMP`, packs a `.nupkg` into its feed, installs the tool into its tool path, and runs the installed `contextguru --doctor` against an isolated database path. It writes `PASS` lines to stdout (`Write-Host`).

## Verification
- Run: `pwsh -File local/build.ps1`
- Run: `pwsh -File local/test-install.ps1`
