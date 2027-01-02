using System.Globalization;
using ContextGuru.Core.Operations;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;

namespace ContextGuru;

/// <summary>Searches the current project's handoffs in the terminal, printing metadata only.</summary>
public static class ContextSearcher
{
    public static async Task<int> RunAsync(TextWriter output, TextWriter error, string query)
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
        try
        {
            var outcome = await operations.SearchAsync(query);
            if (!outcome.TryGetValue(out var result, out var errorMessage))
            {
                error.WriteLine(ContextLister.PrintableMultiline(errorMessage));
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
                output.WriteLine($"{ContextLister.Printable(item.Name)}  {ContextLister.Printable(item.SourceAgent ?? "-")}  {timestamp}  {ContextLister.Printable(item.Summary)}");
            }
            return 0;
        }
        catch (Exception e)
        {
            // GuardAsync turns known failures into outcomes; anything else (for example a missing table) still reports cleanly here.
            error.WriteLine(ContextLister.PrintableMultiline(e.Message));
            return 1;
        }
    }
}
