using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>Registers the server in the Grok Build configuration by running the Grok CLI, which owns the TOML file.</summary>
public sealed class GrokCliConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";
    const string MissingServerMessage = "No MCP server named 'contextguru' in user or project config";

    static readonly AgentCliSpec Cli = new("grok", "Grok Build CLI", ["grok.exe", "grok.cmd"], "GROK_HOME");

    // Test hook: the value searched for grok instead of the PATH environment variable.
    internal string? GrokSearchPath { get; init; }

    public IReadOnlyCollection<string> Agents => ["grok"];

    // Grok owns its TOML and `grok mcp add` is add-or-update (byte-identical when unchanged).
    // RunWithBackup drops the backup when the config bytes match afterwards.
    public void Register(AgentTarget target)
    {
        var grokPath = FindGrok();
        var home = Path.GetDirectoryName(target.ConfigPath)!;
        Directory.CreateDirectory(home);
        AgentCli.RunWithBackup(target.ConfigPath, () => AgentCli.RunChecked(Cli, grokPath, home, "mcp", "add", ServerName, "--", ServerName));
    }

    public void Unregister(AgentTarget target)
    {
        // No config means nothing is registered, so grok is not needed.
        if (!Path.Exists(target.ConfigPath))
        {
            return;
        }

        var grokPath = FindGrok();
        var home = Path.GetDirectoryName(target.ConfigPath)!;
        AgentCli.RunWithBackup(target.ConfigPath, () =>
        {
            var (code, _, stderr) = AgentCli.Run(Cli, grokPath, home, "mcp", "remove", ServerName);
            if (code == 0 || (code == 1 && stderr.Contains(MissingServerMessage, StringComparison.Ordinal)))
            {
                return;
            }
            throw new InstallerException(stderr.Trim() is { Length: > 0 } message ? message : $"{Cli.Command} mcp remove failed with exit code {code}.");
        });
    }

    string FindGrok()
    {
        try
        {
            return AgentCli.Find(Cli, GrokSearchPath ?? Environment.GetEnvironmentVariable("PATH"));
        }
        catch (InstallerException)
        {
            throw new InstallerException("Could not find grok on the PATH. Install the Grok Build CLI and add its bin folder to the PATH.");
        }
    }
}
