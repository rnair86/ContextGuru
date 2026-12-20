using ContextGuru.Core.Install;
using ContextGuru.Infrastructure.Install;
using ContextGuru.Install;

namespace ContextGuru.Tests;

// Every Grok install and uninstall test uses a TempDir as the base folder, so no real agent configuration is touched.
public class GrokInstallerTests
{
    static readonly DateTime Old = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    static AgentTarget Target(TempDir dir) => AgentTargets.For("grok", dir.Path);

    static AgentInstaller NewGrokInstaller(string baseFolder, string grokSearchPath) =>
        new(baseFolder, [new JsonAgentConfigRegistrar(), new CodexCliConfigRegistrar(), new OpenCodeConfigRegistrar(), new GrokCliConfigRegistrar { GrokSearchPath = grokSearchPath }]);

    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    static string[] Files(TempDir dir) => Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories);

    static string[] Backups(TempDir dir) => Files(dir).Where(f => f.Contains(".bak")).Order().ToArray();

    static void AgeFiles(TempDir dir)
    {
        foreach (var f in Files(dir))
        {
            File.SetLastWriteTimeUtc(f, Old);
        }
    }

    static (int Code, string Output, string Error) RunInstaller(TempDir dir, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Installer.Run(args, dir.Path, output, error);
        return (code, output.ToString(), error.ToString());
    }

    // Stub grok for tests that must not reach a real one. Each call appends GROK_HOME and the arguments to calls.txt.
    static string StubGrok(TempDir stubDir, int exitCode = 0, string stderr = "boom", bool writeConfig = true,
        string configToml = "[mcp_servers.contextguru]")
    {
        string[] lines =
        [
            "@echo off",
            """>>"%~dp0calls.txt" echo %GROK_HOME%""",
            """>>"%~dp0calls.txt" echo %*""",
            "echo NOISE-OUT",
            .. stderr == "" ? (string[])[] : [$"echo {stderr} 1>&2"],
            .. writeConfig && exitCode == 0
                ? new[] { """if not exist "%GROK_HOME%" mkdir "%GROK_HOME%" """, $""">"%GROK_HOME%\config.toml" echo {configToml}""" }
                : Array.Empty<string>(),
            $"exit /b {exitCode}",
        ];
        File.WriteAllLines(Path.Combine(stubDir.Path, "grok.cmd"), lines);
        return stubDir.Path;
    }

    static string[] StubCalls(TempDir stubDir) => File.ReadAllLines(Path.Combine(stubDir.Path, "calls.txt"));

    static string RealGrokDir()
    {
        var binDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".grok", "bin");
        Assert.True(File.Exists(Path.Combine(binDir, "grok.exe")), $"Expected grok.exe in {binDir}.");
        return binDir;
    }

    [Fact]
    public void Grok_Install_RunsCliWithExactArgs_AndWritesMarkedSkills()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);

        NewGrokInstaller(dir.Path, StubGrok(stub)).Install("grok");

        var calls = StubCalls(stub);
        Assert.Equal([Path.GetDirectoryName(target.ConfigPath)!, "mcp add contextguru -- contextguru"], calls);
        Assert.True(File.Exists(target.ConfigPath));
        foreach (var name in AgentTargets.CommandNames)
        {
            var path = target.GetCommandPath(name);
            Assert.True(File.Exists(path), $"Missing {path}");
            Assert.True(target.IsManagedCommand(File.ReadAllText(path)));
        }
    }

    [Fact]
    public void Grok_Install_MissingCli_ThrowsWithBinHint_AndWritesNothing()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();

        var ex = Assert.Throws<InstallerException>(() => NewGrokInstaller(dir.Path, empty.Path).Install("grok"));

        Assert.Equal("Could not find grok on the PATH. Install the Grok Build CLI and add its bin folder to the PATH.", ex.Message);
        Assert.Empty(Files(dir));
        Assert.False(Directory.Exists(Path.GetDirectoryName(Target(dir).ConfigPath)));
    }

    [Fact]
    public void Grok_Install_CliFailure_SurfacesStderr_AndLeavesSkillsUnwritten()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();

        var ex = Assert.Throws<InstallerException>(() => NewGrokInstaller(dir.Path, StubGrok(stub, exitCode: 3, stderr: "bad config")).Install("grok"));

        Assert.Equal("bad config", ex.Message);
        foreach (var name in AgentTargets.CommandNames)
        {
            Assert.False(File.Exists(Target(dir).GetCommandPath(name)));
        }
    }

    [Fact]
    public void Grok_Install_CliFailureWithoutStderr_ReportsCallAndExitCode()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();

        var ex = Assert.Throws<InstallerException>(() => NewGrokInstaller(dir.Path, StubGrok(stub, exitCode: 5, stderr: "")).Install("grok"));

        Assert.Equal("grok mcp add failed with exit code 5.", ex.Message);
    }

    [Fact]
    public void Grok_Install_UnchangedConfig_DropsBackup()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "[mcp_servers.contextguru]\r\n");

        NewGrokInstaller(dir.Path, StubGrok(stub, configToml: "[mcp_servers.contextguru]")).Install("grok");

        Assert.Empty(Backups(dir));
    }

    [Fact]
    public void Grok_Uninstall_WithoutConfig_SucceedsWithoutCli_AndRemovesOnlyMarkedSkills()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();
        var target = Target(dir);
        var managed = target.GetCommandPath("save-context");
        var custom = target.GetCommandPath("get-context");
        Write(managed, TemplateRenderer.Render("save-context", target));
        Write(custom, "custom user skill\n");

        NewGrokInstaller(dir.Path, empty.Path).Uninstall("grok");

        Assert.False(File.Exists(managed));
        Assert.Equal("custom user skill\n", File.ReadAllText(custom));
    }

    [Fact]
    public void Grok_Uninstall_CallsCliRemove_AndRemovesMarkedSkills()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "[mcp_servers.other]\ncommand = \"other\"\n");
        var managed = target.GetCommandPath("list-contexts");
        Write(managed, TemplateRenderer.Render("list-contexts", target));

        NewGrokInstaller(dir.Path, StubGrok(stub, writeConfig: false)).Uninstall("grok");

        Assert.Equal([Path.GetDirectoryName(target.ConfigPath)!, "mcp remove contextguru"], StubCalls(stub));
        Assert.False(File.Exists(managed));
    }

    [Fact]
    public void Grok_Uninstall_MissingServerMessage_IsTreatedAsAlreadyRemoved()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "[mcp_servers.other]\ncommand = \"other\"\n");
        var managed = target.GetCommandPath("remove-context");
        Write(managed, TemplateRenderer.Render("remove-context", target));

        NewGrokInstaller(dir.Path, StubGrok(stub, exitCode: 1, stderr: "No MCP server named 'contextguru' in user or project config", writeConfig: false)).Uninstall("grok");

        Assert.False(File.Exists(managed));
    }

    [Theory]
    [InlineData(1, "permission denied")]
    [InlineData(2, "No MCP server named 'contextguru' in user or project config")]
    public void Grok_Uninstall_OtherFailure_ThrowsAndLeavesSkills(int exitCode, string stderr)
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "[mcp_servers.contextguru]\n");
        var managed = target.GetCommandPath("save-context");
        Write(managed, TemplateRenderer.Render("save-context", target));

        var ex = Assert.Throws<InstallerException>(() =>
            NewGrokInstaller(dir.Path, StubGrok(stub, exitCode: exitCode, stderr: stderr, writeConfig: false)).Uninstall("grok"));

        Assert.Equal(stderr, ex.Message);
        Assert.True(File.Exists(managed));
    }

    [Fact]
    public void Grok_Uninstall_CliFailureWithoutStderr_ReportsCallAndExitCode()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "[mcp_servers.contextguru]\n");

        var ex = Assert.Throws<InstallerException>(() =>
            NewGrokInstaller(dir.Path, StubGrok(stub, exitCode: 4, stderr: "", writeConfig: false)).Uninstall("grok"));

        Assert.Equal("grok mcp remove failed with exit code 4.", ex.Message);
    }

    [Fact]
    public void Grok_CliRunner_UninstallWithoutConfig_ExitsZero()
    {
        using var dir = new TempDir();

        var (code, output, error) = RunInstaller(dir, "uninstall", "--agent", "grok");

        Assert.Equal(0, code);
        Assert.Empty(error);
        Assert.Equal("Uninstalled ContextGuru for grok.", output.Trim());
    }

    [Fact]
    [Trait("Category", "GrokCli")]
    public void GrokCli_Install_RegistersServer_IsIdempotent_AndDropsBackup()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var installer = NewGrokInstaller(dir.Path, RealGrokDir());

        installer.Install("grok");

        Assert.True(File.Exists(target.ConfigPath));
        var firstBytes = File.ReadAllBytes(target.ConfigPath);
        var text = File.ReadAllText(target.ConfigPath);
        Assert.Contains("[mcp_servers.contextguru]", text);
        Assert.Contains("command = \"contextguru\"", text);
        Assert.Empty(Backups(dir));

        AgeFiles(dir);
        installer.Install("grok");

        Assert.Equal(firstBytes, File.ReadAllBytes(target.ConfigPath));
        Assert.Empty(Backups(dir));
        foreach (var name in AgentTargets.CommandNames)
        {
            Assert.True(target.IsManagedCommand(File.ReadAllText(target.GetCommandPath(name))));
        }
    }

    [Fact]
    [Trait("Category", "GrokCli")]
    public void GrokCli_InstallThenUninstall_PreservesOtherServers_AndHandlesMissingServer()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "[mcp_servers.other]\ncommand = \"other\"\nargs = []\n");
        var installer = NewGrokInstaller(dir.Path, RealGrokDir());

        installer.Install("grok");
        Assert.Contains("[mcp_servers.other]", File.ReadAllText(target.ConfigPath));
        Assert.Contains("[mcp_servers.contextguru]", File.ReadAllText(target.ConfigPath));

        installer.Uninstall("grok");
        var afterRemove = File.ReadAllText(target.ConfigPath);
        Assert.Contains("[mcp_servers.other]", afterRemove);
        Assert.DoesNotContain("[mcp_servers.contextguru]", afterRemove);

        // Removing again when already absent must succeed.
        installer.Uninstall("grok");
        Assert.Contains("[mcp_servers.other]", File.ReadAllText(target.ConfigPath));
    }

    [Fact]
    [Trait("Category", "GrokCli")]
    public void GrokCli_Install_MalformedConfig_FailsAndLeavesFileUntouched()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        const string broken = "[broken toml = =";
        Write(target.ConfigPath, broken);

        var ex = Assert.Throws<InstallerException>(() => NewGrokInstaller(dir.Path, RealGrokDir()).Install("grok"));

        Assert.Contains("unparseable", ex.Message);
        Assert.Equal(broken, File.ReadAllText(target.ConfigPath));
        Assert.Empty(Backups(dir));
    }

    [Fact]
    [Trait("Category", "GrokCli")]
    public void GrokCli_CoexistenceWithClaude_LeavesClaudeConfigUntouched()
    {
        using var dir = new TempDir();
        var claudeTarget = AgentTargets.For("claude", dir.Path);
        new AgentInstaller(dir.Path).Install("claude");
        var claudeBytes = File.ReadAllBytes(claudeTarget.ConfigPath);

        var grokInstaller = NewGrokInstaller(dir.Path, RealGrokDir());
        grokInstaller.Install("grok");
        Assert.Equal(claudeBytes, File.ReadAllBytes(claudeTarget.ConfigPath));

        grokInstaller.Uninstall("grok");
        Assert.Equal(claudeBytes, File.ReadAllBytes(claudeTarget.ConfigPath));
    }
}
