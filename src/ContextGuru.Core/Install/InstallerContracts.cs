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

public enum AgentEvidenceKind
{
    Cli,
    Config,
    Unknown,
}

/// <summary>One local detection result: the agent and the evidence found, or why the evidence could not be read.</summary>
public sealed record AgentDetection(string Agent, AgentEvidenceKind Kind, string? Path, string? Reason = null)
{
    public bool IsDetected => Kind is AgentEvidenceKind.Cli or AgentEvidenceKind.Config;
}

/// <summary>Read-only preview of what installing ContextGuru for one detected agent would touch.</summary>
public sealed record AgentInstallPreview(
    AgentDetection Detection,
    string? ConfigPath,
    IReadOnlyList<string> CommandPaths,
    string? Warning = null);

/// <summary>Outcome of attempting to install ContextGuru for one detected agent.</summary>
public sealed record AgentInstallResult(string Agent, bool Succeeded, string? Error = null);

public enum AgentProbeStatus
{
    Verified,
    Unverified,
    Failed,
}

/// <summary>Read-only verification report for one agent registration.</summary>
public sealed record AgentDoctorReport(
    string Agent,
    string ConfigPath,
    string? Command,
    IReadOnlyList<string> CommandArgs,
    IReadOnlyList<string> MissingCommands,
    IReadOnlyList<string> UnmanagedCommands,
    AgentProbeStatus ProbeStatus,
    IReadOnlyList<string> Tools,
    string? Detail = null)
{
    public bool IsHealthy =>
        MissingCommands.Count == 0
        && UnmanagedCommands.Count == 0
        && ProbeStatus != AgentProbeStatus.Failed;
}
