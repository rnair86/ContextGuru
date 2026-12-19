namespace ContextGuru.Core.Install;

internal sealed record CommandDefinition(string Name, string ToolName, string? ArgumentHint = null)
{
    private static readonly Dictionary<string, (string ToolName, string? ArgumentHint)> Definitions = new(StringComparer.Ordinal)
    {
        ["save-context"] = ("save_context", "[name]"),
        ["get-context"] = ("get_context", "[name]"),
        ["list-contexts"] = ("list_contexts", null),
        ["remove-context"] = ("remove_context", "<name>"),
    };

    public string InstalledName => "cg-" + Name;

    public static IEnumerable<string> Names => Definitions.Keys;

    public static CommandDefinition For(string commandName) =>
        Definitions.TryGetValue(commandName, out var definition)
            ? new(commandName, definition.ToolName, definition.ArgumentHint)
            : throw new ArgumentException("Unknown command.", nameof(commandName));
}
