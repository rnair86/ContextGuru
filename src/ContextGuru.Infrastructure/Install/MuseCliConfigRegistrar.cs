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
        var museDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        Directory.CreateDirectory(museDir);

        var state = GetState(musePath, xdgHome, museDir);
        if (state == ServerState.Matches)
        {
            return;
        }

        if (state == ServerState.Missing)
        {
            AgentCli.RunWithBackup(target.ConfigPath, () =>
                AgentCli.RunCheckedIn(Cli, musePath, xdgHome, museDir, "mcp", "add", ServerName, "--user", "--", ServerName));
            return;
        }

        // `muse mcp add` refuses an existing name, so remove then add; restore the backup if add fails.
        AgentCli.RunWithBackup(target.ConfigPath, backup =>
        {
            AgentCli.RunCheckedIn(Cli, musePath, xdgHome, museDir, "mcp", "remove", ServerName, "--user");
            try
            {
                AgentCli.RunCheckedIn(Cli, musePath, xdgHome, museDir, "mcp", "add", ServerName, "--user", "--", ServerName);
            }
            catch when (backup is not null)
            {
                AgentCli.RestoreBackup(backup, target.ConfigPath);
                throw;
            }
        });
    }

    public void Unregister(AgentTarget target)
    {
        // No config means nothing is registered, so muse is not needed.
        if (!Path.Exists(target.ConfigPath))
        {
            return;
        }

        var musePath = FindMuse();
        var museDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        AgentCli.RunWithBackup(target.ConfigPath, () =>
            AgentCli.RunCheckedIn(Cli, musePath, xdgHome, museDir, "mcp", "remove", ServerName, "--user"));
    }

    string FindMuse() => AgentCli.Find(Cli, MuseSearchPath ?? Environment.GetEnvironmentVariable("PATH"));

    static ServerState GetState(string musePath, string xdgHome, string museDir)
    {
        string[] args = ["mcp", "get", ServerName, "--json"];
        var (code, stdout, stderr) = AgentCli.RunIn(Cli, musePath, xdgHome, museDir, args);
        if (code != 0)
        {
            if (code == 1 && IsNotFound(stdout))
            {
                return ServerState.Missing;
            }
            throw new InstallerException(DescribeGetFailure(args, code, stdout, stderr));
        }

        // Expected shape from `muse mcp get <name> --json` (verified on Muse Code 1.5.1):
        // { "type": "stdio", "command": string, "args": array, "env": object, "enabled": bool, "source": string, ... }
        try
        {
            var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions);
            if (root is not JsonObject obj || AsString(obj["type"]) is not { } type)
            {
                throw Unreadable();
            }
            if (type != "stdio")
            {
                return ServerState.Different;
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
            return source == "user" && enabled && command == ServerName && commandArgs.Count == 0 && env.Count == 0
                ? ServerState.Matches
                : ServerState.Different;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw Unreadable();
        }
    }

    static bool IsNotFound(string stdout)
    {
        try
        {
            var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions);
            return root is JsonObject obj
                && obj["error"] is JsonObject error
                && AsString(error["kind"]) == "not_found"
                && AsString(error["name"]) == ServerName;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    static string DescribeGetFailure(string[] args, int code, string stdout, string stderr)
    {
        if (stderr.Trim() is { Length: > 0 } message)
        {
            return message;
        }
        try
        {
            var root = JsonNode.Parse(stdout, documentOptions: StrictJsonConfig.ParseOptions);
            if (root is JsonObject obj && obj["error"] is JsonObject error && AsString(error["kind"]) is { } kind)
            {
                var detail = AsString(error["failure"]);
                return detail is not null
                    ? $"Could not read the {Cli.DisplayName} configuration ({kind}: {detail})."
                    : $"Could not read the {Cli.DisplayName} configuration ({kind}).";
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Fall through to generic failure message.
        }
        return AgentCli.FailureMessage(Cli, args, code, stderr);
    }

    static string? AsString(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    static InstallerException Unreadable() => new("Could not read the output of `muse mcp get`.");
}
