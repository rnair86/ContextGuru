using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;
using ContextGuru.Infrastructure.Install;
using ContextGuru.Install;

namespace ContextGuru.Tests;

// Every Muse install and uninstall test uses a TempDir as the base folder, so no real agent configuration is touched.
public class MuseInstallerTests
{
    const string MatchingGetJson = """{"name":"contextguru","status":"enabled","enabled":true,"required":false,"type":"stdio","command":"contextguru","args":[],"env":{},"cwd":null,"enabled_tools":null,"disabled_tools":null,"source":"user"}""";
    const string NotFoundGetJson = """{"error":{"kind":"not_found","name":"contextguru"}}""";
    const string MalformedGetJson = """{"error":{"kind":"mcp_configuration_fault","source":"settings.json","failure":"invalid_json","server":null,"field":null}}""";

    static AgentTarget Target(TempDir dir) => AgentTargets.For("muse", dir.Path);

    static AgentInstaller NewMuseInstaller(string baseFolder, string museSearchPath, Action<string>? beforeConfigWrite = null) =>
        new(baseFolder, [new JsonAgentConfigRegistrar(), new CodexCliConfigRegistrar(), new OpenCodeConfigRegistrar(), new GrokCliConfigRegistrar(), new MuseCliConfigRegistrar { MuseSearchPath = museSearchPath, BeforeConfigWrite = beforeConfigWrite }]);

    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    static string[] Files(TempDir dir) => Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories);

    static string[] Backups(TempDir dir) => Files(dir).Where(f => f.Contains(".bak")).Order().ToArray();

    static (int Code, string Output, string Error) RunInstaller(TempDir dir, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Installer.Run(args, dir.Path, output, error);
        return (code, output.ToString(), error.ToString());
    }

    // Stub muse for tests that must not reach a real one. Each call appends the arguments to calls.txt.
    static string StubMuse(TempDir stubDir, int getExit = 0, string getStdout = MatchingGetJson, string getStderr = "",
        int addExit = 0, string addStderr = "", int removeExit = 0, string removeStderr = "",
        bool removeDeletesServer = false, bool addWritesConfig = false)
    {
        if (getStdout != "")
        {
            File.WriteAllText(Path.Combine(stubDir.Path, "get-out.txt"), getStdout);
        }
        string[] lines =
        [
            "@echo off",
            """>>"%~dp0calls.txt" echo %*""",
            """if "%1 %2"=="mcp get" goto do_get""",
            """if "%1 %2"=="mcp add" goto do_add""",
            """if "%1 %2"=="mcp remove" goto do_remove""",
            "exit /b 99",
            ":do_get",
            .. getStdout != "" ? new[] { """type "%~dp0get-out.txt" """ } : Array.Empty<string>(),
            .. getStderr != "" ? new[] { $"echo {getStderr} 1>&2" } : Array.Empty<string>(),
            $"exit /b {getExit}",
            ":do_add",
            .. addStderr != "" ? new[] { $"echo {addStderr} 1>&2" } : Array.Empty<string>(),
            .. addWritesConfig && addExit == 0
                ? new[] { """if not exist "%XDG_CONFIG_HOME%\muse" mkdir "%XDG_CONFIG_HOME%\muse" """, """>"%XDG_CONFIG_HOME%\muse\settings.json" echo {"mcpServers":{"contextguru":{"type":"stdio","command":"contextguru"}},"schema_version":1}""" }
                : Array.Empty<string>(),
            $"exit /b {addExit}",
            ":do_remove",
            .. removeStderr != "" ? new[] { $"echo {removeStderr} 1>&2" } : Array.Empty<string>(),
            .. removeDeletesServer
                ? new[] { """>"%XDG_CONFIG_HOME%\muse\settings.json" echo {"schema_version":1}""" }
                : Array.Empty<string>(),
            $"exit /b {removeExit}",
        ];
        File.WriteAllLines(Path.Combine(stubDir.Path, "muse.cmd"), lines);
        return stubDir.Path;
    }

    static string[] StubCalls(TempDir stubDir) => File.ReadAllLines(Path.Combine(stubDir.Path, "calls.txt"));

    static string RealMuseDir()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "muse");
        Assert.True(File.Exists(Path.Combine(dir, "muse.cmd")), $"Expected muse.cmd in {dir}.");
        return dir;
    }

    static (int Code, string Stdout, string Stderr) RunMuseWithIsolatedHome(string museCmd, string xdgHome, string userHome, string workDir, params string[] args)
    {
        var info = new ProcessStartInfo(museCmd)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workDir,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        info.Environment["XDG_CONFIG_HOME"] = xdgHome;
        info.Environment["USERPROFILE"] = userHome;
        info.Environment["HOME"] = userHome;
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var stdoutTask = ReadBoundedAsync(museCmd, process.StandardOutput, cts.Token);
            var stderrTask = ReadBoundedAsync(museCmd, process.StandardError, cts.Token);
            var waitTask = process.WaitForExitAsync(cts.Token);
            Task.WhenAll(stdoutTask, stderrTask, waitTask).GetAwaiter().GetResult();
            return (process.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already exited before termination.
            }
            if (ex is OperationCanceledException)
            {
                throw new TimeoutException($"Timed out waiting for {museCmd}.");
            }
            throw;
        }
    }

    static async Task<string> ReadBoundedAsync(string command, StreamReader reader, CancellationToken ct)
    {
        const int maxChars = 1024 * 1024;
        var buffer = new char[4096];
        var result = new System.Text.StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return result.ToString();
            }
            if (result.Length + read > maxChars)
            {
                throw new InvalidOperationException($"{command} produced more than {maxChars} characters of output.");
            }
            result.Append(buffer, 0, read);
        }
    }

    [Fact]
    public void Muse_Install_WhenMissing_RunsGetThenAdd_AndWritesMarkedSkills()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);

        NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 1, getStdout: NotFoundGetJson, addWritesConfig: true)).Install("muse");

        Assert.Equal(["mcp get contextguru --json", "mcp add contextguru --user -- contextguru"], StubCalls(stub));
        Assert.True(File.Exists(target.ConfigPath));
        foreach (var name in AgentTargets.CommandNames)
        {
            var path = target.GetCommandPath(name);
            Assert.True(File.Exists(path), $"Missing {path}");
            Assert.True(target.IsManagedCommand(File.ReadAllText(path)));
        }
    }

    [Fact]
    public void Muse_Install_WhenAlreadyMatches_LeavesBytesUnchanged_AndCreatesNoBackup()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        const string initial = "{\"mcpServers\":{\"contextguru\":{\"type\":\"stdio\",\"command\":\"contextguru\"},\"other\":{\"type\":\"stdio\",\"command\":\"other\"}},\"schema_version\":1}\n";
        Write(target.ConfigPath, initial);
        var originalBytes = File.ReadAllBytes(target.ConfigPath);

        NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: MatchingGetJson)).Install("muse");

        Assert.Equal(["mcp get contextguru --json"], StubCalls(stub));
        Assert.Equal(originalBytes, File.ReadAllBytes(target.ConfigPath));
        Assert.Empty(Backups(dir));
    }

    [Theory]
    [InlineData("""{"type":"http","url":"https://example.com"}""")]
    [InlineData("""{"type":"stdio","command":"other","args":[],"env":{},"enabled":true,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":["--extra"],"env":{},"enabled":true,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{"FOO":"1"},"enabled":true,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"enabled":false,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"enabled":true,"source":"project"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"cwd":"C:/other","enabled":true,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"enabled_tools":["get_context"],"enabled":true,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"disabled_tools":["remove_context"],"enabled":true,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"required":true,"enabled":true,"source":"user"}""")]
    public void Muse_Install_WhenDifferent_RemovesThenAdds(string getJson)
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "{\"schema_version\":1,\"mcpServers\":{\"contextguru\":{\"type\":\"stdio\",\"command\":\"old\"}}}\n");

        NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: getJson, addWritesConfig: true)).Install("muse");

        Assert.Equal(
            ["mcp get contextguru --json", "mcp remove contextguru --user", "mcp add contextguru --user -- contextguru"],
            StubCalls(stub));
    }

    [Fact]
    public void Muse_Install_WhenAddFailsAfterRemove_LeavesOriginalUntouchedAndThrows()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        const string original = "{\"mcpServers\":{\"contextguru\":{\"type\":\"stdio\",\"command\":\"old\"},\"other\":{\"type\":\"stdio\",\"command\":\"other\"}},\"schema_version\":1}\n";
        Write(target.ConfigPath, original);
        var originalBytes = File.ReadAllBytes(target.ConfigPath);
        const string differentJson = """{"type":"stdio","command":"old","args":[],"env":{},"enabled":true,"source":"user"}""";

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: differentJson, removeDeletesServer: true, addExit: 1, addStderr: "add failed"))
                .Install("muse"));

        Assert.Equal("add failed", ex.Message);
        Assert.Equal(originalBytes, File.ReadAllBytes(target.ConfigPath));
        Assert.Empty(Backups(dir));
        foreach (var name in AgentTargets.CommandNames)
        {
            Assert.False(File.Exists(target.GetCommandPath(name)));
        }
    }

    [Fact]
    public void Muse_Install_WhenRemoveFailsAfterModifying_LeavesOriginalUntouchedAndThrows()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        const string original = "{\"mcpServers\":{\"contextguru\":{\"type\":\"stdio\",\"command\":\"old\"}},\"schema_version\":1}\n";
        Write(target.ConfigPath, original);
        var originalBytes = File.ReadAllBytes(target.ConfigPath);
        const string differentJson = """{"type":"stdio","command":"old","args":[],"env":{},"enabled":true,"source":"user"}""";

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: differentJson, removeDeletesServer: true, removeExit: 2, removeStderr: "remove failed"))
                .Install("muse"));

        Assert.Equal("remove failed", ex.Message);
        Assert.Equal(originalBytes, File.ReadAllBytes(target.ConfigPath));
        Assert.Empty(Backups(dir));
    }

    [Fact]
    public void Muse_Install_WhenConfigChangedConcurrently_RefusesOverwriteAndKeepsConcurrentEdit()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "{\"mcpServers\":{\"contextguru\":{\"type\":\"stdio\",\"command\":\"old\"}},\"schema_version\":1}\n");
        const string concurrent = "{\"mcpServers\":{\"concurrent\":{\"type\":\"stdio\",\"command\":\"concurrent\"}},\"schema_version\":1}\n";
        const string differentJson = """{"type":"stdio","command":"old","args":[],"env":{},"enabled":true,"source":"user"}""";

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: differentJson, addWritesConfig: true),
                beforeConfigWrite: _ => File.WriteAllText(target.ConfigPath, concurrent)).Install("muse"));

        Assert.Contains("modified while installing", ex.Message);
        Assert.Equal(concurrent, File.ReadAllText(target.ConfigPath));
        Assert.Empty(Backups(dir));
    }

    [Fact]
    public void Muse_Install_WhenGetReturnsConfigurationFault_ThrowsAndLeavesFileUntouched()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        const string broken = "{ broken json";
        Write(target.ConfigPath, broken);

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 1, getStdout: MalformedGetJson)).Install("muse"));

        Assert.Equal("Could not read the Muse Code CLI configuration (mcp_configuration_fault: invalid_json).", ex.Message);
        Assert.Equal(broken, File.ReadAllText(target.ConfigPath));
        Assert.Empty(Backups(dir));
    }

    [Fact]
    public void Muse_Install_WhenGetReturnsNotFoundForOtherServer_ThrowsWithoutCallingAdd()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        const string otherNotFound = """{"error":{"kind":"not_found","name":"other"}}""";

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 1, getStdout: otherNotFound)).Install("muse"));

        Assert.Equal("Could not read the Muse Code CLI configuration (not_found).", ex.Message);
        Assert.Equal(["mcp get contextguru --json"], StubCalls(stub));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{}")]
    [InlineData("""{"type":"unknown_transport"}""")]
    [InlineData("""{"type":"http"}""")]
    [InlineData("""{"type":"http","url":""}""")]
    [InlineData("""{"type":"http","url":"https://example.com","enabled":"yes"}""")]
    [InlineData("""{"type":"http","url":"https://example.com","required":"yes"}""")]
    [InlineData("""{"type":"http","url":"https://example.com","enabled":null}""")]
    [InlineData("""{"type":"http","url":"https://example.com","source":null}""")]
    [InlineData("""{"type":"http","url":"https://example.com","required":null}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"enabled":true,"required":"yes","source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"enabled":true,"required":null,"source":"user"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru"}""")]
    [InlineData("""{"type":"stdio","command":"contextguru","args":[],"env":{},"enabled":"yes","source":"user"}""")]
    public void Muse_Install_WhenGetReturnsUnreadableOutput_ThrowsWithoutCallingAdd(string getJson)
    {
        using var dir = new TempDir();
        using var stub = new TempDir();

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: getJson)).Install("muse"));

        Assert.Equal("Could not read the output of `muse mcp get`.", ex.Message);
        Assert.Equal(["mcp get contextguru --json"], StubCalls(stub));
    }

    [Fact]
    public void Muse_Install_WhenGetReturnsOtherFailure_ThrowsWithoutCallingAdd()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 2, getStdout: "", getStderr: "boom")).Install("muse"));

        Assert.Equal("boom", ex.Message);
        Assert.Equal(["mcp get contextguru --json"], StubCalls(stub));
    }

    [Fact]
    public void Muse_Install_MissingCli_ThrowsAndWritesNothing()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();

        var ex = Assert.Throws<InstallerException>(() => NewMuseInstaller(dir.Path, empty.Path).Install("muse"));

        Assert.Equal("Could not find muse on the PATH. Install the Muse Code CLI and try again.", ex.Message);
        Assert.Empty(Files(dir));
        Assert.False(Directory.Exists(Path.GetDirectoryName(Target(dir).ConfigPath)));
    }

    [Fact]
    public void Muse_Uninstall_WithoutConfig_SucceedsWithoutCli_AndRemovesOnlyMarkedSkills()
    {
        using var dir = new TempDir();
        using var empty = new TempDir();
        var target = Target(dir);
        var managed = target.GetCommandPath("save-context");
        var custom = target.GetCommandPath("get-context");
        Write(managed, TemplateRenderer.Render("save-context", target));
        Write(custom, "custom user skill\n");

        NewMuseInstaller(dir.Path, empty.Path).Uninstall("muse");

        Assert.False(File.Exists(managed));
        Assert.Equal("custom user skill\n", File.ReadAllText(custom));
    }

    [Fact]
    public void Muse_Uninstall_CallsCliRemoveWithUserFlag_AndRemovesMarkedSkills()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "{\"schema_version\":1,\"mcpServers\":{\"other\":{\"type\":\"stdio\",\"command\":\"other\"}}}\n");
        var managed = target.GetCommandPath("list-contexts");
        Write(managed, TemplateRenderer.Render("list-contexts", target));

        NewMuseInstaller(dir.Path, StubMuse(stub)).Uninstall("muse");

        Assert.Equal(["mcp remove contextguru --user"], StubCalls(stub));
        Assert.False(File.Exists(managed));
    }

    [Fact]
    public void Muse_Uninstall_CliFailure_ThrowsAndLeavesSkills()
    {
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "{\"schema_version\":1,\"mcpServers\":{}}\n");
        var managed = target.GetCommandPath("save-context");
        Write(managed, TemplateRenderer.Render("save-context", target));

        var ex = Assert.Throws<InstallerException>(() =>
            NewMuseInstaller(dir.Path, StubMuse(stub, removeExit: 4, removeStderr: "cannot remove")).Uninstall("muse"));

        Assert.Equal("cannot remove", ex.Message);
        Assert.True(File.Exists(managed));
    }

    [Fact]
    public void Muse_CliRunner_UninstallWithoutConfig_ExitsZero()
    {
        using var dir = new TempDir();

        var (code, output, error) = RunInstaller(dir, "uninstall", "--agent", "muse");

        Assert.Equal(0, code);
        Assert.Empty(error);
        Assert.Equal("Uninstalled ContextGuru for muse.", output.Trim());
    }

    [Fact]
    public void Muse_Install_PreservesProtectedWindowsAclOnConfigAndBackup()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        using var dir = new TempDir();
        using var stub = new TempDir();
        var target = Target(dir);
        Write(target.ConfigPath, "{\"mcpServers\":{\"contextguru\":{\"type\":\"stdio\",\"command\":\"old\"}},\"schema_version\":1}\n");
        var user = WindowsIdentity.GetCurrent().User!;
        var restricted = new FileSecurity();
        restricted.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        restricted.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(target.ConfigPath).SetAccessControl(restricted);
        const string differentJson = """{"type":"stdio","command":"old","args":[],"env":{},"enabled":true,"source":"user"}""";

        NewMuseInstaller(dir.Path, StubMuse(stub, getExit: 0, getStdout: differentJson, addWritesConfig: true)).Install("muse");

        var backup = Assert.Single(Backups(dir));
        foreach (var path in new[] { target.ConfigPath, backup })
        {
            var acl = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
            Assert.True(acl.AreAccessRulesProtected);
            var rules = acl.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier));
            var rule = Assert.Single(rules.Cast<FileSystemAccessRule>());
            Assert.Equal(user, rule.IdentityReference);
        }
    }

    [Fact]
    [Trait("Category", "MuseCli")]
    public void MuseCli_Install_RegistersServer_IsIdempotent_AndDropsBackup()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var installer = NewMuseInstaller(dir.Path, RealMuseDir());

        installer.Install("muse");

        Assert.True(File.Exists(target.ConfigPath));
        var firstBytes = File.ReadAllBytes(target.ConfigPath);
        var doc = JsonNode.Parse(firstBytes)!.AsObject();
        var server = doc["mcpServers"]!["contextguru"]!.AsObject();
        Assert.Equal("stdio", server["type"]!.GetValue<string>());
        Assert.Equal("contextguru", server["command"]!.GetValue<string>());
        Assert.Empty(Backups(dir));

        installer.Install("muse");

        Assert.Equal(firstBytes, File.ReadAllBytes(target.ConfigPath));
        Assert.Empty(Backups(dir));
        foreach (var name in AgentTargets.CommandNames)
        {
            Assert.True(target.IsManagedCommand(File.ReadAllText(target.GetCommandPath(name))));
        }
    }

    [Fact]
    [Trait("Category", "MuseCli")]
    public void MuseCli_InstallThenUninstall_PreservesOtherServers_AndHandlesMissingServer()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        const string initial = "{\"mcpServers\":{\"other\":{\"type\":\"stdio\",\"command\":\"other\"}},\"schema_version\":1}\n";
        Write(target.ConfigPath, initial);
        var originalBytes = File.ReadAllBytes(target.ConfigPath);
        var installer = NewMuseInstaller(dir.Path, RealMuseDir());

        installer.Install("muse");
        var afterInstall = JsonNode.Parse(File.ReadAllText(target.ConfigPath))!.AsObject();
        Assert.Equal("other", afterInstall["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Equal("contextguru", afterInstall["mcpServers"]!["contextguru"]!["command"]!.GetValue<string>());
        var installBackups = Backups(dir);
        Assert.Single(installBackups);
        Assert.Equal(originalBytes, File.ReadAllBytes(installBackups[0]));

        installer.Uninstall("muse");
        var afterRemove = JsonNode.Parse(File.ReadAllText(target.ConfigPath))!.AsObject();
        Assert.Equal("other", afterRemove["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Null(afterRemove["mcpServers"]!["contextguru"]);

        var countAfterFirstUninstall = Backups(dir).Length;
        installer.Uninstall("muse");
        Assert.Equal(countAfterFirstUninstall, Backups(dir).Length);
    }

    [Fact]
    [Trait("Category", "MuseCli")]
    public void MuseCli_Install_WhenDifferentArgs_ReplacesEntry()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var museDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        var museCmd = Path.Combine(RealMuseDir(), "muse.cmd");
        var spec = new AgentCliSpec("muse", "Muse Code CLI", ["muse.cmd"], "XDG_CONFIG_HOME");
        Directory.CreateDirectory(museDir);
        AgentCli.RunCheckedIn(spec, museCmd, xdgHome, museDir, "mcp", "add", "contextguru", "--user", "--", "contextguru", "--extra");

        NewMuseInstaller(dir.Path, RealMuseDir()).Install("muse");

        var (code, stdout, _) = AgentCli.RunIn(spec, museCmd, xdgHome, museDir, "mcp", "get", "contextguru", "--json");
        Assert.Equal(0, code);
        var obj = JsonNode.Parse(stdout)!.AsObject();
        Assert.Equal("contextguru", obj["command"]!.GetValue<string>());
        Assert.Empty(obj["args"]!.AsArray());
    }

    [Fact]
    [Trait("Category", "MuseCli")]
    public void MuseCli_Install_MalformedConfig_FailsAndLeavesFileUntouched()
    {
        using var dir = new TempDir();
        var target = Target(dir);
        const string broken = "{ broken json";
        Write(target.ConfigPath, broken);

        var ex = Assert.Throws<InstallerException>(() => NewMuseInstaller(dir.Path, RealMuseDir()).Install("muse"));

        Assert.Contains("mcp_configuration_fault", ex.Message);
        Assert.Equal(broken, File.ReadAllText(target.ConfigPath));
        Assert.Empty(Backups(dir));
    }

    [Theory]
    [Trait("Category", "MuseCli")]
    [InlineData(true)]
    [InlineData(false)]
    public void MuseCli_NativeSkill_ShadowsIsolatedSharedCopy_AndUninstallLeavesSharedCopy(bool sharedFirst)
    {
        using var dir = new TempDir();
        var target = Target(dir);
        var museDir = Path.GetDirectoryName(target.ConfigPath)!;
        var xdgHome = Path.GetDirectoryName(museDir)!;
        var museCmd = Path.Combine(RealMuseDir(), "muse.cmd");
        var sharedSkill = Path.Combine(dir.Path, ".agents", "skills", "cg-save-context", "SKILL.md");
        var codexSkill = Path.Combine(dir.Path, ".codex", "skills", "cg-save-context", "SKILL.md");
        const string sharedContent = "---\nname: cg-save-context\ndescription: Isolated shared Codex skill.\n---\nshared body\n";
        const string codexContent = "---\nname: cg-save-context\ndescription: Isolated Codex home skill.\n---\ncodex body\n";

        var installer = NewMuseInstaller(dir.Path, RealMuseDir());
        if (sharedFirst)
        {
            Write(sharedSkill, sharedContent);
            Write(codexSkill, codexContent);
            installer.Install("muse");
        }
        else
        {
            installer.Install("muse");
            Write(sharedSkill, sharedContent);
            Write(codexSkill, codexContent);
        }

        var (code, stdout, _) = RunMuseWithIsolatedHome(museCmd, xdgHome, dir.Path, museDir, "skills", "inspect", "cg-save-context", "--json");
        Assert.Equal(0, code);
        var skill = JsonNode.Parse(stdout)!["skill"]!.AsObject();
        Assert.Equal("$CONFIG_DIR/skills/cg-save-context/SKILL.md", skill["path"]!.GetValue<string>());
        Assert.Equal("Run ContextGuru save-context.", skill["description"]!.GetValue<string>());

        installer.Uninstall("muse");
        Assert.Equal(sharedContent, File.ReadAllText(sharedSkill));
        Assert.Equal(codexContent, File.ReadAllText(codexSkill));

        var (afterCode, afterStdout, _) = RunMuseWithIsolatedHome(museCmd, xdgHome, dir.Path, museDir, "skills", "inspect", "cg-save-context", "--json");
        Assert.Equal(0, afterCode);
        var afterSkill = JsonNode.Parse(afterStdout)!["skill"]!.AsObject();
        Assert.Equal("$HOME/.agents/skills/cg-save-context/SKILL.md", afterSkill["path"]!.GetValue<string>());
        Assert.Equal("Isolated shared Codex skill.", afterSkill["description"]!.GetValue<string>());
    }
}
