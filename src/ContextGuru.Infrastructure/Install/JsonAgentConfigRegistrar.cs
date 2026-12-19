using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

public sealed class JsonAgentConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";

    // Preserved for CodexCliConfigRegistrar which parses `codex mcp get --json` with the same duplicate-key rules.
    internal static readonly System.Text.Json.JsonDocumentOptions ParseOptions = StrictJsonConfig.ParseOptions;

    // Test hook, called once the config's temp file is written, just before the re-check and the replace. Lets a test change the file at that moment.
    internal Action<string>? BeforeConfigWrite { get; init; }

    public IReadOnlyCollection<string> Agents => ["claude", "cursor", "antigravity"];

    public void Register(AgentTarget target)
    {
        // Parse first: a bad configuration must stop everything before any write.
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = StrictJsonConfig.Read(configPath, ValidateShape);
        var root = config?.Root ?? new JsonObject();
        var servers = GetServers(root);
        var entry = new JsonObject { ["command"] = ServerName, ["args"] = new JsonArray() };

        if (!JsonNode.DeepEquals(servers?[ServerName], entry))
        {
            if (servers is null)
            {
                servers = [];
                root["mcpServers"] = servers;
            }
            servers[ServerName] = entry;
            StrictJsonConfig.Write(configPath, root, config?.Bytes, BeforeConfigWrite);
        }
    }

    public void Unregister(AgentTarget target)
    {
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = StrictJsonConfig.Read(configPath, ValidateShape);

        if (config is not null && GetServers(config.Root) is { } servers && servers.Remove(ServerName))
        {
            StrictJsonConfig.Write(configPath, config.Root, config.Bytes, BeforeConfigWrite);
        }
    }

    static void ValidateShape(JsonObject root, string path)
    {
        if (root.TryGetPropertyValue("mcpServers", out var servers) && servers is not JsonObject)
        {
            throw new InstallerException($"mcpServers in {path} is not a JSON object. Nothing was changed.");
        }
    }

    // ValidateShape has already checked the shape.
    static JsonObject? GetServers(JsonObject root) => root["mcpServers"] as JsonObject;
}
