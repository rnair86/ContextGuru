using System.Text;
using System.Text.RegularExpressions;
using ContextGuru.Core.Models;
using ContextGuru.Core.Projects;

namespace ContextGuru.Core.Template;

/// <summary>Checks the handoff summary, body and name against the template rules.</summary>
public static partial class HandoffTemplate
{
    public const int MaxSummaryLength = 200;
    public const int MaxBodyLength = 20_000;
    public const int MaxChangedPaths = 50;
    public const string GitRevisionHeading = "Git revision (v1)";
    const string TruncatedPathsLine = "\n  - ... (truncated)";

    static readonly string[] Required = ["Goal", "Done", "Decisions", "Open tasks", "Next steps"];
    const string RequiredList = "Goal, Done, Decisions, Open tasks, Next steps";

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[-*]?\s*(n/a|none)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceholderPattern();

    public static IReadOnlyList<ValidationError> Validate(string summary, string body)
    {
        List<ValidationError> errors = [];

        var s = summary.Trim();
        if (s.Length == 0) errors.Add(new("summary", "Summary is empty."));
        else
        {
            // Report both problems so the agent's single retry can fix them together.
            // The line check runs on the raw text so an edge newline is not trimmed away. Only the length uses trimmed text.
            if (summary.Contains('\n') || summary.Contains('\r')) errors.Add(new("summary", "Summary must be one line."));
            if (s.Length > MaxSummaryLength) errors.Add(new("summary", $"Summary is {s.Length} characters; the maximum is {MaxSummaryLength}."));
        }

        var b = body.Trim();
        if (b.Length == 0) errors.Add(new("body", "Body is empty."));
        else if (b.Length > MaxBodyLength) errors.Add(new("body", $"Body is {b.Length} characters; the maximum is {MaxBodyLength}."));

        var headings = ParseHeadings(body);
        if (ContainsReservedHeading(body))
        {
            errors.Add(new("body", $"Heading \"## {GitRevisionHeading}\" is reserved for server-derived metadata."));
        }

        var found = headings.Select(h => Array.FindIndex(Required, r => r.Equals(h.Text, StringComparison.OrdinalIgnoreCase)))
            .Where(i => i >= 0).ToList();

        foreach (var (name, i) in Required.Select((n, i) => (n, i)))
        {
            var count = found.Count(f => f == i);
            if (count == 0)
                errors.Add(new("body", $"Missing required heading: \"## {name}\". Required headings, in order: {RequiredList}."));
            else if (count > 1)
                errors.Add(new("body", $"Heading \"## {name}\" appears more than once."));
        }

        // A heading is out of order when it comes before a heading that should precede it, judged on first occurrences.
        // A repeated heading is also out of order when it comes back after a heading that should follow it.
        var firsts = found.Distinct().ToList();
        List<int> outOfOrder = [.. firsts.Where((f, i) => firsts.Skip(i + 1).Any(later => later < f))];
        HashSet<int> seen = [];
        var highest = -1;
        foreach (var f in found)
        {
            if (!seen.Add(f) && f < highest && !outOfOrder.Contains(f)) outOfOrder.Add(f);
            highest = Math.Max(highest, f);
        }
        foreach (var f in outOfOrder)
            errors.Add(new("body", $"Heading \"## {Required[f]}\" is out of order. Required order: {RequiredList}."));

        return errors;
    }

    public static bool NextStepsHasContent(string body)
    {
        var lines = SplitLines(body);
        var headings = ParseHeadings(body);
        var next = headings.FirstOrDefault(h => h.Text.Equals("Next steps", StringComparison.OrdinalIgnoreCase));
        if (next is null) return false;

        // The section runs to the next level-two heading, or the end of the body.
        var end = headings.Where(h => h.Line > next.Line).Select(h => h.Line).DefaultIfEmpty(lines.Length).Min();
        // The whole trimmed section is judged, not each line.
        var section = string.Join('\n', lines[(next.Line + 1)..end]).Trim();
        return section.Length > 0 && !PlaceholderPattern().IsMatch(section);
    }

    public static string NormalizeName(string name) => name.Trim().ToLowerInvariant();

    public static bool IsValidName(string name) => NamePattern().IsMatch(name);

    public static string BadNameMessage(string name) =>
        $"Name \"{name}\" is not valid. Use lower-case letters, digits, \"-\" and \"_\", starting with a letter or digit, up to 64 characters.";

    /// <summary>Formats the server-derived Git revision section. When <paramref name="maxLength"/> is set, it bounds the returned section length alone, excluding any surrounding separator newlines.</summary>
    public static string FormatGitRevision(string commit, string? branch, GitChangedPaths? changedPaths = null, int? maxLength = null)
    {
        var builder = new StringBuilder();
        builder.Append("## ").Append(GitRevisionHeading).Append("\n- Commit: ").Append(commit);
        if (branch is not null)
        {
            builder.Append("\n- Branch: ").Append(branch);
        }

        if (changedPaths is null)
        {
            builder.Append("\n- Changed paths: unknown");
            return builder.ToString();
        }

        if (changedPaths.Paths.Count == 0 && !changedPaths.Truncated)
        {
            builder.Append("\n- Changed paths: none");
            return builder.ToString();
        }

        builder.Append("\n- Changed paths:");
        var limit = Math.Min(changedPaths.Paths.Count, MaxChangedPaths);
        var truncated = changedPaths.Truncated || changedPaths.Paths.Count > MaxChangedPaths;
        if (!truncated && maxLength is not null)
        {
            var fullLength = builder.Length;
            for (var i = 0; i < limit; i++)
            {
                fullLength += 5 + changedPaths.Paths[i].Length; // "\n  - " + path
            }
            if (fullLength > maxLength.Value)
            {
                truncated = true;
            }
        }

        for (var i = 0; i < limit; i++)
        {
            var entry = $"\n  - {changedPaths.Paths[i]}";
            if (truncated && maxLength is not null && builder.Length + entry.Length + TruncatedPathsLine.Length > maxLength.Value)
            {
                break;
            }
            builder.Append(entry);
        }

        if (truncated)
        {
            builder.Append(TruncatedPathsLine);
        }

        return builder.ToString();
    }

    static string[] SplitLines(string text) => text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

    /// <summary>Returns the opening fence marker when the body ends inside an unclosed code fence, or null otherwise.</summary>
    public static string? OpenFence(string body)
    {
        string? fence = null;
        foreach (var line in SplitLines(body))
        {
            var marker = FenceMarker(line);
            if (fence is null)
            {
                if (marker is not null) fence = marker;
            }
            else if (marker == fence) fence = null;
        }
        return fence;
    }

    static string? FenceMarker(string line) =>
        line.StartsWith("```", StringComparison.Ordinal) ? "```" : line.StartsWith("~~~", StringComparison.Ordinal) ? "~~~" : null;

    static bool ContainsReservedHeading(string body)
    {
        string? fence = null;
        foreach (var line in SplitLines(body))
        {
            var marker = FenceMarker(line);
            if (fence is null)
            {
                if (marker is not null) fence = marker;
                else if (IsReservedHeadingLine(line)) return true;
            }
            else if (marker == fence) fence = null;
        }
        return false;
    }

    static bool IsReservedHeadingLine(string line)
    {
        var leadingSpaces = 0;
        while (leadingSpaces < line.Length && leadingSpaces < 3 && line[leadingSpaces] == ' ')
        {
            leadingSpaces++;
        }
        var trimmedStart = line[leadingSpaces..];
        if (!trimmedStart.StartsWith("##", StringComparison.Ordinal) || trimmedStart.Length <= 2 || trimmedStart[2] is not (' ' or '\t'))
        {
            return false;
        }
        var text = trimmedStart[3..].Trim(' ', '\t');
        // Strip optional CommonMark ATX closing hash sequence (one or more '#' preceded by space/tab).
        var closingStart = text.Length;
        while (closingStart > 0 && text[closingStart - 1] == '#')
        {
            closingStart--;
        }
        if (closingStart < text.Length && closingStart > 0 && text[closingStart - 1] is ' ' or '\t')
        {
            text = text[..closingStart].TrimEnd(' ', '\t');
        }
        return text.Equals(GitRevisionHeading, StringComparison.OrdinalIgnoreCase);
    }

    sealed record Heading(string Text, int Line);

    // Level-two headings outside code fences. An unclosed fence hides the rest of the body.
    static List<Heading> ParseHeadings(string body)
    {
        List<Heading> headings = [];
        string? fence = null;
        var lines = SplitLines(body);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var marker = FenceMarker(line);
            if (fence is null)
            {
                if (marker is not null) fence = marker;
                else if (line.StartsWith("## ", StringComparison.Ordinal)) headings.Add(new(line[3..].Trim(), i));
            }
            else if (marker == fence) fence = null;
        }
        return headings;
    }
}
