using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

public sealed class AgentInstaller(string baseFolder, IEnumerable<IAgentConfigRegistrar>? registrars = null)
{
    private readonly bool _usesDefaultRegistrars = registrars is null;
    private readonly Dictionary<string, IAgentConfigRegistrar> _registrars = ByAgent(registrars ?? DefaultRegistrars(null));

    private static IEnumerable<IAgentConfigRegistrar> DefaultRegistrars(string? searchPath) =>
    [
        new JsonAgentConfigRegistrar(),
        new CodexCliConfigRegistrar { CodexSearchPath = searchPath },
        new OpenCodeConfigRegistrar { OpenCodeSearchPath = searchPath },
        new GrokCliConfigRegistrar { GrokSearchPath = searchPath },
        new MuseCliConfigRegistrar { MuseSearchPath = searchPath },
    ];

    /// <summary>Writes the marked command files and adds or replaces only the "contextguru" server entry.</summary>
    public void Install(string agent)
    {
        var target = AgentTargets.For(agent, baseFolder);
        // The config comes first: a bad configuration must stop everything before the command files are written.
        RegistrarFor(agent).Register(target);

        foreach (var name in AgentTargets.CommandNames)
        {
            var path = AtomicFileWriter.ResolveLink(target.GetCommandPath(name));
            var text = TemplateRenderer.Render(name, target);
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            if (existing == text)
            {
                continue;
            }
            // An existing file that is not ours is kept as a backup.
            AtomicFileWriter.WriteAtomically(path, text, backup: existing is not null && !target.IsManagedCommand(existing));
        }
    }

    /// <summary>Installs ContextGuru for every locally detected agent from <see cref="PreviewAgents"/>, continuing past failures and returning one result per attempted target.</summary>
    public IReadOnlyList<AgentInstallResult> InstallAll(string? searchPath = null)
    {
        var runner = searchPath is not null && _usesDefaultRegistrars
            ? new AgentInstaller(baseFolder, DefaultRegistrars(searchPath))
            : this;
        var results = new List<AgentInstallResult>();
        foreach (var preview in PreviewAgents(searchPath))
        {
            if (!preview.Detection.IsDetected)
            {
                continue;
            }

            try
            {
                runner.Install(preview.Detection.Agent);
                results.Add(new(preview.Detection.Agent, true));
            }
            catch (Exception e) when (e is InstallerException or IOException or UnauthorizedAccessException)
            {
                results.Add(new(preview.Detection.Agent, false, e.Message));
            }
        }
        return results;
    }

    /// <summary>Detects supported agents installed locally and returns the paths and risks an install would touch, without changing anything or running agent CLIs.</summary>
    public IReadOnlyList<AgentInstallPreview> PreviewAgents(string? searchPath = null)
    {
        var previews = new List<AgentInstallPreview>();
        foreach (var detection in DetectAgents(searchPath))
        {
            if (!detection.IsDetected)
            {
                previews.Add(new(detection, null, []));
                continue;
            }

            var target = AgentTargets.For(detection.Agent, baseFolder);
            var commandPaths = AgentTargets.CommandNames.Select(target.GetCommandPath).ToArray();
            var warning = detection.Agent == "codex"
                ? "codex mcp add rewrites every [mcp_servers.*] table in config.toml and can drop comments or unknown keys."
                : null;
            previews.Add(new(detection, target.ConfigPath, commandPaths, warning));
        }
        return previews;
    }

    static readonly HashSet<string> ExpectedToolNames = ["save_context", "get_context", "list_contexts", "remove_context"];

    /// <summary>Verifies an agent's configured executable and four marked commands without modifying configuration.</summary>
    public AgentDoctorReport VerifyAgent(string agent, string? probeDbPath = null, string? searchPath = null)
    {
        var target = AgentTargets.For(agent, baseFolder);
        var (missing, unmanaged) = InspectCommands(target);
        var effectiveSearchPath = searchPath ?? Environment.GetEnvironmentVariable("PATH");
        var (command, commandArgs, earlyStatus, detail) = InspectRegistration(target, effectiveSearchPath);

        if (earlyStatus is { } status)
        {
            return new(agent, target.ConfigPath, command, commandArgs, missing, unmanaged, status, [], detail);
        }

        if (command is null)
        {
            return new(agent, target.ConfigPath, null, [], missing, unmanaged, AgentProbeStatus.Failed, [], detail ?? "contextguru registration not found.");
        }

        if (probeDbPath is null)
        {
            return new(agent, target.ConfigPath, command, commandArgs, missing, unmanaged, AgentProbeStatus.Unverified, [], "no probe database path provided.");
        }

        var (probeStatus, tools, probeDetail) = ProbeTools(command, commandArgs, probeDbPath, effectiveSearchPath);
        return new(agent, target.ConfigPath, command, commandArgs, missing, unmanaged, probeStatus, tools, probeDetail);
    }

    static (List<string> Missing, List<string> Unmanaged) InspectCommands(AgentTarget target)
    {
        var missing = new List<string>();
        var unmanaged = new List<string>();
        foreach (var name in AgentTargets.CommandNames)
        {
            var path = target.GetCommandPath(name);
            if (!File.Exists(path))
            {
                missing.Add(path);
                continue;
            }
            try
            {
                if (!target.IsManagedCommand(File.ReadAllText(path)))
                {
                    unmanaged.Add(path);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unmanaged.Add(path);
            }
        }
        return (missing, unmanaged);
    }

    static (string? Command, string[] Args, AgentProbeStatus? EarlyStatus, string? Detail) InspectRegistration(AgentTarget target, string? searchPath)
    {
        try
        {
            return target.Agent switch
            {
                "claude" or "cursor" or "antigravity" => InspectJsonServer(target.ConfigPath, "mcpServers"),
                "opencode" => InspectOpenCodeServer(target.ConfigPath),
                "codex" => InspectCodexServer(target.ConfigPath, searchPath),
                "muse" => InspectMuseServer(target.ConfigPath, searchPath),
                "grok" => (null, [], AgentProbeStatus.Unverified, "grok registration cannot be inspected read-only without modifying config."),
                _ => (null, [], AgentProbeStatus.Unverified, $"read-only inspection is not supported for {target.Agent}."),
            };
        }
        catch (Exception e) when (e is InstallerException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return (null, [], AgentProbeStatus.Failed, e.Message);
        }
    }

    static (string? Command, string[] Args, AgentProbeStatus? EarlyStatus, string? Detail) InspectJsonServer(string configPath, string sectionName)
    {
        var resolved = AtomicFileWriter.ResolveLink(configPath);
        var config = StrictJsonConfig.Read(resolved, (root, path) =>
        {
            if (root.TryGetPropertyValue(sectionName, out var section) && section is not JsonObject)
            {
                throw new InstallerException($"{sectionName} in {path} is not a JSON object.");
            }
        });
        if (config?.Root[sectionName] is not JsonObject servers || servers["contextguru"] is not JsonObject entry)
        {
            return (null, [], AgentProbeStatus.Failed, $"contextguru is not registered in {configPath}.");
        }
        if (entry["command"] is not JsonValue commandValue || !commandValue.TryGetValue(out string? command) || string.IsNullOrWhiteSpace(command))
        {
            return (null, [], AgentProbeStatus.Failed, $"contextguru entry in {configPath} is missing a valid command.");
        }
        if (!TryReadOptionalStringArray(entry["args"], out var args))
        {
            return (null, [], AgentProbeStatus.Failed, $"contextguru entry in {configPath} has malformed args.");
        }
        return (command, args, null, null);
    }

    static (string? Command, string[] Args, AgentProbeStatus? EarlyStatus, string? Detail) InspectOpenCodeServer(string configPath)
    {
        OpenCodeConfigRegistrar.RejectUnsupportedJsonc(Path.GetDirectoryName(configPath)!);
        var resolved = AtomicFileWriter.ResolveLink(configPath);
        var config = StrictJsonConfig.Read(resolved, OpenCodeConfigRegistrar.ValidateShape);
        if (OpenCodeConfigRegistrar.GetServers(config?.Root) is not { } servers || servers["contextguru"] is not JsonObject entry)
        {
            return (null, [], AgentProbeStatus.Failed, $"contextguru is not registered in {configPath}.");
        }
        if (!TryReadRequiredStringArray(entry["command"], out var parts) || parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0]))
        {
            return (null, [], AgentProbeStatus.Failed, $"contextguru entry in {configPath} is missing a valid command array.");
        }
        return (parts[0], parts[1..], null, null);
    }

    static (string? Command, string[] Args, AgentProbeStatus? EarlyStatus, string? Detail) InspectCodexServer(string configPath, string? searchPath)
    {
        if (AgentCli.TryFind(AgentCliSpecs.Codex, searchPath) is not { } codexPath)
        {
            return (null, [], AgentProbeStatus.Unverified, "codex CLI not found on PATH.");
        }
        var home = Path.GetDirectoryName(configPath)!;
        if (!Directory.Exists(home))
        {
            return (null, [], AgentProbeStatus.Failed, $"codex config directory not found: {home}.");
        }
        var (code, stdout, _) = AgentCli.Run(AgentCliSpecs.Codex, codexPath, home, "mcp", "get", "contextguru", "--json");
        if (code != 0)
        {
            return (null, [], AgentProbeStatus.Failed, "contextguru is not registered in codex.");
        }
        var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions) as JsonObject;
        if (root?["transport"] is not JsonObject transport
            || transport["type"] is not JsonValue typeValue
            || !typeValue.TryGetValue(out string? type)
            || type != "stdio"
            || transport["command"] is not JsonValue cmdValue
            || !cmdValue.TryGetValue(out string? command)
            || string.IsNullOrWhiteSpace(command))
        {
            return (null, [], AgentProbeStatus.Failed, "Could not read stdio registration from `codex mcp get`.");
        }
        if (!TryReadOptionalStringArray(transport["args"], out var args))
        {
            return (null, [], AgentProbeStatus.Failed, "Malformed args from `codex mcp get`.");
        }
        return (command, args, null, null);
    }

    static (string? Command, string[] Args, AgentProbeStatus? EarlyStatus, string? Detail) InspectMuseServer(string configPath, string? searchPath)
    {
        if (AgentCli.TryFind(AgentCliSpecs.Muse, searchPath) is not { } musePath)
        {
            return (null, [], AgentProbeStatus.Unverified, "muse CLI not found on PATH.");
        }
        var museDir = Path.GetDirectoryName(configPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        if (!Directory.Exists(museDir))
        {
            return (null, [], AgentProbeStatus.Failed, $"muse config directory not found: {museDir}.");
        }
        var (code, stdout, _) = AgentCli.RunIn(AgentCliSpecs.Muse, musePath, xdgHome, museDir, "mcp", "get", "contextguru", "--json");
        if (code != 0)
        {
            return (null, [], AgentProbeStatus.Failed, "contextguru is not registered in muse.");
        }
        var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions) as JsonObject;
        if (root?["type"] is not JsonValue typeValue
            || !typeValue.TryGetValue(out string? type)
            || type != "stdio"
            || root["command"] is not JsonValue cmdValue
            || !cmdValue.TryGetValue(out string? command)
            || string.IsNullOrWhiteSpace(command))
        {
            return (null, [], AgentProbeStatus.Failed, "Could not read stdio registration from `muse mcp get`.");
        }
        if (!TryReadOptionalStringArray(root["args"], out var args))
        {
            return (null, [], AgentProbeStatus.Failed, "Malformed args from `muse mcp get`.");
        }
        return (command, args, null, null);
    }

    static bool TryReadOptionalStringArray(JsonNode? node, out string[] result)
    {
        if (node is null)
        {
            result = [];
            return true;
        }
        return TryReadRequiredStringArray(node, out result);
    }

    static bool TryReadRequiredStringArray(JsonNode? node, out string[] result)
    {
        if (node is not JsonArray array)
        {
            result = [];
            return false;
        }
        var list = new List<string>(array.Count);
        foreach (var item in array)
        {
            if (item is not JsonValue value || !value.TryGetValue(out string? text) || text is null)
            {
                result = [];
                return false;
            }
            list.Add(text);
        }
        result = [.. list];
        return true;
    }

    static string? ResolveCommand(string command, string? searchPath)
    {
        if (Path.IsPathFullyQualified(command))
        {
            return File.Exists(command) ? command : null;
        }

        // Only resolve bare command names through fully qualified PATH entries so CWD binaries are never executed.
        IReadOnlyList<string> candidates = OperatingSystem.IsWindows() && string.IsNullOrEmpty(Path.GetExtension(command))
            ? [command + ".exe", command + ".cmd", command]
            : [command];
        var folders = (searchPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in folders.Where(Path.IsPathFullyQualified))
        {
            foreach (var name in candidates)
            {
                var full = Path.Combine(folder, name);
                if (File.Exists(full))
                {
                    return full;
                }
            }
        }
        return null;
    }

    static (AgentProbeStatus Status, string[] Tools, string? Detail) ProbeTools(string command, IReadOnlyList<string> args, string probeDbPath, string? searchPath)
    {
        if (ResolveCommand(command, searchPath) is not { } resolvedCommand)
        {
            return (AgentProbeStatus.Unverified, [], $"could not find executable: {command}");
        }

        var startInfo = new ProcessStartInfo(resolvedCommand)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }
        startInfo.Environment["CONTEXTGURU_DB"] = probeDbPath;

        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null)
            {
                return (AgentProbeStatus.Unverified, [], $"could not start {command}.");
            }
            // Drain stderr asynchronously so a noisy server cannot fill the pipe buffer and deadlock stdout.
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            process?.Dispose();
            return (AgentProbeStatus.Unverified, [], $"could not start {command}: {e.Message}");
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            const string initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"contextguru-doctor","version":"1.0"}}}""";
            const string initialized = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
            const string listTools = """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""";

            process.StandardInput.WriteLine(initialize);
            process.StandardInput.Flush();
            if (ReadResponse(process.StandardOutput, 1, cts.Token) is null)
            {
                return (AgentProbeStatus.Failed, [], "MCP server did not respond to initialize.");
            }

            process.StandardInput.WriteLine(initialized);
            process.StandardInput.WriteLine(listTools);
            process.StandardInput.Flush();
            var toolsResponse = ReadResponse(process.StandardOutput, 2, cts.Token);
            if (toolsResponse?["result"]?["tools"] is not JsonArray toolArray)
            {
                return (AgentProbeStatus.Failed, [], "MCP server did not return a valid tools/list response.");
            }

            var names = new List<string>(toolArray.Count);
            foreach (var item in toolArray)
            {
                if (item?["name"] is JsonValue nameValue && nameValue.TryGetValue(out string? name) && name is not null)
                {
                    names.Add(name);
                }
            }
            return names.Count == ExpectedToolNames.Count && ExpectedToolNames.SetEquals(names)
                ? (AgentProbeStatus.Verified, [.. names], null)
                : (AgentProbeStatus.Failed, [.. names], $"expected tools [{string.Join(", ", ExpectedToolNames)}], got [{string.Join(", ", names)}].");
        }
        catch (OperationCanceledException)
        {
            return (AgentProbeStatus.Failed, [], "MCP tools/list probe timed out.");
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or ArgumentException)
        {
            return (AgentProbeStatus.Failed, [], e.Message);
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Broken pipe is expected if the child exited before stdin closed.
            }
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception)
            {
                // Process may have already exited between the check and Kill.
            }
            process.Dispose();
        }
    }

    static JsonObject? ReadResponse(StreamReader reader, int expectedId, CancellationToken ct)
    {
        while (reader.ReadLineAsync(ct).AsTask().GetAwaiter().GetResult() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            if (JsonNode.Parse(line, documentOptions: StrictJsonConfig.ParseOptions) is JsonObject obj
                && obj["id"] is JsonValue idValue
                && idValue.TryGetValue(out int id)
                && id == expectedId)
            {
                return obj;
            }
        }
        return null;
    }

    /// <summary>Detects supported agents installed locally without changing anything.</summary>
    public IReadOnlyList<AgentDetection> DetectAgents(string? searchPath = null)
    {
        var path = searchPath ?? Environment.GetEnvironmentVariable("PATH");
        var detections = new List<AgentDetection>();
        foreach (var agent in AgentTargets.Names)
        {
            if (AgentCliSpecs.ForAgent(agent) is { } spec && AgentCli.TryFind(spec, path) is { } cliPath)
            {
                if (Probe(agent, AgentEvidenceKind.Cli, cliPath) is { } cli)
                {
                    detections.Add(cli);
                    continue;
                }
            }

            if (Probe(agent, AgentEvidenceKind.Config, AgentTargets.For(agent, baseFolder).ConfigPath) is { } config)
            {
                detections.Add(config);
            }
        }
        return detections;
    }

    static AgentDetection? Probe(string agent, AgentEvidenceKind kind, string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                return new(agent, AgentEvidenceKind.Unknown, path, "path is a directory.");
            }
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
            }
            return new(agent, kind, path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(agent, AgentEvidenceKind.Unknown, path, e.Message);
        }
    }

    /// <summary>Removes the marked command files and the "contextguru" server entry. Everything else stays.</summary>
    public void Uninstall(string agent)
    {
        var target = AgentTargets.For(agent, baseFolder);
        RegistrarFor(agent).Unregister(target);

        foreach (var name in AgentTargets.CommandNames)
        {
            var path = target.GetCommandPath(name);
            if (File.Exists(path) && target.IsManagedCommand(File.ReadAllText(path)))
            {
                File.Delete(path);
            }
        }
    }

    private static Dictionary<string, IAgentConfigRegistrar> ByAgent(IEnumerable<IAgentConfigRegistrar> registrars)
    {
        var byAgent = new Dictionary<string, IAgentConfigRegistrar>();
        foreach (var registrar in registrars)
        {
            foreach (var agent in registrar.Agents)
            {
                if (!byAgent.TryAdd(agent, registrar))
                {
                    throw new InvalidOperationException($"More than one config registrar claims agent {agent}.");
                }
            }
        }
        return byAgent;
    }

    private IAgentConfigRegistrar RegistrarFor(string agent) =>
        _registrars.TryGetValue(agent, out var registrar)
            ? registrar
            : throw new InstallerException($"No config registrar configured for {agent}.");
}
