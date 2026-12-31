using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

public sealed class AgentInstaller(string baseFolder, IEnumerable<IAgentConfigRegistrar>? registrars = null)
{
    private readonly bool _usesDefaultRegistrars = registrars is null;
    private readonly Dictionary<string, IAgentConfigRegistrar> _registrars = ByAgent(registrars ?? DefaultRegistrars(null));

    private static IEnumerable<IAgentConfigRegistrar> DefaultRegistrars(string? searchPath) =>
    [
        new JsonAgentConfigRegistrar(),
        new CodexCliConfigRegistrar { CodexSearchPath = searchPath },
        new OpenCodeConfigRegistrar { OpenCodeSearchPath = searchPath },
        new GrokCliConfigRegistrar { GrokSearchPath = searchPath },
        new MuseCliConfigRegistrar { MuseSearchPath = searchPath },
    ];

    /// <summary>Writes the marked command files and adds or replaces only the "contextguru" server entry.</summary>
    public void Install(string agent)
    {
        var target = AgentTargets.For(agent, baseFolder);
        // The config comes first: a bad configuration must stop everything before the command files are written.
        RegistrarFor(agent).Register(target);

        foreach (var name in AgentTargets.CommandNames)
        {
            var path = AtomicFileWriter.ResolveLink(target.GetCommandPath(name));
            var text = TemplateRenderer.Render(name, target);
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            if (existing == text)
            {
                continue;
            }
            // An existing file that is not ours is kept as a backup.
            AtomicFileWriter.WriteAtomically(path, text, backup: existing is not null && !target.IsManagedCommand(existing));
        }
    }

    /// <summary>Installs ContextGuru for every locally detected agent from <see cref="PreviewAgents"/>, continuing past failures and returning one result per attempted target.</summary>
    public IReadOnlyList<AgentInstallResult> InstallAll(string? searchPath = null)
    {
        var runner = searchPath is not null && _usesDefaultRegistrars
            ? new AgentInstaller(baseFolder, DefaultRegistrars(searchPath))
            : this;
        var results = new List<AgentInstallResult>();
        foreach (var preview in PreviewAgents(searchPath))
        {
            if (!preview.Detection.IsDetected)
            {
                continue;
            }

            try
            {
                runner.Install(preview.Detection.Agent);
                results.Add(new(preview.Detection.Agent, true));
            }
            catch (Exception e) when (e is InstallerException or IOException or UnauthorizedAccessException)
            {
                results.Add(new(preview.Detection.Agent, false, e.Message));
            }
        }
        return results;
    }

    /// <summary>Detects supported agents installed locally and returns the paths and risks an install would touch, without changing anything or running agent CLIs.</summary>
    public IReadOnlyList<AgentInstallPreview> PreviewAgents(string? searchPath = null)
    {
        var previews = new List<AgentInstallPreview>();
        foreach (var detection in DetectAgents(searchPath))
        {
            if (!detection.IsDetected)
            {
                previews.Add(new(detection, null, []));
                continue;
            }

            var target = AgentTargets.For(detection.Agent, baseFolder);
            var commandPaths = AgentTargets.CommandNames.Select(target.GetCommandPath).ToArray();
            var warning = detection.Agent == "codex"
                ? "codex mcp add rewrites every [mcp_servers.*] table in config.toml and can drop comments or unknown keys."
                : null;
            previews.Add(new(detection, target.ConfigPath, commandPaths, warning));
        }
        return previews;
    }

    /// <summary>Detects supported agents installed locally without changing anything.</summary>
    public IReadOnlyList<AgentDetection> DetectAgents(string? searchPath = null)
    {
        var path = searchPath ?? Environment.GetEnvironmentVariable("PATH");
        var detections = new List<AgentDetection>();
        foreach (var agent in AgentTargets.Names)
        {
            if (AgentCliSpecs.ForAgent(agent) is { } spec && AgentCli.TryFind(spec, path) is { } cliPath)
            {
                if (Probe(agent, AgentEvidenceKind.Cli, cliPath) is { } cli)
                {
                    detections.Add(cli);
                    continue;
                }
            }

            if (Probe(agent, AgentEvidenceKind.Config, AgentTargets.For(agent, baseFolder).ConfigPath) is { } config)
            {
                detections.Add(config);
            }
        }
        return detections;
    }

    static AgentDetection? Probe(string agent, AgentEvidenceKind kind, string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                return new(agent, AgentEvidenceKind.Unknown, path, "path is a directory.");
            }
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
            }
            return new(agent, kind, path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(agent, AgentEvidenceKind.Unknown, path, e.Message);
        }
    }

    /// <summary>Removes the marked command files and the "contextguru" server entry. Everything else stays.</summary>
    public void Uninstall(string agent)
    {
        var target = AgentTargets.For(agent, baseFolder);
        RegistrarFor(agent).Unregister(target);

        foreach (var name in AgentTargets.CommandNames)
        {
            var path = target.GetCommandPath(name);
            if (File.Exists(path) && target.IsManagedCommand(File.ReadAllText(path)))
            {
                File.Delete(path);
            }
        }
    }

    private static Dictionary<string, IAgentConfigRegistrar> ByAgent(IEnumerable<IAgentConfigRegistrar> registrars)
    {
        var byAgent = new Dictionary<string, IAgentConfigRegistrar>();
        foreach (var registrar in registrars)
        {
            foreach (var agent in registrar.Agents)
            {
                if (!byAgent.TryAdd(agent, registrar))
                {
                    throw new InvalidOperationException($"More than one config registrar claims agent {agent}.");
                }
            }
        }
        return byAgent;
    }

    private IAgentConfigRegistrar RegistrarFor(string agent) =>
        _registrars.TryGetValue(agent, out var registrar)
            ? registrar
            : throw new InstallerException($"No config registrar configured for {agent}.");
}
