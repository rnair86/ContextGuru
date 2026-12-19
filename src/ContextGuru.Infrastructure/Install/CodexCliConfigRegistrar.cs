using System.Text.Json;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>Registers the server in the Codex configuration by running the Codex CLI, which owns the TOML file.</summary>
public sealed class CodexCliConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";

    // npm installs a .cmd, the standalone installer an .exe.
    static readonly AgentCliSpec Cli = new("codex", "Codex CLI", ["codex.exe", "codex.cmd"], "CODEX_HOME");

    // Test hook: the value searched for codex instead of the PATH environment variable.
    internal string? CodexSearchPath { get; init; }

    public IReadOnlyCollection<string> Agents => ["codex"];

    // Codex owns its TOML: ask the codex CLI to add the entry. An entry that is already right is left alone, extra keys included.
    public void Register(AgentTarget target)
    {
        var codexPath = FindCodex();
        var home = Path.GetDirectoryName(target.ConfigPath)!;
        Directory.CreateDirectory(home);
        if (!IsRegistered(codexPath, home))
        {
            AgentCli.RunWithBackup(target.ConfigPath, () => AgentCli.RunChecked(Cli, codexPath, home, "mcp", "add", ServerName, "--", ServerName));
        }
    }

    public void Unregister(AgentTarget target)
    {
        // No config means nothing is registered, so codex is not needed.
        if (Path.Exists(target.ConfigPath))
        {
            var codexPath = FindCodex();
            var home = Path.GetDirectoryName(target.ConfigPath)!;
            AgentCli.RunWithBackup(target.ConfigPath, () => AgentCli.RunChecked(Cli, codexPath, home, "mcp", "remove", ServerName));
        }
    }

    string FindCodex() => AgentCli.Find(Cli, CodexSearchPath ?? Environment.GetEnvironmentVariable("PATH"));

    /// <summary>True when the server is already registered as a stdio server that runs "contextguru" with no arguments.</summary>
    static bool IsRegistered(string codexPath, string home)
    {
        var (code, stdout, _) = AgentCli.Run(Cli, codexPath, home, "mcp", "get", ServerName, "--json");
        if (code != 0)
        {
            return false;
        }
        // Expected shape: { "transport": { "type": string, and for "stdio" also "command": string, "args": array } }.
        // Anything else is an error, not "not registered", so the config is not rewritten on output we do not understand.
        // The library throws JsonException for bad JSON and for duplicate keys (at the parse, see ParseOptions), and
        // InvalidOperationException when a string cannot be decoded (a lone surrogate escape): at the parse for a key, at TryGetValue for a value.
        try
        {
            var root = JsonNode.Parse(stdout, documentOptions: JsonAgentConfigRegistrar.ParseOptions);
            if (root is not JsonObject { } obj || obj["transport"] is not JsonObject transport || AsString(transport["type"]) is not { } type)
            {
                throw Unreadable();
            }
            if (type != "stdio")
            {
                return false;
            }
            if (AsString(transport["command"]) is not { } command || transport["args"] is not JsonArray args)
            {
                throw Unreadable();
            }
            return command == ServerName && args.Count == 0;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw Unreadable();
        }
    }

    static string? AsString(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    static InstallerException Unreadable() => new("Could not read the output of `codex mcp get`.");
}
