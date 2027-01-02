using ContextGuru;
using ContextGuru.Core.Operations;
using ContextGuru.Core.Projects;
using ContextGuru.Core.Storage;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;
using ContextGuru.Install;
using ContextGuru.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

if (args is ["--doctor"])
{
    var doctorDbPath = Path.GetFullPath(SqliteContextStore.GetDatabasePath(Environment.GetEnvironmentVariable("CONTEXTGURU_DB")));
    return Doctor.Run(doctorDbPath, Directory.GetCurrentDirectory(), Console.Out);
}

if (args is ["doctor", ..])
{
    return Doctor.RunAgent(args, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Console.Out, Console.Error);
}

if (args is ["install" or "uninstall" or "agents", ..])
{
    return Installer.Run(args, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Console.Out, Console.Error);
}

if (args is ["handoffs", "--list"])
{
    // Stored summaries can hold any Unicode; emit it deterministically as UTF-8.
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    return await ContextLister.RunAsync(Console.Out, Console.Error);
}

if (args is ["handoffs", "--show"])
{
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    return await ContextShower.RunAsync(Console.Out, Console.Error, null);
}

if (args is ["handoffs", "--show", var showName])
{
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    return await ContextShower.RunAsync(Console.Out, Console.Error, showName);
}

if (args is ["handoffs", "--search", var searchQuery] && !string.IsNullOrWhiteSpace(searchQuery))
{
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    return await ContextSearcher.RunAsync(Console.Out, Console.Error, searchQuery);
}

if (args.Length > 0)
{
    Console.Error.WriteLine($"Usage: contextguru [--doctor | install|uninstall --agent {Installer.AgentChoices} | install --all [--dry-run] | doctor --agent {Installer.AgentChoices} | agents --list | handoffs --list | handoffs --show [name] | handoffs --search <query>]");
    return 2;
}

// A path that cannot be prepared must not stop the server: the failure surfaces through IStartupMigration.Completion.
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

// No default configuration sources: project settings and logging env overrides must not change the server.
var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { Args = args });
ConfigureLogging(builder, dbPath);
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<ContextTools>();
// Always registered so the tools can be built. With no usable path the store is never used: tools return the faulted migration first.
builder.Services.AddSingleton<IProjectResolver, FileSystemProjectResolver>();
builder.Services.AddSingleton<IGitRevisionReader, HandoffGit>();
builder.Services.AddSingleton<IContextStore>(new SqliteContextStore(dbPath ?? "", TimeProvider.System));
builder.Services.AddSingleton<IStartupMigration>(migration);
builder.Services.AddSingleton<ContextOperations>();

var host = builder.Build();
var logger = host.Services.GetRequiredService<ILogger<SqliteStartupMigration>>();
var migrationFailed = LoggerMessage.Define<string>(LogLevel.Error, 0, "Migration failed: {Message}");
// A failed migration (for example a newer schema) must not stop the server: tools report it.
_ = migration.Completion.ContinueWith(
    t => migrationFailed(logger, t.Exception!.GetBaseException().Message, null),
    TaskContinuationOptions.OnlyOnFaulted);
await host.RunAsync();
return 0;

// Console goes to stderr only: stdout carries the protocol. The file log sits next to the database, when there is one.
static void ConfigureLogging(HostApplicationBuilder builder, string? dbPath)
{
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
    if (dbPath is null)
    {
        return;
    }
    var logPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "logs", "contextguru-.log");
    var serilog = new LoggerConfiguration()
        .MinimumLevel.Information()
        .Enrich.WithProperty("ProcessId", Environment.ProcessId)
        .WriteTo.File(
            logPath,
            formatProvider: System.Globalization.CultureInfo.InvariantCulture,
            outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] [{ProcessId}] {Message:lj}{NewLine}{Exception}",
            rollingInterval: RollingInterval.Day,
            fileSizeLimitBytes: null,
            retainedFileCountLimit: 7,
            shared: true)
        .CreateLogger();
    builder.Logging.AddSerilog(serilog, dispose: true);
}
