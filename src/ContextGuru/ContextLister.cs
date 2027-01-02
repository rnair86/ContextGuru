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
        try
        {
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
                output.WriteLine($"{Printable(item.Name)}  {Printable(item.SourceAgent ?? "-")}  {timestamp}  {Printable(item.Summary)}");
            }
            return 0;
        }
        catch (Exception e)
        {
            // GuardAsync turns known failures into outcomes; anything else (for example a missing table) still reports cleanly here.
            error.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Replaces terminal control and bidi characters in stored text with spaces, so a printed line cannot spoof terminal output.</summary>
    static string Printable(string value)
    {
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (char.IsControl(c)
                || (c is '\u061C' or '\u200E' or '\u200F' or '\u2028' or '\u2029')
                || ('\u202A' <= c && c <= '\u202E')
                || ('\u2066' <= c && c <= '\u2069'))
            {
                chars[i] = ' ';
            }
        }
        return new string(chars);
    }
}
