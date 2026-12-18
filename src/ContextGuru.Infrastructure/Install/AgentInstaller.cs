using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

public sealed class AgentInstaller(string baseFolder, IEnumerable<IAgentConfigRegistrar>? registrars = null)
{
    private readonly Dictionary<ConfigFormat, IAgentConfigRegistrar> _registrars =
        (registrars ?? [new JsonAgentConfigRegistrar(), new CodexCliConfigRegistrar()])
            .ToDictionary(r => r.Format);

    /// <summary>Writes the marked command files and adds or replaces only the "contextguru" server entry.</summary>
    public void Install(string agent)
    {
        var target = AgentTargets.For(agent, baseFolder);
        // The config comes first: a bad configuration must stop everything before the command files are written.
        RegistrarFor(target).Register(target);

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

    /// <summary>Removes the marked command files and the "contextguru" server entry. Everything else stays.</summary>
    public void Uninstall(string agent)
    {
        var target = AgentTargets.For(agent, baseFolder);
        RegistrarFor(target).Unregister(target);

        foreach (var name in AgentTargets.CommandNames)
        {
            var path = target.GetCommandPath(name);
            if (File.Exists(path) && target.IsManagedCommand(File.ReadAllText(path)))
            {
                File.Delete(path);
            }
        }
    }

    private IAgentConfigRegistrar RegistrarFor(AgentTarget target) =>
        _registrars.TryGetValue(target.ConfigFormat, out var registrar)
            ? registrar
            : throw new InstallerException($"No config registrar configured for {target.ConfigFormat}.");
}
