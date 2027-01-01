using ContextGuru.Core.Projects;
using ContextGuru.Core.Template;

namespace ContextGuru.Tests;

public class HandoffTemplateTests
{
    const string Valid = "## Goal\nG\n## Done\nD\n## Decisions\nX\n## Open tasks\nO\n## Next steps\nN\n";

    static string[] Messages(string summary, string body) =>
        [.. HandoffTemplate.Validate(summary, body).Select(e => e.Message)];

    [Fact] public void Validate_ValidBody_ReturnsNoErrors() => Assert.Empty(HandoffTemplate.Validate("s", Valid));

    [Fact]
    public void GitRevisionBranch_WithBranchInGitSection_ReturnsIt() =>
        Assert.Equal("main", HandoffTemplate.GitRevisionBranch(Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main")));

    [Fact]
    public void GitRevisionBranch_WhenGitSectionHasNoBranch_ReturnsNullEvenIfLaterSectionHasBranchLine() =>
        Assert.Null(HandoffTemplate.GitRevisionBranch(Valid + "## Git revision (v1)\n- Commit: abc\n\n## Notes\n- Branch: main\n"));

    [Fact]
    public void GitRevisionBranch_LegacyBodyWithoutGitSection_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitRevisionBranch(Valid));

    [Fact]
    public void GitRevisionBranch_WhenChangedPathImpersonatesBranchLine_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitRevisionBranch(Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), null, new GitChangedPaths(["Branch: main"]))));

    [Fact]
    public void GitRevisionCommit_WithCommitInGitSection_ReturnsIt() =>
        Assert.Equal(new string('a', 40), HandoffTemplate.GitRevisionCommit(Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main")));

    [Fact]
    public void GitRevisionCommit_LegacyBodyWithoutGitSection_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitRevisionCommit(Valid));

    [Fact]
    public void GitRevisionCommit_WhenChangedPathImpersonatesCommitLine_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitRevisionCommit(Valid + "## Git revision (v1)\n- Changed paths:\n  - Commit: " + new string('f', 40) + "\n"));

    [Fact]
    public void GitChangedPaths_WithNoneLine_ReturnsEmptyKnown()
    {
        var body = Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main", new GitChangedPaths([]));
        var parsed = HandoffTemplate.GitChangedPaths(body);
        Assert.NotNull(parsed);
        Assert.Empty(parsed.Paths);
        Assert.False(parsed.Truncated);
    }

    [Fact]
    public void GitChangedPaths_WithUnknownLine_ReturnsNull()
    {
        var body = Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main", null);
        Assert.Null(HandoffTemplate.GitChangedPaths(body));
    }

    [Fact]
    public void GitChangedPaths_WithListedPaths_ReturnsPathsInOrder()
    {
        var body = Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main", new GitChangedPaths(["a.txt", "dir/file.txt"]));
        var parsed = HandoffTemplate.GitChangedPaths(body);
        Assert.NotNull(parsed);
        Assert.Equal(["a.txt", "dir/file.txt"], parsed.Paths);
        Assert.False(parsed.Truncated);
    }

    [Fact]
    public void GitChangedPaths_WithTruncatedMarker_SetsTruncated()
    {
        var body = Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main", new GitChangedPaths(["a.txt"], Truncated: true));
        var parsed = HandoffTemplate.GitChangedPaths(body);
        Assert.NotNull(parsed);
        Assert.Equal(["a.txt"], parsed.Paths);
        Assert.True(parsed.Truncated);
    }

    [Fact]
    public void GitChangedPaths_WithSpacesAndUnicode_RoundTrips()
    {
        var paths = new[] { "docs/caf\u00E9 notes \u65E5.txt", "file with spaces.txt" };
        var body = Valid + HandoffTemplate.FormatGitRevision(new string('a', 40), "main", new GitChangedPaths(paths));
        var parsed = HandoffTemplate.GitChangedPaths(body);
        Assert.NotNull(parsed);
        Assert.Equal(paths, parsed.Paths);
    }

    [Fact]
    public void GitChangedPaths_LegacyBodyWithoutGitSection_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitChangedPaths(Valid));

    [Fact]
    public void GitChangedPaths_WhenGitSectionHasNoChangedPathsLine_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitChangedPaths(Valid + "## Git revision (v1)\n- Commit: abc\n"));

    [Fact]
    public void GitChangedPaths_WhenChangedPathsLineIsIndented_ReturnsNull() =>
        Assert.Null(HandoffTemplate.GitChangedPaths(Valid + "## Git revision (v1)\n- Commit: abc\n  - Changed paths: none\n"));

    [Fact]
    public void Validate_MissingDecisions_NamesIt()
    {
        var e = Assert.Single(HandoffTemplate.Validate("s", Valid.Replace("## Decisions\nX\n", "")));
        Assert.Equal("Missing required heading: \"## Decisions\". Required headings, in order: Goal, Done, Decisions, Open tasks, Next steps.", e.Message);
    }

    [Fact]
    public void Validate_DuplicateGoal_Reports() =>
        Assert.Contains(HandoffTemplate.Validate("s", Valid + "## Goal\nagain\n"), e => e.Message == "Heading \"## Goal\" appears more than once.");

    // A repeated heading that comes after later sections breaks the order too, and the retry needs both facts.
    [Fact]
    public void Validate_DuplicateGoalAtEnd_ReportsDuplicateAndOrder() =>
        Assert.Equal(
            [
                "Heading \"## Goal\" appears more than once.",
                "Heading \"## Goal\" is out of order. Required order: Goal, Done, Decisions, Open tasks, Next steps.",
            ],
            Messages("s", Valid + "## Goal\nagain\n"));

    [Fact]
    public void Validate_DuplicateInPlace_ReportsOnlyDuplicate() =>
        Assert.Equal(["Heading \"## Goal\" appears more than once."], Messages("s", "## Goal\nG\n## Goal\nagain\n" + Valid.Replace("## Goal\nG\n", "")));

    [Fact]
    public void Validate_DoneBeforeGoal_IsOutOfOrder() =>
        Assert.Contains(HandoffTemplate.Validate("s", "## Done\nD\n## Goal\nG\n## Decisions\nX\n## Open tasks\nO\n## Next steps\nN\n"),
            e => e.Message == "Heading \"## Done\" is out of order. Required order: Goal, Done, Decisions, Open tasks, Next steps.");

    [Theory]
    [InlineData("```")]
    [InlineData("~~~")]
    public void Validate_HeadingInsideFence_IsIgnored(string fence) =>
        Assert.Contains(HandoffTemplate.Validate("s", Valid.Replace("## Done\nD\n", $"{fence}\n## Done\n{fence}\n")),
            e => e.Message.StartsWith("Missing required heading: \"## Done\"", StringComparison.Ordinal));

    [Fact]
    public void Validate_UnclosedFence_IgnoresRest() =>
        Assert.Contains(HandoffTemplate.Validate("s", "## Goal\nG\n```\n## Done\nD\n## Decisions\nX\n## Open tasks\nO\n## Next steps\nN\n"),
            e => e.Message.StartsWith("Missing required heading: \"## Done\"", StringComparison.Ordinal));

    [Fact]
    public void Validate_ExtraLevelTwoHeading_IsAllowed() =>
        Assert.Empty(HandoffTemplate.Validate("s", Valid + "## Notes\nextra\n"));

    [Fact]
    public void Validate_LevelThreeHeading_DoesNotCount() =>
        Assert.Contains(HandoffTemplate.Validate("s", Valid.Replace("## Done\n", "### Done\n")),
            e => e.Message.StartsWith("Missing required heading: \"## Done\"", StringComparison.Ordinal));

    [Fact]
    public void Validate_PaddedMixedCaseHeading_IsAccepted() =>
        Assert.Empty(HandoffTemplate.Validate("s", Valid.Replace("## Goal", "##  goal  ")));

    [Fact]
    public void Validate_CrLfBody_IsAccepted() =>
        Assert.Empty(HandoffTemplate.Validate("s", Valid.Replace("\n", "\r\n")));

    [Fact] public void Validate_EmptySummary_Reports() => Assert.Equal(["Summary is empty."], Messages("", Valid));

    [Fact] public void Validate_Summary200Chars_IsOk() => Assert.Empty(HandoffTemplate.Validate(new string('a', 200), Valid));

    [Fact]
    public void Validate_Summary201Chars_Reports() =>
        Assert.Equal(["Summary is 201 characters; the maximum is 200."], Messages(new string('a', 201), Valid));

    [Fact]
    public void Validate_SummaryWithNewline_Reports() =>
        Assert.Equal(["Summary must be one line."], Messages("a\nb", Valid));

    // The spec forbids CR and LF in the summary. Only the length is counted on trimmed text.
    [Theory]
    [InlineData("ready\r\n")]
    [InlineData("\nready")]
    public void Validate_SummaryWithEdgeNewline_Reports(string summary) =>
        Assert.Equal(["Summary must be one line."], Messages(summary, Valid));

    // A heading is a line that starts with "## ". Leading spaces are not trimmed away.
    [Fact]
    public void Validate_IndentedFirstHeading_IsNotAHeading() =>
        Assert.Contains(Messages("s", "  " + Valid), m => m.StartsWith("Missing required heading: \"## Goal\"", StringComparison.Ordinal));

    [Fact]
    public void Validate_MultiLineSummaryOver200_ReportsBothProblems() =>
        Assert.Equal(["Summary must be one line.", "Summary is 301 characters; the maximum is 200."], Messages(new string('a', 150) + "\n" + new string('b', 150), Valid));

    // The spec says Validate returns every problem, so an empty body also lacks all five headings.
    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public void Validate_EmptyBody_ReportsEmptyAndEveryMissingHeading(string body)
    {
        var messages = Messages("s", body);
        Assert.Equal("Body is empty.", messages[0]);
        Assert.Equal(["Goal", "Done", "Decisions", "Open tasks", "Next steps"],
            messages.Skip(1).Select(m => m.Split('"')[1][3..]));
    }

    [Fact]
    public void Validate_Body20000Chars_HasNoLengthError() =>
        Assert.DoesNotContain(Messages("s", Valid + new string('a', 20_000 - Valid.Length)), m => m.StartsWith("Body is", StringComparison.Ordinal));

    [Fact]
    public void Validate_Body20001Chars_Reports() =>
        Assert.Contains("Body is 20001 characters; the maximum is 20000.", Messages("s", Valid + new string('a', 20_001 - Valid.Length)));

    [Theory]
    [InlineData("none")]
    [InlineData("n/a")]
    [InlineData("- none")]
    [InlineData("* N/A.")]
    [InlineData("None.")]
    [InlineData("")]
    public void NextStepsHasContent_Placeholder_IsFalse(string next) =>
        Assert.False(HandoffTemplate.NextStepsHasContent(Valid.Replace("## Next steps\nN\n", $"## Next steps\n{next}\n")));

    // The spec treats the whole trimmed section as the placeholder, with at most one leading marker.
    [Theory]
    [InlineData("none\nn/a")]
    [InlineData("- none\n- n/a")]
    [InlineData("-- none")]
    [InlineData("none\n\nsoon")]
    public void NextStepsHasContent_NotASinglePlaceholder_IsTrue(string next) =>
        Assert.True(HandoffTemplate.NextStepsHasContent(Valid.Replace("## Next steps\nN\n", $"## Next steps\n{next}\n")));

    [Fact]
    public void NextStepsHasContent_PlaceholderBeforeAnotherHeading_IsFalse() =>
        Assert.False(HandoffTemplate.NextStepsHasContent(Valid.Replace("## Next steps\nN\n", "## Next steps\n- none\n## Notes\nextra\n")));

    [Fact]
    public void NextStepsHasContent_RealStep_IsTrue() =>
        Assert.True(HandoffTemplate.NextStepsHasContent(Valid.Replace("## Next steps\nN\n", "## Next steps\nRun the tests\n")));

    [Fact] public void NormalizeName_TrimsAndLowers() => Assert.Equal("auth-refactor", HandoffTemplate.NormalizeName("  Auth-Refactor "));

    [Theory]
    [InlineData("a", true)]
    [InlineData("0-x_y", true)]
    [InlineData("-x", false)]
    [InlineData("a b", false)]
    [InlineData("café", false)]
    [InlineData("", false)]
    public void IsValidName_Cases(string name, bool expected) => Assert.Equal(expected, HandoffTemplate.IsValidName(name));

    [Fact] public void IsValidName_64Chars_IsTrue() => Assert.True(HandoffTemplate.IsValidName(new string('a', 64)));

    [Fact] public void IsValidName_65Chars_IsFalse() => Assert.False(HandoffTemplate.IsValidName(new string('a', 65)));

    [Fact]
    public void BadNameMessage_MatchesSpec() =>
        Assert.Equal("Name \"A b\" is not valid. Use lower-case letters, digits, \"-\" and \"_\", starting with a letter or digit, up to 64 characters.",
            HandoffTemplate.BadNameMessage("A b"));

    [Theory]
    [InlineData("## Git revision (v1)\n- Commit: abc\n")]
    [InlineData("##  git revision (v1)  \n- Commit: abc\n")]
    [InlineData("## Git revision (v1) ##\n- Commit: abc\n")]
    [InlineData(" ## Git revision (v1)\n- Commit: abc\n")]
    [InlineData("##\tGit revision (v1)\n- Commit: abc\n")]
    [InlineData("\r## Git revision (v1)\r- Commit: abc\r")]
    public void Validate_ReservedGitRevisionHeading_ReportsError(string section) =>
        Assert.Contains(
            Messages("s", Valid + section),
            m => m == "Heading \"## Git revision (v1)\" is reserved for server-derived metadata.");

    [Fact]
    public void OpenFence_DetectsUnclosedAndClosedFences()
    {
        Assert.Null(HandoffTemplate.OpenFence(Valid));
        Assert.Null(HandoffTemplate.OpenFence(Valid + "```\ncode\n```\n"));
        Assert.Equal("```", HandoffTemplate.OpenFence(Valid + "```\ncode\n"));
        Assert.Equal("~~~", HandoffTemplate.OpenFence(Valid + "~~~\ncode\n"));
    }

    [Fact]
    public void Validate_ReservedGitRevisionHeadingInsideFence_IsAllowed() =>
        Assert.Empty(HandoffTemplate.Validate("s", Valid + "```\n## Git revision (v1)\n- Commit: abc\n```\n"));

    [Fact]
    public void FormatGitRevision_WithBranch_IncludesCommitAndBranchAndUnknownPaths()
    {
        var commit = new string('a', 40);
        var formatted = HandoffTemplate.FormatGitRevision(commit, "main");
        Assert.Equal($"## Git revision (v1)\n- Commit: {commit}\n- Branch: main\n- Changed paths: unknown", formatted);
    }

    [Fact]
    public void FormatGitRevision_DetachedHead_IncludesOnlyCommitAndUnknownPaths()
    {
        var commit = new string('b', 40);
        var formatted = HandoffTemplate.FormatGitRevision(commit, null);
        Assert.Equal($"## Git revision (v1)\n- Commit: {commit}\n- Changed paths: unknown", formatted);
    }

    [Fact]
    public void FormatGitRevision_WithEmptyChangedPaths_ReportsNone()
    {
        var commit = new string('c', 40);
        var formatted = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths([]));
        Assert.Equal($"## Git revision (v1)\n- Commit: {commit}\n- Branch: main\n- Changed paths: none", formatted);
    }

    [Fact]
    public void FormatGitRevision_WithChangedPaths_ListsPaths()
    {
        var commit = new string('d', 40);
        var formatted = HandoffTemplate.FormatGitRevision(
            commit,
            "main",
            new GitChangedPaths(["a.txt", "dir/file with spaces.txt"]));
        Assert.Equal(
            $"## Git revision (v1)\n- Commit: {commit}\n- Branch: main\n- Changed paths:\n  - a.txt\n  - dir/file with spaces.txt",
            formatted);
    }

    [Fact]
    public void FormatGitRevision_WithMoreThanMaxChangedPaths_MarksTruncation()
    {
        var commit = new string('e', 40);
        var paths = Enumerable.Range(0, HandoffTemplate.MaxChangedPaths + 5).Select(i => $"file-{i:D3}.txt").ToList();
        var formatted = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths(paths));
        Assert.Contains($"  - file-{HandoffTemplate.MaxChangedPaths - 1:D3}.txt", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain($"  - file-{HandoffTemplate.MaxChangedPaths:D3}.txt", formatted, StringComparison.Ordinal);
        Assert.EndsWith("\n  - ... (truncated)", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatGitRevision_WithTruncatedFlagAndNoPaths_MarksTruncation()
    {
        var commit = new string('f', 40);
        var formatted = HandoffTemplate.FormatGitRevision(
            commit,
            "main",
            new GitChangedPaths([], Truncated: true));
        Assert.Equal(
            $"## Git revision (v1)\n- Commit: {commit}\n- Branch: main\n- Changed paths:\n  - ... (truncated)",
            formatted);
    }

    [Fact]
    public void FormatGitRevision_WithMaxLength_TruncatesPathsToFitBudget()
    {
        var commit = new string('1', 40);
        var paths = new[] { "alpha.txt", "beta.txt", "gamma.txt", "delta.txt" };
        var full = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths(paths));
        var budget = full.Length - 10;

        var truncated = HandoffTemplate.FormatGitRevision(
            commit,
            "main",
            new GitChangedPaths(paths),
            maxLength: budget);

        Assert.True(truncated.Length <= budget, $"Expected <= {budget}, got {truncated.Length}");
        Assert.Contains("  - alpha.txt", truncated, StringComparison.Ordinal);
        Assert.EndsWith("\n  - ... (truncated)", truncated, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatGitRevision_WithExactMaxLength_IncludesAllPathsWithoutTruncation()
    {
        var commit = new string('2', 40);
        var paths = new[] { "alpha.txt", "beta.txt" };
        var full = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths(paths));

        var formatted = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths(paths), maxLength: full.Length);

        Assert.Equal(full, formatted);
        Assert.DoesNotContain("... (truncated)", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatGitRevision_WithExactlyMaxChangedPaths_IncludesAllWithoutTruncation()
    {
        var commit = new string('3', 40);
        var paths = Enumerable.Range(0, HandoffTemplate.MaxChangedPaths).Select(i => $"file-{i:D3}.txt").ToList();

        var formatted = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths(paths));

        Assert.Contains($"  - file-{HandoffTemplate.MaxChangedPaths - 1:D3}.txt", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain("... (truncated)", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatGitRevision_WithExactTruncatedBudget_KeepsFittingFirstPath()
    {
        var commit = new string('4', 40);
        var paths = new[] { "alpha.txt", "beta-very-long-filename-that-forces-truncation.txt" };
        var exactOnePlusMarker = HandoffTemplate.FormatGitRevision(
            commit,
            "main",
            new GitChangedPaths(["alpha.txt"], Truncated: true));

        var formatted = HandoffTemplate.FormatGitRevision(
            commit,
            "main",
            new GitChangedPaths(paths),
            maxLength: exactOnePlusMarker.Length);

        Assert.Equal(exactOnePlusMarker, formatted);
        Assert.Contains("  - alpha.txt", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain("beta-very-long-filename-that-forces-truncation.txt", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_FormattedGitRevisionAppendedToValidBody_IsRejectedAsReserved() =>
        Assert.Contains(
            Messages("s", Valid + "\n" + HandoffTemplate.FormatGitRevision(new string('a', 40), "main")),
            m => m == "Heading \"## Git revision (v1)\" is reserved for server-derived metadata.");

    [Fact]
    public void Validate_WithValidIssueAndPullRequestLinks_ReturnsNoErrors()
    {
        var body = Valid + "\n## Links\n- https://github.com/rnair86/ContextGuru/issues/72\n- https://github.com/rnair86/ContextGuru/pull/100\n";
        Assert.Empty(HandoffTemplate.Validate("s", body));
    }

    [Fact]
    public void Validate_WithBareLinksOrPlaceholders_ReturnsNoErrors()
    {
        Assert.Empty(HandoffTemplate.Validate("s", Valid + "\n## Links\nhttps://github.com/owner/repo/issues/1\n* https://github.com/owner/repo/pull/2\n"));
        Assert.Empty(HandoffTemplate.Validate("s", Valid + "\n## Links\nnone\n"));
        Assert.Empty(HandoffTemplate.Validate("s", Valid + "\n## Links\n- N/A\n"));
        Assert.Empty(HandoffTemplate.Validate("s", Valid + "\n## Links\n\n"));
    }

    [Theory]
    [InlineData("http://github.com/owner/repo/issues/1")]
    [InlineData("https://gitlab.com/owner/repo/issues/1")]
    [InlineData("https://github.com:8443/owner/repo/issues/1")]
    [InlineData("https://user:pass@github.com/owner/repo/issues/1")]
    [InlineData("https://github.com/owner/repo/issues/1?foo=bar")]
    [InlineData("https://github.com/owner/repo/issues/1?")]
    [InlineData("https://github.com/owner/repo/issues/1#issuecomment-1")]
    [InlineData("https://github.com/owner/repo/issues/1#")]
    [InlineData("https://github.com/owner/foo/../repo/issues/1")]
    [InlineData("https://github.com/./repo/issues/1")]
    [InlineData("https://github.com/owner/repo/issues/0")]
    [InlineData("https://github.com/owner/repo/issues/abc")]
    [InlineData("https://github.com/owner/repo/commit/abc123")]
    [InlineData("https://github.com/owner/repo/pulls/1")]
    [InlineData("https://github.com/owner/repo/issues/1/extra")]
    [InlineData("https://github.com/owner/issues/1")]
    [InlineData("not a url")]
    public void Validate_WithMalformedLink_ReturnsError(string badLink)
    {
        var messages = Messages("s", Valid + $"\n## Links\n- {badLink}\n");
        Assert.Contains(messages, m => m.Contains("Invalid link in \"## Links\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_WithDuplicateLinksHeading_ReturnsError()
    {
        var body = Valid + "\n## Links\n- https://github.com/owner/repo/issues/1\n\n## Links\n- https://github.com/owner/repo/pull/2\n";
        Assert.Contains(Messages("s", body), m => m == "Heading \"## Links\" appears more than once.");
    }

    [Fact]
    public void NextStepsHasContent_EmptyNextStepsFollowedByLinks_IsFalse()
    {
        var body = "## Goal\ng\n\n## Done\nd\n\n## Decisions\nx\n\n## Open tasks\no\n\n## Next steps\n\n## Links\n- https://github.com/owner/repo/issues/72\n";
        Assert.False(HandoffTemplate.NextStepsHasContent(body));
    }
}
