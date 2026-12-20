using System.Diagnostics;
using ContextGuru.Core.Install;
using ContextGuru.Infrastructure.Install;

namespace ContextGuru.Tests;

public class AgentCliTests
{
    static readonly AgentCliSpec Spec = new("testcli", "Test CLI", ["testcli.cmd"], "TEST_HOME");

    static string WriteScript(TempDir dir, params string[] lines)
    {
        var path = Path.Combine(dir.Path, "testcli.cmd");
        File.WriteAllLines(path, ["@echo off", .. lines]);
        return path;
    }

    [Fact]
    public void RunCore_TimesOut_WhenChildExitsButDescendantKeepsStreamOpen()
    {
        using var dir = new TempDir();
        // Start a child process that inherits stdout and sleeps longer than the timeout while the parent exits immediately.
        var script = WriteScript(dir,
            "start /b cmd /c \"ping -n 6 127.0.0.1 >nul\"",
            "exit /b 0");

        var sw = Stopwatch.StartNew();
        var ex = Assert.Throws<InstallerException>(() =>
            AgentCli.RunCore(Spec, script, dir.Path, dir.Path, TimeSpan.FromMilliseconds(400), 1024, []));
        sw.Stop();

        Assert.Equal("Timed out waiting for testcli.", ex.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected fast timeout, took {sw.Elapsed}.");
    }

    [Fact]
    public void RunCore_Throws_WhenStdoutExceedsCap_WithoutWaitingForTimeout()
    {
        using var dir = new TempDir();
        var script = WriteScript(dir,
            "echo 12345678901234567890",
            "ping -n 6 127.0.0.1 >nul");

        var sw = Stopwatch.StartNew();
        var ex = Assert.Throws<InstallerException>(() =>
            AgentCli.RunCore(Spec, script, dir.Path, dir.Path, TimeSpan.FromSeconds(10), 16, []));
        sw.Stop();

        Assert.Equal("testcli produced more than 16 characters of output.", ex.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"Expected immediate fail on overflow, took {sw.Elapsed}.");
    }

    [Fact]
    public void RunCore_Throws_WhenStderrExceedsCap()
    {
        using var dir = new TempDir();
        var script = WriteScript(dir, "echo 12345678901234567890 1>&2");

        var ex = Assert.Throws<InstallerException>(() =>
            AgentCli.RunCore(Spec, script, dir.Path, dir.Path, TimeSpan.FromSeconds(10), 16, []));

        Assert.Equal("testcli produced more than 16 characters of output.", ex.Message);
    }
}
