using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

public sealed class JsonAgentConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";

    // Invalid bytes must fail the parse: the default decoder would turn them into U+FFFD and the rewrite would keep that.
    internal static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    // Duplicate keys anywhere in the file are a parse failure: JsonNode would otherwise keep or lose one silently.
    internal static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    // Relaxed escaping keeps characters such as < > & ' and non-ASCII text as the user wrote them.
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Test hook, called once the config's temp file is written, just before the re-check and the replace. Lets a test change the file at that moment.
    internal Action<string>? BeforeConfigWrite { get; init; }

    public IReadOnlyCollection<string> Agents => ["claude", "cursor", "antigravity"];

    public void Register(AgentTarget target)
    {
        // Parse first: a bad configuration must stop everything before any write.
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = ReadConfig(configPath);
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
            WriteConfig(configPath, root, config?.Bytes);
        }
    }

    public void Unregister(AgentTarget target)
    {
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = ReadConfig(configPath);

        if (config is not null && GetServers(config.Root) is { } servers && servers.Remove(ServerName))
        {
            WriteConfig(configPath, config.Root, config.Bytes);
        }
    }

    // The parsed configuration with the exact bytes it was read from.
    sealed record ConfigFile(byte[] Bytes, JsonObject Root);

    // Returns null when the file does not exist. Anything that is not a JSON object with an object-valued mcpServers is rejected.
    static ConfigFile? ReadConfig(string path)
    {
        if (AtomicFileWriter.ReadBytes(path) is not { } bytes)
        {
            return null;
        }

        try
        {
            // Decode the bytes ourselves: File.ReadAllText switches to a lenient decoder when it finds a BOM.
            var utf8 = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsSpan(Encoding.UTF8.Preamble.Length) : bytes;
            var root = JsonNode.Parse(StrictUtf8.GetString(utf8), documentOptions: ParseOptions) as JsonObject
                ?? throw new InstallerException($"{path} is not a JSON object. Nothing was changed.");
            if (root.TryGetPropertyValue("mcpServers", out var servers) && servers is not JsonObject)
            {
                throw new InstallerException($"mcpServers in {path} is not a JSON object. Nothing was changed.");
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

    // ReadConfig has already checked the shape.
    static JsonObject? GetServers(JsonObject root) => root["mcpServers"] as JsonObject;

    void WriteConfig(string path, JsonObject root, byte[]? original) =>
        AtomicFileWriter.WriteAtomically(path, root.ToJsonString(JsonOptions), backup: original is not null, beforeReplace: () =>
        {
            BeforeConfigWrite?.Invoke(path);
            // Compare the raw bytes with what we read, so an edit made since then is not lost. This narrows the window, it does not close it.
            var current = AtomicFileWriter.ReadBytes(path);
            var unchanged = current is null || original is null ? current == original : current.AsSpan().SequenceEqual(original);
            if (!unchanged)
            {
                throw new InstallerException($"{path} changed while it was being updated. Run the command again.");
            }
        });
}
