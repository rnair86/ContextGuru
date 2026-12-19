using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>Registers OpenCode via its CLI (`opencode mcp add --global`) and unregisters by strict JSON edit (v2 has no `mcp remove`).</summary>
public sealed class OpenCodeConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";

    static readonly AgentCliSpec Cli = new("opencode", "OpenCode CLI", ["opencode.exe", "opencode.cmd"], "XDG_CONFIG_HOME");

    // Test hook: the value searched for opencode instead of the PATH environment variable.
    internal string? OpenCodeSearchPath { get; init; }

    // Test hook, called once the config's temp file is written, just before the re-check and the replace.
    internal Action<string>? BeforeConfigWrite { get; init; }

    public IReadOnlyCollection<string> Agents => ["opencode"];

    public void Register(AgentTarget target)
    {
        var configDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgConfigHome = Path.GetDirectoryName(configDir)!;
        RejectUnsupportedJsonc(configDir, target.ConfigPath);

        // Parse first: OpenCode v2 silently corrupts malformed JSON instead of failing.
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = ReadConfig(configPath);
        var entry = new JsonObject { ["type"] = "local", ["command"] = new JsonArray(ServerName) };

        if (GetServers(config?.Root) is { } servers && JsonNode.DeepEquals(servers[ServerName], entry))
        {
            return;
        }

        var openCodePath = FindOpenCode();
        Directory.CreateDirectory(configDir);
        var tempCwd = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "cg-opencode-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            AgentCli.RunWithBackup(configPath, () =>
                AgentCli.RunCheckedIn(Cli, openCodePath, xdgConfigHome, tempCwd, "mcp", "add", ServerName, "--global", "--", ServerName));
        }
        finally
        {
            Directory.Delete(tempCwd, recursive: true);
        }
    }

    public void Unregister(AgentTarget target)
    {
        var configDir = Path.GetDirectoryName(target.ConfigPath)!;
        RejectUnsupportedJsonc(configDir, target.ConfigPath);

        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = ReadConfig(configPath);

        if (config is not null && GetServers(config.Root) is { } servers && servers.Remove(ServerName))
        {
            WriteConfig(configPath, config.Root, config.Bytes);
        }
    }

    string FindOpenCode() => AgentCli.Find(Cli, OpenCodeSearchPath ?? Environment.GetEnvironmentVariable("PATH"));

    static void RejectUnsupportedJsonc(string configDir, string configPath)
    {
        var jsoncPath = Path.Combine(configDir, "opencode.jsonc");
        if (!Path.Exists(configPath) && Path.Exists(jsoncPath))
        {
            throw new InstallerException($"Found {jsoncPath}, which is not supported because it may contain JSONC comments. Nothing was changed.");
        }
    }

    sealed record ConfigFile(byte[] Bytes, JsonObject Root);

    // Returns null when the file does not exist. Strict UTF-8, no comments, no duplicate keys, object-valued mcp and mcp.servers.
    static ConfigFile? ReadConfig(string path)
    {
        if (AtomicFileWriter.ReadBytes(path) is not { } bytes)
        {
            return null;
        }

        try
        {
            var utf8 = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsSpan(Encoding.UTF8.Preamble.Length) : bytes;
            var root = JsonNode.Parse(JsonAgentConfigRegistrar.StrictUtf8.GetString(utf8), documentOptions: JsonAgentConfigRegistrar.ParseOptions) as JsonObject
                ?? throw new InstallerException($"{path} is not a JSON object. Nothing was changed.");
            if (root.TryGetPropertyValue("mcp", out var mcp))
            {
                if (mcp is not JsonObject mcpObj)
                {
                    throw new InstallerException($"mcp in {path} is not a JSON object. Nothing was changed.");
                }
                if (mcpObj.TryGetPropertyValue("servers", out var servers) && servers is not JsonObject)
                {
                    throw new InstallerException($"mcp.servers in {path} is not a JSON object. Nothing was changed.");
                }
            }
            return new ConfigFile(bytes, root);
        }
        catch (JsonException e)
        {
            throw new InstallerException($"Cannot parse {path}: {e.Message} Nothing was changed.");
        }
        catch (DecoderFallbackException)
        {
            throw new InstallerException($"{path} is not valid UTF-8. Nothing was changed.");
        }
    }

    static JsonObject? GetServers(JsonObject? root) => (root?["mcp"] as JsonObject)?["servers"] as JsonObject;

    void WriteConfig(string path, JsonObject root, byte[] original) =>
        AtomicFileWriter.WriteAtomically(path, root.ToJsonString(JsonAgentConfigRegistrar.JsonOptions), backup: true, beforeReplace: () =>
        {
            BeforeConfigWrite?.Invoke(path);
            var current = AtomicFileWriter.ReadBytes(path);
            var unchanged = current is not null && current.AsSpan().SequenceEqual(original);
            if (!unchanged)
            {
                throw new InstallerException($"{path} changed while it was being updated. Run the command again.");
            }
        });
}
