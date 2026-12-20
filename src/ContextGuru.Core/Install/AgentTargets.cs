namespace ContextGuru.Core.Install;

public enum ConfigFormat
{
    Json,
    Toml,
}

public sealed record AgentTarget(string Agent, string ConfigPath, ConfigFormat ConfigFormat, string CommandFolder,
    string FileExtension, string ArgsPlaceholder, string ToolName, string MarkerLine, bool UsesSkillLayout = false, bool IncludeInvocationHints = false)
{
    public string GetCommandPath(string commandName)
    {
        var name = CommandDefinition.For(commandName).InstalledName;
        return UsesSkillLayout
            ? Path.Combine(CommandFolder, name, "SKILL.md")
            : Path.Combine(CommandFolder, name + FileExtension);
    }

    public bool IsManagedCommand(string content)
    {
        using var reader = new StringReader(content);
        if (UsesSkillLayout)
        {
            if (reader.ReadLine() != "---")
            {
                return false;
            }

            string? line;
            do
            {
                line = reader.ReadLine();
            }
            while (line is not null and not "---");

            if (line is null)
            {
                return false;
            }
        }

        return reader.ReadLine() == MarkerLine;
    }
}

public static class AgentTargets
{
    internal const string ManagedMarker = "<!-- contextguru:managed v1 -->";

    public static IEnumerable<string> CommandNames => CommandDefinition.Names;

    /// <summary>Every agent name accepted by <see cref="For"/>. Add a name here and an arm there.</summary>
    public static IReadOnlyList<string> Names { get; } = ["claude", "codex", "cursor", "antigravity", "opencode", "grok", "muse"];

    public static AgentTarget For(string agent, string baseFolder) => agent switch
    {
        "claude" => new(agent, Path.Combine(baseFolder, ".claude.json"), ConfigFormat.Json,
            Path.Combine(baseFolder, ".claude", "commands"), ".md", "$ARGUMENTS", "mcp__contextguru__{0}", ManagedMarker),
        "codex" => new(agent, Path.Combine(baseFolder, ".codex", "config.toml"), ConfigFormat.Toml,
            Path.Combine(baseFolder, ".agents", "skills"), ".md", "the text after the skill name", "{0}",
            ManagedMarker, UsesSkillLayout: true),
        "cursor" => new(agent, Path.Combine(baseFolder, ".cursor", "mcp.json"), ConfigFormat.Json,
            Path.Combine(baseFolder, ".cursor", "commands"), ".md", "the text after the command name", "contextguru-{0}", ManagedMarker),
        "antigravity" => new(agent, Path.Combine(baseFolder, ".gemini", "config", "mcp_config.json"), ConfigFormat.Json,
            Path.Combine(baseFolder, ".gemini", "config", "skills"), ".md", "the text after the skill name", "{0}",
            ManagedMarker, UsesSkillLayout: true),
        "opencode" => new(agent, Path.Combine(baseFolder, ".config", "opencode", "opencode.json"), ConfigFormat.Json,
            Path.Combine(baseFolder, ".config", "opencode", "commands"), ".md", "$ARGUMENTS", "contextguru_{0}", ManagedMarker),
        "grok" => new(agent, Path.Combine(baseFolder, ".grok", "config.toml"), ConfigFormat.Toml,
            Path.Combine(baseFolder, ".grok", "skills"), ".md", "$ARGUMENTS", "contextguru__{0}",
            ManagedMarker, UsesSkillLayout: true, IncludeInvocationHints: true),
        "muse" => new(agent, Path.Combine(baseFolder, ".config", "muse", "settings.json"), ConfigFormat.Json,
            Path.Combine(baseFolder, ".config", "muse", "skills"), ".md", "the text after the skill name", "mcp__contextguru__{0}",
            ManagedMarker, UsesSkillLayout: true),
        _ => throw new ArgumentException("Unknown agent.", nameof(agent)),
    };
}
