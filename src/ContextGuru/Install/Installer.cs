using ContextGuru.Core.Install;
using ContextGuru.Infrastructure.Install;

namespace ContextGuru.Install;

public static class Installer
{
    /// <summary>The agent part of the usage text, for example "claude|codex|cursor".</summary>
    public static string AgentChoices { get; } = string.Join('|', AgentTargets.Names);

    static readonly string Usage = $"Usage: contextguru install|uninstall --agent {AgentChoices}";

    /// <summary>Runs "install|uninstall --agent &lt;agent&gt;". Returns 0 on success, 2 for bad arguments, 1 for a failure.</summary>
    public static int Run(string[] args, string baseFolder, TextWriter output, TextWriter error)
    {
        if (args is not [("install" or "uninstall") and var verb, "--agent", var agent] || !AgentTargets.Names.Contains(agent))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var installer = new AgentInstaller(baseFolder);
            if (verb == "install")
            {
                installer.Install(agent);
                output.WriteLine($"Installed ContextGuru for {agent}.");
            }
            else
            {
                installer.Uninstall(agent);
                output.WriteLine($"Uninstalled ContextGuru for {agent}.");
            }
            return 0;
        }
        catch (Exception e) when (e is InstallerException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Error: {e.Message}");
            return 1;
        }
    }
}
