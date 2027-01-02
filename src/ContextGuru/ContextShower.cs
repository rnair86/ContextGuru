using System.Globalization;
using ContextGuru.Core.Operations;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;

namespace ContextGuru;

/// <summary>Shows one handoff in the terminal: header, summary, and the delimited body from get.</summary>
public static class ContextShower
{
    public static async Task<int> RunAsync(TextWriter output, TextWriter error, string? name)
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
            var outcome = await operations.GetAsync(name);
            if (!outcome.TryGetValue(out var result, out var errorMessage))
            {
                error.WriteLine(ContextLister.PrintableMultiline(errorMessage));
                return 1;
            }

            if (result.Found is null)
            {
                error.WriteLine(string.IsNullOrWhiteSpace(name) ? "No handoffs found." : $"No handoff named '{ContextLister.Printable(name)}' found.");
                return 1;
            }

            var found = result.Found;
            var record = found.Record;
            var timestamp = record.UpdatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            output.WriteLine($"{ContextLister.Printable(record.Name)}  {ContextLister.Printable(record.SourceAgent ?? "-")}  {timestamp}");
            output.WriteLine(ContextLister.Printable(record.Summary));
            output.WriteLine(ContextLister.PrintableMultiline(found.WrappedBody));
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
