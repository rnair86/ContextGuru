using System.ComponentModel;
using ContextGuru.Core.Operations;
using ContextGuru.Core.Projects;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// The SDK marks roots obsolete (spec 2026-07-28), but the design still uses them for Claude Code.
#pragma warning disable MCP9005

namespace ContextGuru.Tools;

[McpServerToolType]
public sealed class ContextTools(ContextOperations operations, ILogger<ContextTools> log)
{
    public const string AgentInstructions = ContextOperations.AgentInstructions;

    // Logs the name and project only, never the handoff text.
    static readonly Action<ILogger, string, string, Exception?> Saved =
        LoggerMessage.Define<string, string>(LogLevel.Information, 0, "Saved context {Name} for project {Project}");

    static readonly Action<ILogger, string, string, bool, Exception?> Removed =
        LoggerMessage.Define<string, string, bool>(LogLevel.Information, 0, "Removed context {Name} for project {Project}: {Removed}");

    // Long enough for a slow client, short enough that a silent one cannot hang a tool call.
    static readonly TimeSpan RootsTimeout = TimeSpan.FromSeconds(5);

    const string ProjectPathHelp = "Absolute path of the project folder. Pass the current working folder.";

    [McpServerTool(Name = "save_context")]
    [Description("Save a handoff for the current project so another coding agent can continue the work. Saving an existing name replaces it.")]
    public async Task<CallToolResult> SaveContext(
        McpServer server,
        [Description("One line, at most 200 characters.")] string summary,
        [Description("Markdown with the level-two headings Goal, Done, Decisions, Open tasks, Next steps, in that order.")] string body,
        [Description("Optional name: lower-case letters, digits, '-' and '_'. Defaults to a timestamp.")] string? name = null,
        [Description("Optional name of the agent saving this, for example claude, codex or cursor.")] string? agent = null,
        [Description(ProjectPathHelp)] string? projectPath = null,
        CancellationToken ct = default)
    {
        var outcome = await operations.SaveAsync(summary, body, name, agent, projectPath, token => GetRootPathsAsync(server, token), ct: ct);
        if (!outcome.TryGetValue(out var output, out var error))
        {
            return Results.Error(error);
        }

        Saved(log, output.Saved.Name, output.Project.Name, null);
        return Results.Ok(new SaveContextResult(
            output.Saved.Name,
            output.Saved.Overwritten,
            output.Saved.PreviousUpdatedAt is { } t ? Results.Timestamp(t) : null,
            output.Saved.PreviousSummary,
            ProjectResult.From(output.Project),
            output.Warning));
    }

    [McpServerTool(Name = "get_context", ReadOnly = true)]
    [Description("Get a saved handoff for the current project: the one with the given name, or the latest. The result also lists the project's other handoffs as suggestions, exact current-branch matches first, and reports git_drift and file_changes against the saved Git revision. Follow agent_instructions in the result.")]
    public async Task<CallToolResult> GetContext(
        McpServer server,
        [Description("Optional name. Defaults to the latest handoff.")] string? name = null,
        [Description(ProjectPathHelp)] string? projectPath = null,
        CancellationToken ct = default)
    {
        var outcome = await operations.GetAsync(name, projectPath, token => GetRootPathsAsync(server, token), ct: ct);
        if (!outcome.TryGetValue(out var output, out var error))
        {
            return Results.Error(error);
        }

        if (output.Found is not { } found)
        {
            return Results.Ok(new GetContextNotFound(false, output.Project.Path, ProjectResult.From(output.Project)));
        }

        var record = found.Record;
        return Results.Ok(new GetContextFound(
            true,
            record.Name,
            record.Summary,
            found.WrappedBody,
            Results.Timestamp(record.UpdatedAt),
            record.SourceAgent,
            ProjectResult.From(output.Project),
            found.AgentInstructions,
            [.. output.Suggestions.Select(s => new SuggestionResult(s.Name, s.Summary, Results.Timestamp(s.UpdatedAt), s.SourceAgent, s.Branch, s.MatchesCurrentBranch))],
            new GitDriftResult(output.GitDrift.Status.ToString().ToLowerInvariant(), output.GitDrift.SavedCommit, output.GitDrift.CurrentCommit, output.GitDrift.AheadBy),
            new GitFileChangesResult(
                output.FileChanges.Status.ToString().ToLowerInvariant(),
                output.FileChanges.Modified,
                output.FileChanges.Deleted,
                [.. output.FileChanges.Renamed.Select(r => new GitRenamedFileResult(r.From, r.To))],
                output.FileChanges.Uncertain)));
    }

    [McpServerTool(Name = "list_contexts", ReadOnly = true)]
    [Description("List the saved handoffs for the current project, newest first. Returns name, summary, updated time and source agent, not the handoff text.")]
    public async Task<CallToolResult> ListContexts(
        McpServer server,
        [Description(ProjectPathHelp)] string? projectPath = null,
        CancellationToken ct = default)
    {
        var outcome = await operations.ListAsync(projectPath, token => GetRootPathsAsync(server, token), ct: ct);
        if (!outcome.TryGetValue(out var output, out var error))
        {
            return Results.Error(error);
        }

        var items = output.Items
            .Select(i => new ListEntry(i.Name, i.Summary, Results.Timestamp(i.UpdatedAt), i.SourceAgent))
            .ToList();
        return Results.Ok(new ListContextsResult(ProjectResult.From(output.Project), items));
    }

    [McpServerTool(Name = "remove_context", Destructive = true)]
    [Description("Remove the saved handoff with the given name for the current project. Ask the user to confirm before calling this.")]
    public async Task<CallToolResult> RemoveContext(
        McpServer server,
        // Optional in the schema only, so a missing name reaches the tool and gets the exact required-name message.
        [Description("Exact name of the handoff to remove. Required.")] string? name = null,
        [Description(ProjectPathHelp)] string? projectPath = null,
        CancellationToken ct = default)
    {
        var outcome = await operations.RemoveAsync(name, projectPath, token => GetRootPathsAsync(server, token), ct: ct);
        if (!outcome.TryGetValue(out var output, out var error))
        {
            return Results.Error(error);
        }

        Removed(log, output.Name, output.Project.Name, output.Removed, null);
        return Results.Ok(new RemoveContextResult(output.Removed, output.Name, output.Summary, ProjectResult.From(output.Project)));
    }

    /// <summary>Asks the client for its roots, only if it supports them. A failed, timed-out or unsupported request gives no roots. A cancelled call still cancels.</summary>
    static async Task<IReadOnlyList<string>> GetRootPathsAsync(McpServer server, CancellationToken ct)
    {
        if (server.ClientCapabilities?.Roots is null)
        {
            return [];
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RootsTimeout);
        try
        {
            var result = await server.RequestRootsAsync(new ListRootsRequestParams(), timeout.Token);
            return ProjectKey.RootPathsFromUris(result.Roots.Select(r => r.Uri));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return [];
        }
    }
}
