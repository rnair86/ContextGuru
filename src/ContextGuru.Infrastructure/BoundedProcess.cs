using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ContextGuru.Infrastructure;

/// <summary>Result of a bounded child process invocation.</summary>
internal readonly record struct ProcessOutput(int ExitCode, string Stdout, string Stderr);

/// <summary>Thrown when a bounded child process exceeds its stdout or stderr character limit.</summary>
internal sealed class OutputLimitExceededException(string message, bool isStdout, string partialOutput) : IOException(message)
{
    internal bool IsStdout { get; } = isStdout;
    internal string PartialOutput { get; } = partialOutput;
}

/// <summary>Bounded executable lookup and process execution shared by Infrastructure callers.</summary>
internal static class BoundedProcess
{
    /// <summary>Finds an executable only inside fully qualified PATH entries, so one in the current folder is never run.</summary>
    internal static string? TryFind(string command, IReadOnlyList<string> windowsFileNames, string? searchPath)
    {
        IReadOnlyList<string> names = OperatingSystem.IsWindows() ? windowsFileNames : [command];
        var folders = (searchPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in folders.Where(Path.IsPathFullyQualified))
        {
            foreach (var name in names)
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }
        return null;
    }

    /// <summary>Runs a process with stdin closed, bounded stdout/stderr reads, and a hard timeout that kills the process tree.</summary>
    internal static ProcessOutput Run(
        string commandName,
        string executablePath,
        string workingDirectory,
        TimeSpan timeout,
        int maxOutputChars,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string>? environment = null,
        IReadOnlyList<string>? removeEnvironment = null,
        Encoding? standardOutputEncoding = null,
        Action<string>? onStartError = null,
        Action? onTimeout = null,
        Action<int>? onOutputLimitExceeded = null)
    {
        var info = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
        };
        if (standardOutputEncoding is not null)
        {
            info.StandardOutputEncoding = standardOutputEncoding;
            info.StandardErrorEncoding = standardOutputEncoding;
        }
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        if (removeEnvironment is not null)
        {
            foreach (var name in removeEnvironment)
            {
                info.Environment.Remove(name);
            }
        }
        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                info.Environment[key] = value;
            }
        }

        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (Win32Exception e)
        {
            onStartError?.Invoke(e.Message);
            throw;
        }

        using (process)
        {
            process.StandardInput.Close();
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                var stdout = ReadBoundedAsync(commandName, process.StandardOutput, maxOutputChars, isStdout: true, onOutputLimitExceeded, cts.Token);
                var stderr = ReadBoundedAsync(commandName, process.StandardError, maxOutputChars, isStdout: false, onOutputLimitExceeded, cts.Token);
                var waitTask = process.WaitForExitAsync(cts.Token);
                var pending = new List<Task> { waitTask, stdout, stderr };
                while (pending.Count > 0)
                {
                    var finished = Task.WhenAny(pending).GetAwaiter().GetResult();
                    if (finished.IsFaulted || finished.IsCanceled)
                    {
                        finished.GetAwaiter().GetResult();
                    }
                    pending.Remove(finished);
                }
                return new ProcessOutput(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
            }
            catch (OperationCanceledException)
            {
                TryKillTree(process);
                onTimeout?.Invoke();
                throw;
            }
            catch
            {
                TryKillTree(process);
                throw;
            }
        }
    }

    static async Task<string> ReadBoundedAsync(
        string commandName,
        StreamReader reader,
        int maxOutputChars,
        bool isStdout,
        Action<int>? onOutputLimitExceeded,
        CancellationToken ct)
    {
        var buffer = new char[4096];
        var result = new StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return result.ToString();
            }
            if (result.Length + read > maxOutputChars)
            {
                var remaining = maxOutputChars - result.Length;
                if (remaining > 0)
                {
                    result.Append(buffer, 0, remaining);
                }
                onOutputLimitExceeded?.Invoke(maxOutputChars);
                throw new OutputLimitExceededException(
                    $"{commandName} produced more than {maxOutputChars} characters of output.",
                    isStdout,
                    result.ToString());
            }
            result.Append(buffer, 0, read);
        }
    }

    static void TryKillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Process already exited while redirected streams stayed open or before termination.
        }
    }
}
