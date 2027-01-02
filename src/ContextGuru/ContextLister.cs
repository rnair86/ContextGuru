using System.Globalization;
using System.Text;
using ContextGuru.Core.Operations;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;

namespace ContextGuru;

/// <summary>Lists the current project's handoff metadata in the terminal, without bodies.</summary>
public static class ContextLister
{
    public static Task<int> RunAsync(TextWriter output, TextWriter error) =>
        RunListLikeAsync(output, error, operations => operations.ListAsync());

    internal static async Task<int> RunListLikeAsync(
        TextWriter output,
        TextWriter error,
        Func<ContextOperations, Task<OperationOutcome<ListContextsOutput>>> queryAsync)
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
            var outcome = await queryAsync(operations);
            if (!outcome.TryGetValue(out var result, out var errorMessage))
            {
                error.WriteLine(PrintableMultiline(errorMessage));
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
            error.WriteLine(PrintableMultiline(e.Message));
            return 1;
        }
    }

    /// <summary>Replaces terminal control, separator, and format characters in stored text with spaces, so a printed line cannot spoof terminal output. Invalid runes become replacements; ZWNJ and ZWJ are kept because scripts and emoji use them legitimately.</summary>
    internal static string Printable(string value) => Sanitize(value, multiline: false);

    /// <summary>Like <see cref="Printable"/>, but newline and tab are kept so a wrapped body keeps its line breaks.</summary>
    internal static string PrintableMultiline(string value) => Sanitize(value, multiline: true);

    static string Sanitize(string value, bool multiline)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (multiline && rune.Value is 0x0A or 0x09)
            {
                builder.Append(rune.ToString());
                continue;
            }

            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || (category == UnicodeCategory.Format && rune.Value is not (0x200C or 0x200D)))
            {
                builder.Append(' ');
            }
            else
            {
                builder.Append(rune.ToString());
            }
        }
        return builder.ToString();
    }
}
