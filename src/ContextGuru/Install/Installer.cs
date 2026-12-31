using ContextGuru.Core.Install;
using ContextGuru.Infrastructure.Install;

namespace ContextGuru.Install;

public static class Installer
{
    /// <summary>The agent part of the usage text, for example "claude|codex|cursor".</summary>
    public static string AgentChoices { get; } = string.Join('|', AgentTargets.Names);

    static readonly string Usage = $"Usage: contextguru install|uninstall --agent {AgentChoices} | install --all [--dry-run] | agents --list";

    const string BackupPolicy = "existing config and unmarked command files are copied to .bak, then .bak.1, .bak.2";

    /// <summary>Runs "install|uninstall --agent &lt;agent&gt;", "install --all [--dry-run]", or "agents --list". Returns 0 on success, 2 for bad arguments, 1 for a failure.</summary>
    public static int Run(string[] args, string baseFolder, TextWriter output, TextWriter error, string? searchPath = null)
    {
        if (args is ["agents", "--list"])
        {
            foreach (var detection in new AgentInstaller(baseFolder).DetectAgents(searchPath))
            {
                output.WriteLine(Format(detection));
            }
            return 0;
        }

        if (args is ["install", "--all", "--dry-run"])
        {
            var previews = new AgentInstaller(baseFolder).PreviewAgents(searchPath);
            if (previews.Count == 0)
            {
                output.WriteLine("No detected agents.");
                return 0;
            }

            foreach (var preview in previews)
            {
                WritePreview(output, preview);
            }
            return 0;
        }

        if (args is ["install", "--all"])
        {
            var results = new AgentInstaller(baseFolder).InstallAll(searchPath);
            if (results.Count == 0)
            {
                output.WriteLine("No detected agents.");
                return 0;
            }

            var failed = false;
            foreach (var result in results)
            {
                if (result.Succeeded)
                {
                    output.WriteLine($"Installed ContextGuru for {result.Agent}.");
                }
                else
                {
                    error.WriteLine($"Error installing ContextGuru for {result.Agent}: {OneLine(result.Error)}");
                    failed = true;
                }
            }
            return failed ? 1 : 0;
        }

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

    static void WritePreview(TextWriter output, AgentInstallPreview preview)
    {
        if (!preview.Detection.IsDetected)
        {
            output.WriteLine($"{preview.Detection.Agent}: skipped (unknown {preview.Detection.Path}: {OneLine(preview.Detection.Reason)})");
            return;
        }

        output.WriteLine(Format(preview.Detection));
        output.WriteLine($"  config: {preview.ConfigPath}");
        foreach (var commandPath in preview.CommandPaths)
        {
            output.WriteLine($"  command: {commandPath}");
        }
        output.WriteLine($"  backup: {BackupPolicy}");
        if (preview.Warning is not null)
        {
            output.WriteLine($"  warning: {preview.Warning}");
        }
    }

    static string Format(AgentDetection detection) => detection.Kind switch
    {
        AgentEvidenceKind.Cli => $"{detection.Agent}: cli {detection.Path}",
        AgentEvidenceKind.Config => $"{detection.Agent}: config {detection.Path}",
        AgentEvidenceKind.Unknown => $"{detection.Agent}: unknown {detection.Path}: {OneLine(detection.Reason)}",
        _ => throw new ArgumentOutOfRangeException(nameof(detection), detection.Kind, null),
    };

    static string OneLine(string? reason) => (reason ?? "").ReplaceLineEndings(" ").Trim();
}
