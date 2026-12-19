using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>Registers OpenCode via its CLI (`opencode mcp add --global`) and unregisters by strict JSON edit (v2 has no `mcp remove`).</summary>
public sealed class OpenCodeConfigRegistrar : IAgentConfigRegistrar
{
    const string ServerName = "contextguru";

    static readonly AgentCliSpec Cli = new("opencode", "OpenCode CLI", ["opencode.exe", "opencode.cmd"], "XDG_CONFIG_HOME");

    // Test hook: the value searched for opencode instead of the PATH environment variable.
    internal string? OpenCodeSearchPath { get; init; }

    // Test hook, called once the config's temp file is written, just before the re-check and the replace.
    internal Action<string>? BeforeConfigWrite { get; init; }

    public IReadOnlyCollection<string> Agents => ["opencode"];

    public void Register(AgentTarget target)
    {
        var configDir = Path.GetDirectoryName(target.ConfigPath)!;
        RejectUnsupportedJsonc(configDir);

        // Parse first: OpenCode v2 silently corrupts malformed JSON instead of failing.
        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = StrictJsonConfig.Read(configPath, ValidateShape);
        var entry = new JsonObject { ["type"] = "local", ["command"] = new JsonArray(ServerName) };

        if (GetServers(config?.Root) is { } servers && JsonNode.DeepEquals(servers[ServerName], entry))
        {
            return;
        }

        var openCodePath = FindOpenCode();
        var staged = StageCliRegister(openCodePath, config?.Bytes, configPath);

        if (GetServers(staged.Root) is not { } stagedServers || !JsonNode.DeepEquals(stagedServers[ServerName], entry))
        {
            throw new InstallerException("`opencode mcp add` exited 0 but did not register contextguru as expected.");
        }

        StrictJsonConfig.Write(configPath, staged.Root, config?.Bytes, BeforeConfigWrite);
    }

    public void Unregister(AgentTarget target)
    {
        var configDir = Path.GetDirectoryName(target.ConfigPath)!;
        RejectUnsupportedJsonc(configDir);

        var configPath = AtomicFileWriter.ResolveLink(target.ConfigPath);
        var config = StrictJsonConfig.Read(configPath, ValidateShape);

        if (config is not null && GetServers(config.Root) is { } servers && servers.Remove(ServerName))
        {
            StrictJsonConfig.Write(configPath, config.Root, config.Bytes, BeforeConfigWrite);
        }
    }

    // Runs `opencode mcp add --global` against a throwaway copy so concurrent edits, malformed output, ACLs and symlinks are guarded by StrictJsonConfig.Write.
    static StrictJsonConfig.ConfigFile StageCliRegister(string openCodePath, byte[]? originalBytes, string realConfigPath)
    {
        var tempRoot = Directory.CreateTempSubdirectory("cg-opencode-").FullName;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var info = new DirectoryInfo(tempRoot);
                var security = info.GetAccessControl();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(
                    WindowsIdentity.GetCurrent().User!,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                info.SetAccessControl(security);
            }

            var stagingXdg = Directory.CreateDirectory(Path.Combine(tempRoot, "xdg")).FullName;
            var stagingConfigDir = Directory.CreateDirectory(Path.Combine(stagingXdg, "opencode")).FullName;
            var stagingCwd = Directory.CreateDirectory(Path.Combine(tempRoot, "cwd")).FullName;
            var stagingConfigPath = Path.Combine(stagingConfigDir, "opencode.json");

            if (originalBytes is not null)
            {
                File.WriteAllBytes(stagingConfigPath, originalBytes);
            }

            AgentCli.RunCheckedIn(Cli, openCodePath, stagingXdg, stagingCwd, "mcp", "add", ServerName, "--global", "--", ServerName);

            return StrictJsonConfig.Read(stagingConfigPath, ValidateShape)
                ?? throw new InstallerException($"opencode mcp add did not write {realConfigPath}.");
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup so a locked file never masks the real installer result.
            }
        }
    }

    string FindOpenCode() => AgentCli.Find(Cli, OpenCodeSearchPath ?? Environment.GetEnvironmentVariable("PATH"));

    static void RejectUnsupportedJsonc(string configDir)
    {
        var jsoncPath = Path.Combine(configDir, "opencode.jsonc");
        if (Path.Exists(jsoncPath))
        {
            throw new InstallerException($"Found {jsoncPath}, which is not supported because it may contain JSONC comments. Nothing was changed.");
        }
    }

    static void ValidateShape(JsonObject root, string path)
    {
        if (root.TryGetPropertyValue("mcp", out var mcp))
        {
            if (mcp is not JsonObject mcpObj)
            {
                throw new InstallerException($"mcp in {path} is not a JSON object. Nothing was changed.");
            }
            if (mcpObj.TryGetPropertyValue("servers", out var servers) && servers is not JsonObject)
            {
                throw new InstallerException($"mcp.servers in {path} is not a JSON object. Nothing was changed.");
            }
        }
    }

    static JsonObject? GetServers(JsonObject? root) => (root?["mcp"] as JsonObject)?["servers"] as JsonObject;
}
