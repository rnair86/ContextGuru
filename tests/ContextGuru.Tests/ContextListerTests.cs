using ContextGuru.Core.Operations;

namespace ContextGuru.Tests;

public sealed class ContextListerTests
{
    [Fact]
    public async Task RunListLikeAsync_OutcomeError_SanitizesStderr()
    {
        var exit = await RunWithTempDatabase(async (output, error) =>
            await ContextLister.RunListLikeAsync(output, error,
                _ => Task.FromResult(OperationOutcome<ListContextsOutput>.Error("bad\u001b[31mRED\u0007 message"))));

        Assert.Equal(1, exit.Code);
        Assert.Equal("", exit.Stdout);
        Assert.DoesNotContain("\u001b", exit.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("\u0007", exit.Stderr, StringComparison.Ordinal);
        Assert.Contains("RED", exit.Stderr);
    }

    [Fact]
    public async Task RunListLikeAsync_ThrowingQuery_SanitizesStderr()
    {
        var exit = await RunWithTempDatabase(async (output, error) =>
            await ContextLister.RunListLikeAsync(output, error,
                _ => throw new InvalidOperationException("boom\u001bFAKE\u0007 message")));

        Assert.Equal(1, exit.Code);
        Assert.Equal("", exit.Stdout);
        Assert.DoesNotContain("\u001b", exit.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("\u0007", exit.Stderr, StringComparison.Ordinal);
        Assert.Contains("FAKE", exit.Stderr);
    }

    static async Task<(int Code, string Stdout, string Stderr)> RunWithTempDatabase(
        Func<TextWriter, TextWriter, Task<int>> run)
    {
        using var dir = new TempDir();
        var previous = Environment.GetEnvironmentVariable("CONTEXTGURU_DB");
        Environment.SetEnvironmentVariable("CONTEXTGURU_DB", Path.Combine(dir.Path, "c.db"));
        try
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var code = await run(output, error);
            return (code, output.ToString(), error.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONTEXTGURU_DB", previous);
        }
    }
}
