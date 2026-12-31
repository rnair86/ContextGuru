using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>Strict UTF-8, comment-free, duplicate-key-rejecting JSON config reader and atomic writer shared by JSON-based registrars.</summary>
internal static class StrictJsonConfig
{
    // Invalid bytes must fail the parse: the default decoder would turn them into U+FFFD and the rewrite would keep that.
    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    // Duplicate keys anywhere in the file are a parse failure: JsonNode would otherwise keep or lose one silently.
    internal static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    // Relaxed escaping keeps characters such as < > & ' and non-ASCII text as the user wrote them.
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The parsed configuration with the exact bytes it was read from.
    internal sealed record ConfigFile(byte[] Bytes, JsonObject Root);

    // Returns null when the file does not exist.
    internal static ConfigFile? Read(string path, Action<JsonObject, string> validateShape)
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
            validateShape(root, path);
            return new ConfigFile(bytes, root);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InstallerException($"Cannot parse {path}: {e.Message} Nothing was changed.");
        }
        catch (DecoderFallbackException)
        {
            throw new InstallerException($"{path} is not valid UTF-8. Nothing was changed.");
        }
    }

    // JsonNode decodes strings lazily, so a lone surrogate throws InvalidOperationException here; treat it as not equal so it gets replaced.
    internal static bool EntryEquals(JsonNode? left, JsonNode? right)
    {
        try
        {
            return JsonNode.DeepEquals(left, right);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static void Write(string path, JsonObject root, byte[]? original, Action<string>? beforeConfigWrite = null)
    {
        string json;
        try
        {
            json = root.ToJsonString(JsonOptions);
        }
        catch (InvalidOperationException e)
        {
            throw new InstallerException($"Cannot serialize {path}: {e.Message} Nothing was changed.");
        }

        AtomicFileWriter.WriteAtomically(path, json, backup: original is not null, beforeReplace: () =>
        {
            beforeConfigWrite?.Invoke(path);
            // Compare the raw bytes with what we read, so an edit made since then is not lost. This narrows the window, it does not close it.
            var current = AtomicFileWriter.ReadBytes(path);
            var unchanged = current is null || original is null ? current == original : current.AsSpan().SequenceEqual(original);
            if (!unchanged)
            {
                throw new InstallerException($"{path} changed while it was being updated. Run the command again.");
            }
        });
    }
}
