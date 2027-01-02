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
    public const string LinksHeading = "Links";
    const string ChangedPathEntryPrefix = "  - ";
    const string TruncatedEntryText = "... (truncated)";
    const string PathEntryPrefix = "\n" + ChangedPathEntryPrefix;
    const string TruncatedPathsLine = PathEntryPrefix + TruncatedEntryText;
    const string BranchLinePrefix = "- Branch:";
    const string CommitLinePrefix = "- Commit:";
    const string ChangedPathsLinePrefix = "- Changed paths:";

    static readonly string[] Required = ["Goal", "Done", "Decisions", "Open tasks", "Next steps"];
    const string RequiredList = "Goal, Done, Decisions, Open tasks, Next steps";

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[-*]?\s*(n/a|none)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex("^[A-Za-z0-9_.-]+$")]
    private static partial Regex GitHubSegmentPattern();

    [GeneratedRegex("^[1-9][0-9]*$")]
    private static partial Regex PositiveIntegerPattern();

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

        ValidateLinksSection(body, headings, errors);

        return errors;
    }

    static void ValidateLinksSection(string body, List<Heading> headings, List<ValidationError> errors)
    {
        var linkHeadings = headings.Where(h => h.Text.Equals(LinksHeading, StringComparison.OrdinalIgnoreCase)).ToList();
        if (linkHeadings.Count == 0)
        {
            return;
        }
        if (linkHeadings.Count > 1)
        {
            errors.Add(new("body", $"Heading \"## {LinksHeading}\" appears more than once."));
            return;
        }

        var sectionLines = SectionLines(body, LinksHeading)!;
        var trimmedSection = string.Join('\n', sectionLines).Trim();
        if (trimmedSection.Length == 0 || PlaceholderPattern().IsMatch(trimmedSection))
        {
            return;
        }

        foreach (var rawLine in sectionLines)
        {
            var entry = rawLine.Trim();
            if (entry.Length == 0)
            {
                continue;
            }
            if (entry.StartsWith("- ", StringComparison.Ordinal) || entry.StartsWith("* ", StringComparison.Ordinal))
            {
                entry = entry[2..].Trim();
            }
            if (!IsValidGitHubLink(entry))
            {
                errors.Add(new("body", $"Invalid link in \"## {LinksHeading}\" section: \"{entry}\". Use https://github.com/<owner>/<repo>/issues/<number> or https://github.com/<owner>/<repo>/pull/<number>."));
            }
        }
    }

    static bool IsValidGitHubLink(string candidate)
    {
        if (candidate.Contains('?') || candidate.Contains('#')
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return false;
        }
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0)
        {
            return false;
        }

        // Check against the raw path so dot segments like "/foo/../repo" are not silently normalized away.
        var pathStart = candidate.IndexOf('/', uri.Scheme.Length + 3);
        if (pathStart < 0)
        {
            return false;
        }
        var segments = candidate[(pathStart + 1)..].Split('/');
        return segments.Length == 4
            && GitHubSegmentPattern().IsMatch(segments[0])
            && GitHubSegmentPattern().IsMatch(segments[1])
            && segments[0] is not ("." or "..")
            && segments[1] is not ("." or "..")
            && segments[2] is "issues" or "pull"
            && PositiveIntegerPattern().IsMatch(segments[3]);
    }

    public static bool NextStepsHasContent(string body)
    {
        var sectionLines = SectionLines(body, "Next steps");
        if (sectionLines is null) return false;

        // The whole trimmed section is judged, not each line.
        var section = string.Join('\n', sectionLines).Trim();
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
        builder.Append("## ").Append(GitRevisionHeading).Append('\n').Append(CommitLinePrefix).Append(' ').Append(commit);
        if (branch is not null)
        {
            builder.Append('\n').Append(BranchLinePrefix).Append(' ').Append(branch);
        }

        if (changedPaths is null)
        {
            builder.Append('\n').Append(ChangedPathsLinePrefix).Append(" unknown");
            return builder.ToString();
        }

        if (changedPaths.Paths.Count == 0 && !changedPaths.Truncated)
        {
            builder.Append('\n').Append(ChangedPathsLinePrefix).Append(" none");
            return builder.ToString();
        }

        builder.Append('\n').Append(ChangedPathsLinePrefix);
        var limit = Math.Min(changedPaths.Paths.Count, MaxChangedPaths);
        var entries = new string[limit];
        var fullLength = builder.Length;
        for (var i = 0; i < limit; i++)
        {
            entries[i] = $"{PathEntryPrefix}{changedPaths.Paths[i]}";
            fullLength += entries[i].Length;
        }

        var truncated = changedPaths.Truncated
            || changedPaths.Paths.Count > MaxChangedPaths
            || (maxLength is not null && fullLength > maxLength.Value);

        for (var i = 0; i < limit; i++)
        {
            if (truncated && maxLength is not null && builder.Length + entries[i].Length + TruncatedPathsLine.Length > maxLength.Value)
            {
                break;
            }
            builder.Append(entries[i]);
        }

        if (truncated)
        {
            builder.Append(TruncatedPathsLine);
        }

        return builder.ToString();
    }

    /// <summary>Returns the branch recorded in the server-derived Git revision section, or null when there is none (legacy record, detached HEAD, or no such section).</summary>
    public static string? GitRevisionBranch(string body) => GitRevisionEntry(body, BranchLinePrefix);

    /// <summary>Returns the commit recorded in the server-derived Git revision section, or null when there is none (legacy record or no such section).</summary>
    public static string? GitRevisionCommit(string body) => GitRevisionEntry(body, CommitLinePrefix);

    /// <summary>Returns the changed paths recorded in the server-derived Git revision section, or null when missing or unknown (legacy record, no such section, or the unknown line).</summary>
    public static GitChangedPaths? GitChangedPaths(string body)
    {
        var sectionLines = SectionLines(body, GitRevisionHeading);
        if (sectionLines is null)
        {
            return null;
        }

        for (var i = 0; i < sectionLines.Length; i++)
        {
            var rawLine = sectionLines[i];
            // Column-zero guard mirrors GitRevisionEntry: an indented line must not impersonate metadata.
            if (!rawLine.StartsWith(ChangedPathsLinePrefix, StringComparison.Ordinal))
            {
                continue;
            }
            var value = rawLine[ChangedPathsLinePrefix.Length..].Trim();
            if (value.Equals("unknown", StringComparison.Ordinal))
            {
                return null;
            }
            if (value.Equals("none", StringComparison.Ordinal))
            {
                return new GitChangedPaths([]);
            }
            if (value.Length > 0)
            {
                return null;
            }
            List<string> paths = [];
            var truncated = false;
            for (var j = i + 1; j < sectionLines.Length; j++)
            {
                var entryLine = sectionLines[j];
                if (!entryLine.StartsWith(ChangedPathEntryPrefix, StringComparison.Ordinal))
                {
                    break;
                }
                var entry = entryLine[ChangedPathEntryPrefix.Length..];
                if (entry.Equals(TruncatedEntryText, StringComparison.Ordinal))
                {
                    truncated = true;
                    continue;
                }
                paths.Add(entry);
            }
            if (paths.Count == 0 && !truncated)
            {
                return null;
            }
            return new GitChangedPaths(paths, truncated);
        }
        return null;
    }

    static string? GitRevisionEntry(string body, string prefix)
    {
        var sectionLines = SectionLines(body, GitRevisionHeading);
        if (sectionLines is null)
        {
            return null;
        }

        foreach (var rawLine in sectionLines)
        {
            // Stored entry lines start at column zero. Matching the untrimmed line stops an indented changed-path entry such as "  - Branch: main" from impersonating branch metadata.
            if (!rawLine.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }
            var value = rawLine[prefix.Length..].Trim();
            return value.Length > 0 ? value : null;
        }
        return null;
    }

    /// <summary>Lines of the first level-two section with the given heading (outside code fences), up to the next level-two heading or the end of the body. Null when the heading is absent.</summary>
    static string[]? SectionLines(string body, string headingText)
    {
        var lines = SplitLines(body);
        var headings = ParseHeadings(body);
        var section = headings.FirstOrDefault(h => h.Text.Equals(headingText, StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            return null;
        }

        var end = headings.Where(h => h.Line > section.Line).Select(h => h.Line).DefaultIfEmpty(lines.Length).Min();
        return lines[(section.Line + 1)..end];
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
