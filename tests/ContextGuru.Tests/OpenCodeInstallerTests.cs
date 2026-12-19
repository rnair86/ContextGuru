using System.Text.Json.Nodes;
using ContextGuru.Core.Install;
using ContextGuru.Infrastructure.Install;
using ContextGuru.Install;

namespace ContextGuru.Tests;

// Every OpenCode install and uninstall test uses a TempDir as the base folder, so no real agent configuration is touched.
public class OpenCodeInstallerTests
{
    static readonly DateTime Old = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    static AgentTarget Target(TempDir dir) => AgentTargets.For("opencode", dir.Path);

    static AgentInstaller NewOpenCodeInstaller(string baseFolder, string openCodeSearchPath, Action<string>? beforeConfigWrite = null) =>
        new(baseFolder, [new JsonAgentConfigRegistrar(), new CodexCliConfigRegistrar(), new OpenCodeConfigRegistrar { OpenCodeSearchPath = openCodeSearchPath, BeforeConfigWrite = beforeConfigWrite }]);

    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    static string[] Files(TempDir dir) => Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories);

    static string[] Backups(TempDir dir) => Files(dir).Where(f => f.Contains(".bak")).Order().ToArray();

    static JsonNode ReadConfig(AgentTarget target) => JsonNode.Parse(File.ReadAllText(target.ConfigPath))!;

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

    static void Link(string linkPath, string realPath, string text)
    {
        Write(realPath, text);
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        File.CreateSymbolicLink(linkPath, realPath);
    }

    static Action<string> EditWhileStaged(TempDir dir, string text) => path =>
    {
        Assert.Contains(Files(dir), f => f.EndsWith(".tmp", StringComparison.Ordinal));
        Write(path, text);
    };

    // Stub opencode for tests that must not reach a real one. Each call appends XDG_CONFIG_HOME, the current folder and the arguments
    // to calls.txt next to it. When writeConfig is true, it writes configJson (defaulting to the expected OpenCode v2 entry) to %XDG_CONFIG_HOME%\opencode\opencode.json.
    static string StubOpenCode(TempDir stubDir, int exitCode = 0, string stderr = "boom", bool writeConfig = true,
        string configJson = """{"mcp":{"servers":{"contextguru":{"type":"local","command":["contextguru"]}}}}""")
    {
        string[] lines =
        [
            "@echo off",
            """>>"%~dp0calls.txt" echo %XDG_CONFIG_HOME%""",
            """>>"%~dp0calls.txt" echo %CD%""",
            """>>"%~dp0calls.txt" echo %*""",
            "echo NOISE-OUT",
            .. stderr == "" ? (string[])[] : [$"echo {stderr} 1>&2"],
            .. writeConfig && exitCode == 0
                ? new[] { """if not exist "%XDG_CONFIG_HOME%\opencode" mkdir "%XDG_CONFIG_HOME%\opencode" """, $""">"%XDG_CONFIG_HOME%\opencode\opencode.json" echo {configJson}""" }
                : Array.Empty<string>(),
            $"exit /b {exitCode}",
        ];
        File.WriteAllLines(Path.Combine(stubDir.Path, "opencode.cmd"), lines);
        return stubDir.Path;
    }

    static string[] StubCalls(TempDir stubDir) => File.ReadAllLines(Path.Combine(stubDir.Path, "calls.txt"));

    static void WithOpenCodeTempEnv(TempDir dir, Action action)
    {
        (string Name, string? Previous)[] vars =
        [
            ("XDG_DATA_HOME", Environment.GetEnvironmentVariable("XDG_DATA_HOME")),
            ("XDG_CACHE_HOME", Environment.GetEnvironmentVariable("XDG_CACHE_HOME")),
            ("XDG_STATE_HOME", Environment.GetEnvironmentVariable("XDG_STATE_HOME")),
        ];
        try
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dir.Sub("xdg-data"));
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", dir.Sub("xdg-cache"));
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", dir.Sub("xdg-state"));
            action();
        }
        finally
        {
            foreach (var (name, previous) in vars)
            {
                Environment.SetEnvironmentVariable(name, previous);
            }
        }
    }

    [Fact]
    public void OpenCode_Install_RunsInStagingXdg_AndTempWorkingDir_WithExactArgs()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        var xdgConfig = Path.Combine(dir.Path, ".config");
        var installer = NewOpenCodeInstaller(dir.Path, StubOpenCode(stub));

        installer.Install("opencode");

        var calls = StubCalls(stub);
        Assert.Equal(3, calls.Length);
        Assert.NotEqual(xdgConfig, calls[0]);
        Assert.NotEqual(xdgConfig, calls[1]);
        Assert.NotEqual(Environment.CurrentDirectory, calls[1]);
        Assert.Equal("mcp add contextguru --global -- contextguru", calls[2]);
        var entry = ReadConfig(target)["mcp"]!["servers"]!["contextguru"]!;
        Assert.Equal("local", (string)entry["type"]!);
        Assert.Equal(["contextguru"], entry["command"]!.AsArray().Select(n => (string)n!));
        foreach (var name in AgentTargets.CommandNames)
        {
            var text = File.ReadAllText(target.GetCommandPath(name));
            Assert.True(target.IsManagedCommand(text));
            Assert.Equal(TemplateRenderer.Render(name, target), text);
        }
    }

    [Fact]
    public void OpenCode_Install_CliExitsZeroWithoutRegistering_Throws_WritesNothing()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();

        var ex = Assert.Throws<InstallerException>(() =>
            NewOpenCodeInstaller(dir.Path, StubOpenCode(stub, writeConfig: false)).Install("opencode"));

        Assert.Contains("opencode mcp add", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void OpenCode_Install_CliExitsZeroWithWrongEntry_Throws_WritesNothing()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var wrong = """{"mcp":{"servers":{"contextguru":{"type":"local","command":["wrong"]}}}}""";

        var ex = Assert.Throws<InstallerException>(() =>
            NewOpenCodeInstaller(dir.Path, StubOpenCode(stub, configJson: wrong)).Install("opencode"));

        Assert.Contains("opencode mcp add", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void OpenCode_Install_ConfigChangedAfterRead_Aborts_LeavesNewerFile_NoBackup_NoCommandFiles()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, """{"a":1}""");
        var installer = NewOpenCodeInstaller(dir.Path, StubOpenCode(stub), EditWhileStaged(dir, """{ "edited": true }"""));

        var ex = Assert.Throws<InstallerException>(() => installer.Install("opencode"));

        Assert.Contains("Run the command again", ex.Message);
        Assert.Equal("""{ "edited": true }""", File.ReadAllText(target.ConfigPath));
        Assert.Equal([target.ConfigPath], Files(dir));
    }

    [Fact]
    public void OpenCode_Install_AlreadyRegistered_DoesNotCallCli_LeavesConfigAndNoBackup_WritesCommands()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        var original = """{"mcp":{"servers":{"contextguru":{"type":"local","command":["contextguru"]},"other":{"type":"local","command":["x"]}}},"theme":"dark"}""";
        Write(target.ConfigPath, original);

        NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Install("opencode");

        Assert.False(File.Exists(Path.Combine(stub.Path, "calls.txt")));
        Assert.Equal(original, File.ReadAllText(target.ConfigPath));
        Assert.Empty(Backups(dir));
        Assert.All(AgentTargets.CommandNames, name => Assert.True(File.Exists(target.GetCommandPath(name))));
    }

    [Theory]
    [InlineData("""{"mcp":{"servers":{"contextguru":{"type":"local","command":["other"]}}}}""")]
    [InlineData("""{"mcp":{"servers":{"contextguru":{"type":"local","command":["contextguru","extra"]}}}}""")]
    [InlineData("""{"mcp":{"servers":{"contextguru":{"type":"remote","url":"https://example.com"}}}}""")]
    public void OpenCode_Install_DifferentEntry_CallsCli(string config)
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        Write(Target(dir).ConfigPath, config);

        NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Install("opencode");

        Assert.Equal("mcp add contextguru --global -- contextguru", StubCalls(stub)[2]);
    }

    [Fact]
    public void OpenCode_Install_NotFound_Throws_NamingOpenCodeAndPath_WritesNothing()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();

        var ex = Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, empty.Path).Install("opencode"));

        Assert.Equal("Could not find opencode on the PATH. Install the OpenCode CLI and try again.", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void OpenCode_Install_NonZeroExit_ReportsStderr_NoBackup_NoCommandFiles()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, """{"a":1}""");

        var ex = Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, StubOpenCode(stub, exitCode: 3)).Install("opencode"));

        Assert.Equal("boom", ex.Message);
        Assert.Equal([target.ConfigPath], Files(dir));
    }

    [Fact]
    public void OpenCode_Install_NonZeroExit_WithEmptyStderr_NamesExitCode()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();

        var ex = Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, StubOpenCode(stub, exitCode: 5, stderr: "")).Install("opencode"));

        Assert.Equal("opencode mcp add failed with exit code 5.", ex.Message);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("// comment\n{\"a\": 1}")]
    [InlineData("{\"a\": 1, \"a\": 2}")]
    [InlineData("{\"mcp\": []}")]
    [InlineData("{\"mcp\": null}")]
    [InlineData("{\"mcp\": {\"servers\": []}}")]
    [InlineData("{\"mcp\": {\"servers\": null}}")]
    [InlineData("{\"mcp\": {\"servers\": {\"contextguru\": {\"type\": \"local\", \"type\": \"remote\"}}}}")]
    public void OpenCode_Install_UnparseableOrComments_Throws_DoesNotCallCli_ChangesNothing(string config)
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, config);

        var ex = Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Install("opencode"));

        Assert.NotEmpty(ex.Message);
        Assert.False(File.Exists(Path.Combine(stub.Path, "calls.txt")));
        Assert.Equal(config, File.ReadAllText(target.ConfigPath));
        Assert.Equal([target.ConfigPath], Files(dir));
    }

    [Fact]
    public void OpenCode_Install_JsoncOnly_Throws_DoesNotCallCli_ChangesNothing()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var jsonc = Path.Combine(Path.GetDirectoryName(Target(dir).ConfigPath)!, "opencode.jsonc");
        Write(jsonc, "// comment\n{}");

        var ex = Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Install("opencode"));

        Assert.Contains("opencode.jsonc", ex.Message);
        Assert.False(File.Exists(Path.Combine(stub.Path, "calls.txt")));
        Assert.Equal([jsonc], Files(dir));
    }

    [Fact]
    public void OpenCode_Install_BothJsonAndJsonc_Throws_DoesNotCallCli_ChangesNothing()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        var jsonc = Path.Combine(Path.GetDirectoryName(target.ConfigPath)!, "opencode.jsonc");
        Write(target.ConfigPath, """{"a":1}""");
        Write(jsonc, "// comment\n{}");

        var ex = Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Install("opencode"));

        Assert.Contains("opencode.jsonc", ex.Message);
        Assert.False(File.Exists(Path.Combine(stub.Path, "calls.txt")));
        Assert.Equal("""{"a":1}""", File.ReadAllText(target.ConfigPath));
        Assert.Equal("// comment\n{}", File.ReadAllText(jsonc));
    }

    [Fact]
    public void OpenCode_Install_InvalidUtf8_Throws_DoesNotCallCli_ChangesNothing()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        byte[] bytes = [.. "{\"a\":\"x"u8, 0xFF, .. "y\"}"u8];
        Directory.CreateDirectory(Path.GetDirectoryName(target.ConfigPath)!);
        File.WriteAllBytes(target.ConfigPath, bytes);

        Assert.Throws<InstallerException>(() => NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Install("opencode"));

        Assert.False(File.Exists(Path.Combine(stub.Path, "calls.txt")));
        Assert.Equal(bytes, File.ReadAllBytes(target.ConfigPath));
        Assert.Equal([target.ConfigPath], Files(dir));
    }

    [Fact]
    public void OpenCode_Uninstall_RemovesOnlyEntryAndMarkedFiles_KeepsOtherKeysAndServers()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        var original = """
            {
              "theme": "dark é <b>&'",
              "mcp": {
                "servers": {
                  "x": { "type": "local", "command": ["npx", "a<b>&'é"] },
                  "contextguru": { "type": "local", "command": ["contextguru"] }
                },
                "timeout": 10
              },
              "z": 1
            }
            """;
        Write(target.ConfigPath, original);
        foreach (var name in AgentTargets.CommandNames)
        {
            Write(target.GetCommandPath(name), name == "save-context" ? "mine" : TemplateRenderer.Render(name, target));
        }

        NewOpenCodeInstaller(dir.Path, StubOpenCode(stub)).Uninstall("opencode");

        Assert.False(File.Exists(Path.Combine(stub.Path, "calls.txt")));
        var text = File.ReadAllText(target.ConfigPath);
        Assert.Contains("dark é <b>&'", text);
        Assert.Contains("a<b>&'é", text);
        Assert.DoesNotContain("\\u", text);
        var root = JsonNode.Parse(text)!;
        Assert.Equal(1, (int)root["z"]!);
        Assert.Equal(10, (int)root["mcp"]!["timeout"]!);
        Assert.Equal(["x"], ((JsonObject)root["mcp"]!["servers"]!).Select(p => p.Key));
        Assert.Equal("mine", File.ReadAllText(target.GetCommandPath("save-context")));
        foreach (var name in AgentTargets.CommandNames.Where(n => n != "save-context"))
        {
            Assert.False(File.Exists(target.GetCommandPath(name)));
        }
        Assert.Equal(original, File.ReadAllText(target.ConfigPath + ".bak"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"theme":"dark"}""")]
    [InlineData("""{"mcp":{"servers":{"x":{"type":"local","command":["x"]}}}}""")]
    public void OpenCode_Uninstall_NoConfigOrNoEntry_Succeeds_ChangesNothing(string? config)
    {
        using var dir = new TempDir();
        using var empty = new TempDir();
        var target = Target(dir);
        if (config is not null)
        {
            Write(target.ConfigPath, config);
        }

        NewOpenCodeInstaller(dir.Path, empty.Path).Uninstall("opencode");

        if (config is null)
        {
            Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
        }
        else
        {
            Assert.Equal(config, File.ReadAllText(target.ConfigPath));
            Assert.Empty(Backups(dir));
        }
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("// comment\n{\"mcp\":{\"servers\":{\"contextguru\":{\"type\":\"local\",\"command\":[\"contextguru\"]}}}}")]
    [InlineData("{\"mcp\":[]}")]
    [InlineData("{\"mcp\":{\"servers\":[]}}")]
    public void OpenCode_Uninstall_UnparseableOrCommentsOrNonObject_Exits1_ChangesNothing(string config)
    {
        using var dir = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, config);
        Write(target.GetCommandPath("save-context"), TemplateRenderer.Render("save-context", target));
        AgeFiles(dir);
        var before = Files(dir).Order().ToArray();

        var (code, output, error) = RunInstaller(dir, "uninstall", "--agent", "opencode");

        Assert.Equal(1, code);
        Assert.Empty(output);
        Assert.NotEmpty(error);
        Assert.Equal(before, Files(dir).Order());
        Assert.All(Files(dir), f => Assert.Equal(Old, File.GetLastWriteTimeUtc(f)));
    }

    [Fact]
    public void OpenCode_Uninstall_JsoncOnly_Exits1_ChangesNothing()
    {
        using var dir = new TempDir();
        var jsonc = Path.Combine(Path.GetDirectoryName(Target(dir).ConfigPath)!, "opencode.jsonc");
        Write(jsonc, "// comment\n{}");

        var (code, output, error) = RunInstaller(dir, "uninstall", "--agent", "opencode");

        Assert.Equal(1, code);
        Assert.Empty(output);
        Assert.Contains("opencode.jsonc", error);
        Assert.Equal([jsonc], Files(dir));
    }

    [Fact]
    public void OpenCode_Uninstall_ConfigChangedAfterRead_Aborts_LeavesNewerFile_NoBackup_KeepsCommandFiles()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, """{"mcp":{"servers":{"contextguru":{"type":"local","command":["contextguru"]}}}}""");
        Write(target.GetCommandPath("save-context"), TemplateRenderer.Render("save-context", target));
        var before = Files(dir).Order().ToArray();
        var installer = NewOpenCodeInstaller(dir.Path, empty.Path, EditWhileStaged(dir, """{ "edited": true }"""));

        Assert.Throws<InstallerException>(() => installer.Uninstall("opencode"));

        Assert.Equal("""{ "edited": true }""", File.ReadAllText(target.ConfigPath));
        Assert.Equal(before, Files(dir).Order());
    }

    [Fact]
    public void OpenCode_Uninstall_SymlinkedConfig_UpdatesTarget_KeepsLink()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();
        var target = Target(dir);
        var real = Path.Combine(dir.Sub("dotfiles"), "opencode.json");
        Link(target.ConfigPath, real, """{"mcp":{"servers":{"contextguru":{"type":"local","command":["contextguru"]},"x":{}}}}""");

        NewOpenCodeInstaller(dir.Path, empty.Path).Uninstall("opencode");

        Assert.NotNull(new FileInfo(target.ConfigPath).LinkTarget);
        var servers = (JsonObject)JsonNode.Parse(File.ReadAllText(real))!["mcp"]!["servers"]!;
        Assert.Equal(["x"], servers.Select(p => p.Key));
        Assert.True(File.Exists(real + ".bak"));
    }

    // Real OpenCode CLI tests. Safe because XDG_CONFIG_HOME (via registrar) and XDG_DATA/CACHE/STATE_HOME (via helper) point under TempDir.
    [Fact, Trait("Category", "OpenCodeCli")]
    public void Install_OpenCode_AddsEntry_AndWritesMarkedCommands()
    {
        using var dir = new TempDir();
        var target = Target(dir);

        WithOpenCodeTempEnv(dir, () => new AgentInstaller(dir.Path).Install("opencode"));

        var entry = ReadConfig(target)["mcp"]!["servers"]!["contextguru"]!;
        Assert.Equal("local", (string)entry["type"]!);
        Assert.Equal(["contextguru"], entry["command"]!.AsArray().Select(n => (string)n!));
        foreach (var name in AgentTargets.CommandNames)
        {
            var text = File.ReadAllText(target.GetCommandPath(name));
            Assert.True(target.IsManagedCommand(text));
            Assert.Equal(TemplateRenderer.Render(name, target), text);
        }
        Assert.Empty(Backups(dir));
        Assert.DoesNotContain(Files(dir), f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact, Trait("Category", "OpenCodeCli")]
    public void Install_OpenCode_Twice_ChangesNothing()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var installer = new AgentInstaller(dir.Path);

        WithOpenCodeTempEnv(dir, () =>
        {
            installer.Install("opencode");
            var before = File.ReadAllBytes(target.ConfigPath);
            var commandBefore = AgentTargets.CommandNames.ToDictionary(n => n, n => File.ReadAllText(target.GetCommandPath(n)));
            File.SetLastWriteTimeUtc(target.ConfigPath, Old);

            installer.Install("opencode");

            Assert.Equal(before, File.ReadAllBytes(target.ConfigPath));
            Assert.Equal(Old, File.GetLastWriteTimeUtc(target.ConfigPath));
            foreach (var (name, text) in commandBefore)
            {
                Assert.Equal(text, File.ReadAllText(target.GetCommandPath(name)));
            }
            Assert.Empty(Backups(dir));
        });
    }

    [Fact, Trait("Category", "OpenCodeCli")]
    public void Install_OpenCode_ExistingConfig_KeepsOtherKeysAndServers_AcrossUninstall()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var original = """{"theme":"dark","mcp":{"servers":{"other":{"type":"local","command":["npx","x"]}}}}""";
        Write(target.ConfigPath, original);
        var installer = new AgentInstaller(dir.Path);

        WithOpenCodeTempEnv(dir, () =>
        {
            installer.Install("opencode");
            Assert.Equal("local", (string)ReadConfig(target)["mcp"]!["servers"]!["contextguru"]!["type"]!);
            installer.Uninstall("opencode");
        });

        var root = ReadConfig(target);
        Assert.Equal("dark", (string)root["theme"]!);
        var servers = (JsonObject)root["mcp"]!["servers"]!;
        Assert.Equal(["other"], servers.Select(p => p.Key));
        var expectedOther = JsonNode.Parse("""{"type":"local","command":["npx","x"]}""");
        Assert.True(JsonNode.DeepEquals(expectedOther, servers["other"]));
        Assert.All(AgentTargets.CommandNames, name => Assert.False(File.Exists(target.GetCommandPath(name))));
    }

    [Fact, Trait("Category", "OpenCodeCli")]
    public void Install_OpenCode_DifferentEntry_IsReplaced_AndOldConfigBackedUp()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var stale = """{"mcp":{"servers":{"contextguru":{"type":"local","command":["old","arg"]}}}}""";
        Write(target.ConfigPath, stale);

        WithOpenCodeTempEnv(dir, () => new AgentInstaller(dir.Path).Install("opencode"));

        var entry = ReadConfig(target)["mcp"]!["servers"]!["contextguru"]!;
        Assert.Equal("local", (string)entry["type"]!);
        Assert.Equal(["contextguru"], entry["command"]!.AsArray().Select(n => (string)n!));
        Assert.Equal(stale, File.ReadAllText(target.ConfigPath + ".bak"));
    }
}
