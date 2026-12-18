# Projects

## Overview
Defines the project identity seam (`IProjectResolver`, `InvalidProjectPathException`) and pure key/URI helpers (`ProjectKey`). The filesystem adapter (`FileSystemProjectResolver`) lives in `src/ContextGuru.Infrastructure/Projects/`.

## Interface
- `[IProjectResolver.cs:InvalidProjectPathException]`: Thrown when an explicit `projectPath` is not an absolute path to an existing directory.
- `[IProjectResolver.cs:IProjectResolver]`: Resolves `(projectPath, rootPaths, serverWorkingFolder)` to a `ProjectInfo` and checks `.git` metadata presence.
- `[ProjectKey.cs:ProjectKey.MakeKey]`: Computes the canonical project storage key from a resolved path and OS flag.
- `[ProjectKey.cs:ProjectKey.RootPathsFromUris]`: Filters absolute `file:` URIs and converts them to local filesystem paths.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
