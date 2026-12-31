# ContextGuru.Install

## Overview
Thin CLI entry point for `contextguru install|uninstall --agent claude|codex|cursor|antigravity|opencode|grok|muse`. Pure targets, contracts, and embedded templates live in `src/ContextGuru.Core/Install/`; file writers, JSON and CLI-driven registrars (Codex, OpenCode, Grok, Muse), the shared `AgentCli` helpers, and `AgentInstaller` live in `src/ContextGuru.Infrastructure/Install/`.

## Interface
- `Installer.Run(string[] args, string baseFolder, TextWriter output, TextWriter error, string? searchPath = null)`: Parses CLI arguments (`install|uninstall --agent <agent>` or read-only `agents --list`), invokes `AgentInstaller`, and writes status, evidence, or error messages. `searchPath` overrides `PATH` for detection tests. Returns `0` on success, `2` for invalid arguments, and `1` for `InstallerException`, `IOException`, or `UnauthorizedAccessException`.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
