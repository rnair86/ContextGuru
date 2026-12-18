using System.Text;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

internal static class AtomicFileWriter
{
    // A replace would swap the link itself and leave its target alone: work on the final target instead.
    public static string ResolveLink(string path) =>
        Path.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path : path;

    // Returns null when nothing exists at the path. A folder there is not "missing": reading it fails.
    public static byte[]? ReadBytes(string path) => Path.Exists(path) ? File.ReadAllBytes(path) : null;

    // path.bak, or .bak.1, .bak.2 and so on: the first name nothing exists at, so a backup is never overwritten.
    public static string FreeBackupName(string path)
    {
        var backup = path + ".bak";
        for (var i = 1; Path.Exists(backup); i++)
        {
            backup = $"{path}.bak.{i}";
        }
        return backup;
    }

    // Writes a temp file next to the target, then puts it in place. With a backup, one File.Replace call renames the old file to
    // the backup name and gives the new file the old file's permissions (the Windows ACL), so both keep them.
    // Without a backup the temp file is moved over the target and keeps the permissions it was created with: on Windows the
    // folder's inherited ones. On Unix the temp file is created with the old file's mode (it can only be stricter after the umask).
    public static void WriteAtomically(string path, string text, bool backup, Action? beforeReplace = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        var exists = File.Exists(path);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (exists && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = File.GetUnixFileMode(path);
        }
        try
        {
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
            // Chosen before the final check, so that only the replace follows it.
            var backupPath = exists && backup ? FreeBackupName(path) : null;
            // Runs with the temp file staged, immediately before the target is replaced or created.
            beforeReplace?.Invoke();
            if (!exists)
            {
                File.Move(temp, path);
            }
            else if (backupPath is not null)
            {
                try
                {
                    File.Replace(temp, path, backupPath);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Most failures leave the original in place. Rarely Windows has already renamed it to the backup name.
                    throw new InstallerException($"Could not replace {path}: {e.Message} The original is still at {path}, or at {backupPath} if it was already renamed.");
                }
            }
            else
            {
                File.Move(temp, path, overwrite: true);
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
