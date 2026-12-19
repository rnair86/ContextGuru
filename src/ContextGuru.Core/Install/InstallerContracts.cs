namespace ContextGuru.Core.Install;

/// <summary>An expected install failure (bad configuration, unsupported agent).</summary>
public sealed class InstallerException(string message) : Exception(message);

/// <summary>Seam for registering and unregistering the MCP server in an agent's global configuration.</summary>
public interface IAgentConfigRegistrar
{
    /// <summary>The agent names this registrar handles. Each name belongs to exactly one registrar.</summary>
    IReadOnlyCollection<string> Agents { get; }
    void Register(AgentTarget target);
    void Unregister(AgentTarget target);
}
