namespace ContextGuru.Core.Install;

/// <summary>An expected install failure (bad configuration, unsupported agent).</summary>
public sealed class InstallerException(string message) : Exception(message);

/// <summary>Real seam with two concrete adapters: JSON config files (Claude/Cursor) and Codex CLI (TOML).</summary>
public interface IAgentConfigRegistrar
{
    ConfigFormat Format { get; }
    void Register(AgentTarget target);
    void Unregister(AgentTarget target);
}
