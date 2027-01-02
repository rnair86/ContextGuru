using ContextGuru.Core.Models;

namespace ContextGuru.Core.Storage;

public interface IContextStore
{
    SaveResult Save(ProjectInfo project, string? name, string summary, string body, string? sourceAgent);

    ContextRecord? GetLatest(ProjectInfo project);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716", Justification = "Get is the specified API name. This is a C# only tool.")]
    ContextRecord? Get(ProjectInfo project, string name);

    /// <summary>Metadata only, newest first.</summary>
    IReadOnlyList<ContextListItem> List(ProjectInfo project);

    /// <summary>Metadata only, newest first, for handoffs whose name, summary or body contains the query as a literal case-sensitive substring.</summary>
    IReadOnlyList<ContextListItem> Search(ProjectInfo project, string query);

    /// <summary>Full records including bodies, newest first, read in one query so a caller sees one consistent snapshot.</summary>
    IReadOnlyList<ContextRecord> ListWithBodies(ProjectInfo project);

    /// <summary>Returns history snapshots for a named handoff, oldest revision first. Empty if no history.</summary>
    IReadOnlyList<ContextHistoryItem> GetHistory(ProjectInfo project, string name);

    /// <summary>Returns the deleted record, or null if there was none.</summary>
    ContextRecord? Remove(ProjectInfo project, string name);
}
