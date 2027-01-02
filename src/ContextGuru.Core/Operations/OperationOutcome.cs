using System.Diagnostics.CodeAnalysis;
using ContextGuru.Core.Models;
using ContextGuru.Core.Projects;

namespace ContextGuru.Core.Operations;

public sealed class OperationOutcome<T>
{
    private readonly T? _value;
    private readonly string? _errorMessage;

    private OperationOutcome(bool isError, string? errorMessage, T? value)
    {
        IsError = isError;
        _errorMessage = errorMessage;
        _value = value;
    }

    public bool IsError { get; }
    public string? ErrorMessage => _errorMessage;
    public T? Value => _value;

    public bool TryGetValue([NotNullWhen(true)] out T? value, [NotNullWhen(false)] out string? errorMessage)
    {
        if (IsError)
        {
            value = default;
            errorMessage = _errorMessage!;
            return false;
        }

        value = _value!;
        errorMessage = null;
        return true;
    }

    [SuppressMessage("Design", "CA1000", Justification = "Factory methods on the outcome type match the Core operations contract.")]
    public static OperationOutcome<T> Ok(T value) => new(false, null, value);

    [SuppressMessage("Design", "CA1000", Justification = "Factory methods on the outcome type match the Core operations contract.")]
    public static OperationOutcome<T> Error(string message) => new(true, message, default);
}

public sealed record SaveContextOutput(SaveResult Saved, ProjectInfo Project, string? Warning = null);

public sealed record FoundContext(ContextRecord Record, string WrappedBody, string AgentInstructions);

public sealed record SuggestedContext(string Name, string Summary, DateTimeOffset UpdatedAt, string? SourceAgent, string? Branch, bool MatchesCurrentBranch);

public sealed record GetContextOutput(ProjectInfo Project, FoundContext? Found, IReadOnlyList<SuggestedContext> Suggestions, GitRevisionDrift GitDrift, GitFileChanges FileChanges);

public sealed record ListContextsOutput(ProjectInfo Project, IReadOnlyList<ContextListItem> Items);

public sealed record RemoveContextOutput(bool Removed, string Name, string? Summary, ProjectInfo Project);
