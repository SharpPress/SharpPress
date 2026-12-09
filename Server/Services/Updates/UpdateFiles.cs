using System.IO.Compression;
using System.Text.Json;

namespace SharpPress.Services.Updates
{
    public sealed class PendingUpdate
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Backup { get; set; } = string.Empty;
        public List<string> Replaced { get; set; } = new();
        public List<string> Added { get; set; } = new();
        public int Failures { get; set; }
    }

    public sealed class FailedUpdate
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public DateTime At { get; set; }
    }

    public static class UpdateFiles
    {
        public const int RestartExitCode = 75;

        private static readonly string[] KeptFiles = { "config.json" };
        private static readonly string[] KeptFolders = { "plugins", "media", "data", "public_html", "logs", "modules" };
        private static readonly string[] ShippedThemes = { "default" };

        public static string Folder(string baseDir) => Path.Combine(baseDir, "data", "update");
        public static string PendingPath(string baseDir) => Path.Combine(Folder(baseDir), "pending.json");
        public static string StartedPath(string baseDir) => Path.Combine(Folder(baseDir), "started.json");
        public static string FailedPath(string baseDir) => Path.Combine(Folder(baseDir), "failed.json");

        public static string? SafeRelative(string entry)
        {
            var path = entry.Replace('\\', '/');
            if (path.Length == 0 || path.EndsWith('/') || path.StartsWith('/') || path.Contains(':'))
                return null;

            var parts = path.Split('/');
            if (parts.Any(part => part.Length == 0 || part == "." || part == ".."))
                return null;

            return string.Join('/', parts);
        }

        public static bool IsKept(string relative)
        {
            var parts = relative.Replace('\\', '/').Split('/');
            if (parts.Length == 1)
                return KeptFiles.Contains(parts[0], StringComparer.OrdinalIgnoreCase);

            if (KeptFolders.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
                return true;

            return parts[0].Equals("themes", StringComparison.OrdinalIgnoreCase)
                && !ShippedThemes.Contains(parts[1], StringComparer.OrdinalIgnoreCase);
        }

        public static IReadOnlyList<string> Extract(string zipPath, string staging)
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);

            var root = Path.GetFullPath(staging);
            if (!root.EndsWith(Path.DirectorySeparatorChar))
                root += Path.DirectorySeparatorChar;

            var files = new List<string>();
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    continue;

                var relative = SafeRelative(entry.FullName) ?? throw new InvalidDataException(entry.FullName);
                if (IsKept(relative))
                    continue;

                var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
                files.Add(relative);
            }

            return files;
        }

        public static PendingUpdate Apply(string staging, IReadOnlyList<string> files, string baseDir, string backup, string from, string to)
        {
            if (Directory.Exists(backup))
                Directory.Delete(backup, true);
            Directory.CreateDirectory(backup);

            var pending = new PendingUpdate { From = from, To = to, Backup = backup };
            try
            {
                foreach (var relative in files)
                {
                    var local = relative.Replace('/', Path.DirectorySeparatorChar);
                    var target = Path.Combine(baseDir, local);
                    if (File.Exists(target))
                    {
                        var saved = Path.Combine(backup, local);
                        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                        File.Move(target, saved, true);
                        pending.Replaced.Add(relative);
                    }
                    else
                    {
                        pending.Added.Add(relative);
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(Path.Combine(staging, local), target, true);
                }
            }
            catch
            {
                Restore(pending, baseDir);
                throw;
            }

            return pending;
        }

        public static void Restore(PendingUpdate pending, string baseDir)
        {
            foreach (var relative in pending.Added)
            {
                var target = Path.Combine(baseDir, relative.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(target))
                    File.Delete(target);
            }

            foreach (var relative in pending.Replaced)
            {
                var local = relative.Replace('/', Path.DirectorySeparatorChar);
                var saved = Path.Combine(pending.Backup, local);
                if (!File.Exists(saved))
                    continue;
                var target = Path.Combine(baseDir, local);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(saved, target, true);
            }
        }

        public static T? Read<T>(string path) where T : class
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static void Write<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, true);
        }

        public static bool Delete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static bool CanWrite(string baseDir)
        {
            try
            {
                var probe = Path.Combine(baseDir, $".update-probe-{Guid.NewGuid():N}");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        public static void Finish(string baseDir)
        {
            var pending = Read<PendingUpdate>(PendingPath(baseDir));
            Delete(PendingPath(baseDir));
            Delete(StartedPath(baseDir));
            Delete(FailedPath(baseDir));
            var folder = Folder(baseDir);
            var staging = Path.Combine(folder, "staging");
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
                foreach (var zip in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.zip") : Array.Empty<string>())
                    File.Delete(zip);
                var backups = Path.Combine(folder, "backup");
                if (pending != null && Directory.Exists(backups))
                    foreach (var old in Directory.GetDirectories(backups).Where(dir => !string.Equals(Path.GetFullPath(dir), Path.GetFullPath(pending.Backup), StringComparison.OrdinalIgnoreCase)))
                        Directory.Delete(old, true);
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"Could not clean up after the update: {ex.Message}");
            }
        }

        public static void RollBack(string baseDir, DateTime now)
        {
            var pending = Read<PendingUpdate>(PendingPath(baseDir));
            if (pending == null)
                return;

            Restore(pending, baseDir);
            Write(FailedPath(baseDir), new FailedUpdate { From = pending.From, To = pending.To, At = now });
            Delete(PendingPath(baseDir));
            Delete(StartedPath(baseDir));
        }
    }
}
