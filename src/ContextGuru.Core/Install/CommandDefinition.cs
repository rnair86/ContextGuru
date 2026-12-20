namespace ContextGuru.Core.Install;

internal sealed record CommandDefinition(string Name, string ToolName, string? ArgumentHint = null)
{
    private static readonly Dictionary<string, CommandDefinition> Definitions = new CommandDefinition[]
    {
        new("save-context", "save_context", "[name]"),
        new("get-context", "get_context", "[name]"),
        new("list-contexts", "list_contexts"),
        new("remove-context", "remove_context", "<name>"),
    }.ToDictionary(definition => definition.Name, StringComparer.Ordinal);

    public string InstalledName => "cg-" + Name;

    public static IEnumerable<string> Names => Definitions.Keys;

    public static CommandDefinition For(string commandName) =>
        Definitions.TryGetValue(commandName, out var definition)
            ? definition
            : throw new ArgumentException("Unknown command.", nameof(commandName));
}
