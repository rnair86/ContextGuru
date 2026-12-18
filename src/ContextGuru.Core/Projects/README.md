# Projects

## Overview
Resolves the target project identity (`ProjectInfo`) from an explicit `projectPath` argument, MCP root URIs, or the server working directory, normalizing symlinks, `.git` roots, and platform-specific storage keys without invoking the `git` CLI.

## Interface
- `[ProjectResolver.cs:InvalidProjectPathException]`: Exception thrown when an explicit `projectPath` is not an absolute path to an existing directory.
- `[ProjectResolver.cs:ProjectResolver.Resolve]`: Resolves `(projectPath, rootPaths, serverWorkingFolder)` into a `ProjectInfo` with name, real root path, canonical storage key, resolution source, and optional home/filesystem-root warning.
- `[ProjectResolver.cs:ProjectResolver.MakeKey]`: Computes the canonical project storage key from a resolved path and OS flag.
- `[ProjectResolver.cs:ProjectResolver.RootPathsFromUris]`: Filters absolute `file:` URIs and converts them to local filesystem paths.
- Subdirectories: None.

## Invariants
- Resolution precedence in `[ProjectResolver.cs:ProjectResolver.Resolve]` is strictly: non-whitespace `projectPath` (`ProjectSource.Argument`), then first element of `rootPaths` (`ProjectSource.Roots`), then `serverWorkingFolder` (`ProjectSource.Cwd`).
- When `projectPath` is provided, it is trimmed and must satisfy `Path.IsPathFullyQualified` and `Directory.Exists`; otherwise `[ProjectResolver.cs:InvalidProjectPathException]` is thrown (`[ProjectResolver.cs:ProjectResolver.Resolve]`).
- Every path segment is resolved through symlinks and junctions (`DirectoryInfo.ResolveLinkTarget(returnFinalTarget: true)`) before locating the project root (`[ProjectResolver.cs:ProjectResolver.ResolveRealPath]`).
- Project root discovery walks parent directories looking for a `.git` directory or file (supporting worktrees and submodules) without spawning `git`; if none is found, the resolved start folder is used (`[ProjectResolver.cs:ProjectResolver.FindProjectRoot]`).
- On Windows (`isWindows == true`), `[ProjectResolver.cs:ProjectResolver.MakeKey]` converts `/` to `\`, trims trailing `\`, preserves a trailing `\` for drive roots (`X:\`), and lowercases via `ToLowerInvariant()`. On non-Windows, `realPath` is returned unchanged.
- If the resolved root is a filesystem root or matches the resolved `Environment.SpecialFolder.UserProfile` key, `ProjectInfo.Warning` is populated; for filesystem roots, `ProjectInfo.Name` is set to the root path itself (`[ProjectResolver.cs:ProjectResolver.Resolve]`).
- `[ProjectResolver.cs:ProjectResolver.RootPathsFromUris]` ignores non-`file:` or invalid URIs.

## Side Effects
- Performs read-only filesystem checks (`Directory.Exists`, `File.Exists`, `Directory.GetParent`, `DirectoryInfo.ResolveLinkTarget`, `Path.GetFullPath`) (`[ProjectResolver.cs:ProjectResolver.Resolve]`, `[ProjectResolver.cs:ProjectResolver.ResolveRealPath]`, `[ProjectResolver.cs:ProjectResolver.FindProjectRoot]`).
- Reads `OperatingSystem.IsWindows()` and `Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)` (`[ProjectResolver.cs:ProjectResolver.Resolve]`).
- Performs no writes and spawns no external processes.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
