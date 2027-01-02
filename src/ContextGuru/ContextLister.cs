using System.Globalization;
using ContextGuru.Core.Operations;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;

namespace ContextGuru;

/// <summary>Lists the current project's handoff metadata in the terminal, without bodies.</summary>
public static class ContextLister
{
    public static async Task<int> RunAsync(TextWriter output, TextWriter error)
    {
        string? dbPath = null;
        SqliteStartupMigration migration;
        try
        {
            dbPath = SqliteContextStore.ResolveDatabasePath(Environment.GetEnvironmentVariable("CONTEXTGURU_DB"));
            migration = new SqliteStartupMigration(dbPath);
        }
        catch (Exception e)
        {
            migration = new SqliteStartupMigration(e);
        }

        var operations = new ContextOperations(
            new SqliteContextStore(dbPath ?? "", TimeProvider.System),
            migration,
            new FileSystemProjectResolver());
        var outcome = await operations.ListAsync();
        if (!outcome.TryGetValue(out var result, out var errorMessage))
        {
            error.WriteLine(errorMessage);
            return 1;
        }

        if (result.Items.Count == 0)
        {
            output.WriteLine("No handoffs found.");
            return 0;
        }

        foreach (var item in result.Items)
        {
            var timestamp = item.UpdatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            output.WriteLine($"{item.Name}  {item.SourceAgent ?? "-"}  {timestamp}  {item.Summary}");
        }
        return 0;
    }
}
