using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

public sealed class AgentInstaller(string baseFolder, IEnumerable<IAgentConfigRegistrar>? registrars = null)
{
    private readonly Dictionary<string, IAgentConfigRegistrar> _registrars = ByAgent(registrars ?? [new JsonAgentConfigRegistrar(), new CodexCliConfigRegistrar(), new OpenCodeConfigRegistrar(), new GrokCliConfigRegistrar(), new MuseCliConfigRegistrar()]);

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

    /// <summary>Detects supported agents installed locally without changing anything.</summary>
    public IReadOnlyList<AgentDetection> DetectAgents(string? searchPath = null)
    {
        var path = searchPath ?? Environment.GetEnvironmentVariable("PATH");
        var detections = new List<AgentDetection>();
        foreach (var agent in AgentTargets.Names)
        {
            AgentDetection? unknown = null;
            if (AgentCliSpecs.ForAgent(agent) is { } spec && AgentCli.TryFind(spec, path) is { } cliPath)
            {
                var cli = Probe(agent, AgentEvidenceKind.Cli, cliPath);
                if (cli is { IsDetected: true })
                {
                    detections.Add(cli);
                    continue;
                }
                if (cli is not null)
                {
                    unknown = cli;
                }
            }

            var config = Probe(agent, AgentEvidenceKind.Config, AgentTargets.For(agent, baseFolder).ConfigPath);
            if (config is { IsDetected: true })
            {
                detections.Add(config);
                continue;
            }
            if (config is not null && unknown is null)
            {
                unknown = config;
            }
            if (unknown is not null)
            {
                detections.Add(unknown);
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
