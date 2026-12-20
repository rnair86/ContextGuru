using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>Registers the server in the Muse Code configuration by running the Muse CLI, which owns the settings JSON.</summary>
public sealed class MuseCliConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";

    static readonly AgentCliSpec Cli = new("muse", "Muse Code CLI", ["muse.exe", "muse.cmd"], "XDG_CONFIG_HOME");

    // Test hook: the value searched for muse instead of the PATH environment variable.
    internal string? MuseSearchPath { get; init; }

    // Test hook, called once the staged config is ready, just before the concurrent-edit check and atomic replace.
    internal Action<string>? BeforeConfigWrite { get; init; }

    public IReadOnlyCollection<string> Agents => ["muse"];

    enum ServerState
    {
        Missing,
        Matches,
        Different,
    }

    public void Register(AgentTarget target)
    {
        var musePath = FindMuse();
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var museDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        Directory.CreateDirectory(museDir);

        var originalBytes = AtomicFileWriter.ReadBytes(configPath);
        var state = GetState(musePath, xdgHome, museDir);
        if (state == ServerState.Matches)
        {
            return;
        }

        // Stage remove/add in a throwaway XDG_CONFIG_HOME so failures, timeouts or concurrent edits never corrupt the real settings.
        var stagedText = StageCliRegister(musePath, originalBytes, replace: state == ServerState.Different);
        if (stagedText is null)
        {
            throw new InstallerException($"`muse mcp add` did not write {configPath}.");
        }

        AtomicFileWriter.WriteAtomically(configPath, stagedText, backup: originalBytes is not null, beforeReplace: () =>
        {
            var currentBytes = AtomicFileWriter.ReadBytes(configPath);
            var unchanged = originalBytes is null
                ? currentBytes is null
                : currentBytes is not null && currentBytes.AsSpan().SequenceEqual(originalBytes);
            if (!unchanged)
            {
                throw new InstallerException($"Could not update {configPath} because it was modified while installing. Run install again.");
            }
        });
    }

    public void Unregister(AgentTarget target)
    {
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        // No config means nothing is registered, so muse is not needed.
        if (!Path.Exists(configPath))
        {
            return;
        }

        var musePath = FindMuse();
        var museDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        AgentCli.RunWithBackup(configPath, () =>
            AgentCli.RunCheckedIn(Cli, musePath, xdgHome, museDir, "mcp", "remove", ServerName, "--user"));
    }

    string? StageCliRegister(string musePath, byte[]? originalBytes, bool replace)
    {
        var tempRoot = Directory.CreateTempSubdirectory("cg-muse-").FullName;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var info = new DirectoryInfo(tempRoot);
                var security = info.GetAccessControl();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(
                    WindowsIdentity.GetCurrent().User!,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                info.SetAccessControl(security);
            }

            var stagingXdg = Directory.CreateDirectory(Path.Combine(tempRoot, "xdg")).FullName;
            var stagingMuseDir = Directory.CreateDirectory(Path.Combine(stagingXdg, "muse")).FullName;
            var stagingConfigPath = Path.Combine(stagingMuseDir, "settings.json");

            if (originalBytes is not null)
            {
                File.WriteAllBytes(stagingConfigPath, originalBytes);
            }

            if (replace)
            {
                AgentCli.RunCheckedIn(Cli, musePath, stagingXdg, stagingMuseDir, "mcp", "remove", ServerName, "--user");
            }
            AgentCli.RunCheckedIn(Cli, musePath, stagingXdg, stagingMuseDir, "mcp", "add", ServerName, "--user", "--", ServerName);

            var result = Path.Exists(stagingConfigPath) ? File.ReadAllText(stagingConfigPath) : null;
            BeforeConfigWrite?.Invoke(stagingConfigPath);
            return result;
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup of throwaway staging directory.
            }
        }
    }

    string FindMuse() => AgentCli.Find(Cli, MuseSearchPath ?? Environment.GetEnvironmentVariable("PATH"));

    static ServerState GetState(string musePath, string xdgHome, string museDir)
    {
        string[] args = ["mcp", "get", ServerName, "--json"];
        var (code, stdout, stderr) = AgentCli.RunIn(Cli, musePath, xdgHome, museDir, args);
        if (code != 0)
        {
            var error = TryParseError(stdout);
            if (code == 1 && error is { Kind: "not_found", Name: ServerName })
            {
                return ServerState.Missing;
            }
            throw new InstallerException(DescribeGetFailure(args, code, error, stderr));
        }

        // Expected shape from `muse mcp get <name> --json` (verified on Muse Code 1.5.1):
        // { "type": "stdio", "command": string, "args": array, "env": object, "enabled": bool, "source": string,
        //   "cwd": string|null, "required": bool, "enabled_tools": array|null, "disabled_tools": array|null, ... }
        try
        {
            var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions);
            if (root is not JsonObject obj || AsString(obj["type"]) is not { } type)
            {
                throw Unreadable();
            }
            if (type is "http" or "streamable-http" or "streamable_http" or "sse")
            {
                if (AsString(obj["url"]) is not { Length: > 0 }
                    || (obj.TryGetPropertyValue("enabled", out var httpEnabledNode) && (httpEnabledNode is not JsonValue httpEnabled || !httpEnabled.TryGetValue(out bool _)))
                    || (obj.TryGetPropertyValue("source", out var httpSourceNode) && AsString(httpSourceNode) is null)
                    || (obj.TryGetPropertyValue("required", out var httpReqNode) && (httpReqNode is not JsonValue httpReq || !httpReq.TryGetValue(out bool _))))
                {
                    throw Unreadable();
                }
                return ServerState.Different;
            }
            if (type != "stdio")
            {
                throw Unreadable();
            }
            if (AsString(obj["command"]) is not { } command
                || obj["args"] is not JsonArray commandArgs
                || obj["env"] is not JsonObject env
                || obj["enabled"] is not JsonValue enabledValue
                || !enabledValue.TryGetValue(out bool enabled)
                || AsString(obj["source"]) is not { } source)
            {
                throw Unreadable();
            }
            var required = false;
            if (obj.TryGetPropertyValue("required", out var requiredNode))
            {
                if (requiredNode is not JsonValue requiredValue || !requiredValue.TryGetValue(out required))
                {
                    throw Unreadable();
                }
            }
            var hasOverrides = obj["cwd"] is not null
                || obj["enabled_tools"] is not null
                || obj["disabled_tools"] is not null
                || required;
            return source == "user" && enabled && command == ServerName && commandArgs.Count == 0 && env.Count == 0 && !hasOverrides
                ? ServerState.Matches
                : ServerState.Different;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw Unreadable();
        }
    }

    sealed record ProbeError(string Kind, string? Name, string? Failure);

    static ProbeError? TryParseError(string stdout)
    {
        try
        {
            var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions);
            if (root is JsonObject obj && obj["error"] is JsonObject error && AsString(error["kind"]) is { } kind)
            {
                return new ProbeError(kind, AsString(error["name"]), AsString(error["failure"]));
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Fall through to null.
        }
        return null;
    }

    static string DescribeGetFailure(string[] args, int code, ProbeError? error, string stderr)
    {
        if (stderr.Trim() is { Length: > 0 } message)
        {
            return message;
        }
        if (error is not null)
        {
            return error.Failure is not null
                ? $"Could not read the {Cli.DisplayName} configuration ({error.Kind}: {error.Failure})."
                : $"Could not read the {Cli.DisplayName} configuration ({error.Kind}).";
        }
        return AgentCli.FailureMessage(Cli, args, code, stderr);
    }

    static string? AsString(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    static InstallerException Unreadable() => new("Could not read the output of `muse mcp get`.");
}
