using System.Diagnostics.CodeAnalysis;
using ContextGuru.Core.Models;

namespace ContextGuru.Core.Operations;

public sealed record OperationOutcome<T>(bool IsError, string? ErrorMessage, T? Value)
{
    [SuppressMessage("Design", "CA1000", Justification = "Factory methods on the outcome record match the Core operations contract.")]
    public static OperationOutcome<T> Ok(T value) => new(false, null, value);

    [SuppressMessage("Design", "CA1000", Justification = "Factory methods on the outcome record match the Core operations contract.")]
    public static OperationOutcome<T> Error(string message) => new(true, message, default);
}

public sealed record SaveContextOutput(SaveResult Saved, ProjectInfo Project);

public sealed record GetContextOutput(bool Found, ProjectInfo Project, ContextRecord? Record, string? WrappedBody, string? AgentInstructions);

public sealed record ListContextsOutput(ProjectInfo Project, IReadOnlyList<ContextListItem> Items);

public sealed record RemoveContextOutput(bool Removed, string Name, string? Summary, ProjectInfo Project);
