using Newtonsoft.Json;
using SharpPress.Plugins;
using System.Text;

namespace SharpPress.Services
{
    public class PackageManager
    {
        private readonly Logger _logger;
        private readonly PluginManager _pluginManager;

        public PackageManager(Logger logger, PluginManager pluginManager)
        {
            _logger = logger;
            _pluginManager = pluginManager;
        }

        public async Task<PluginLoadResult> InstallPackage(Package package, string installedBy = "")
        {
            try
            {
                if (package == null || package.PluginDllData == null || package.PluginDllData.Length == 0 || string.IsNullOrWhiteSpace(package.Name))
                    return new PluginLoadResult(false, "Invalid package.");

                if (!PluginPaths.IsSafeName(package.Name))
                    return new PluginLoadResult(false, "Invalid package name.");

                var root = PluginPaths.EnsureRoot();
                var match = _pluginManager.PluginToAssemblyPath
                    .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p.Value).Equals(package.Name, StringComparison.OrdinalIgnoreCase));
                var existing = match.Value;

                var pluginFolder = existing != null
                    ? Path.GetDirectoryName(existing)!
                    : Path.Combine(root, package.Name);

                if (existing != null && package.FileDataList.Count > 0 && pluginFolder.TrimEnd(Path.DirectorySeparatorChar).Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    await _pluginManager.UnloadPluginAsync(match.Key);
                    File.Delete(existing);
                    existing = null;
                    pluginFolder = Path.Combine(root, package.Name);
                }

                if (!PluginPaths.IsInside(root, Path.Combine(pluginFolder, "x")))
                    return new PluginLoadResult(false, "Invalid package location.");

                Directory.CreateDirectory(pluginFolder);

                foreach (var file in package.FileDataList)
                {
                    var normalized = file.Key.Replace('\\', '/').TrimStart('/');
                    var destination = Path.GetFullPath(Path.Combine(pluginFolder, normalized));

                    if (string.IsNullOrWhiteSpace(normalized) || !PluginPaths.IsInside(pluginFolder, destination))
                        return new PluginLoadResult(false, $"Package contains an illegal path: {file.Key}");

                    var extension = Path.GetExtension(destination);
                    if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(destination).Equals(package.Name + ".dll", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    await File.WriteAllBytesAsync(destination, file.Value);
                }

                var targetDll = existing != null ? Path.GetFileName(existing) : package.Name + ".dll";

                if (existing == null)
                {
                    var target = Path.Combine(pluginFolder, targetDll);
                    if (!PluginPaths.IsInside(root, target))
                        return new PluginLoadResult(false, "Invalid package location.");
                }

                return await InstallIntoFolderAsync(pluginFolder, targetDll, package.PluginDllData, installedBy);
            }
            catch (Exception ex)
            {
                _logger.LogError($"Package install failed: {ex.Message}");
                return new PluginLoadResult(false, ex.Message);
            }
        }

        private async Task<PluginLoadResult> InstallIntoFolderAsync(string folder, string dllName, byte[] data, string installedBy)
        {
            var root = PluginPaths.Root.TrimEnd(Path.DirectorySeparatorChar);
            var isTopLevel = folder.TrimEnd(Path.DirectorySeparatorChar).Equals(root, StringComparison.OrdinalIgnoreCase);

            if (isTopLevel)
                return await _pluginManager.InstallPluginAsync(dllName, data, installedBy);

            var path = Path.Combine(folder, dllName);
            var temp = path + ".tmp";
            var previous = File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;

            await File.WriteAllBytesAsync(temp, data);
            File.Move(temp, path, overwrite: true);

            var result = await _pluginManager.LoadPluginFromFileAsync(path);

            if (!result.Success)
            {
                try
                {
                    if (previous != null) await File.WriteAllBytesAsync(path, previous);
                    else File.Delete(path);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"Could not roll back package file: {ex.Message}");
                }
            }

            return result;
        }

        public const int MaxEntries = 2000;
        public const long MaxExtractedBytes = 200L * 1024 * 1024;

        public async Task<PluginLoadResult> InstallAsync(string fileName, byte[] data, string installedBy = "")
        {
            var extension = Path.GetExtension(fileName);
            if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
                return await _pluginManager.InstallPluginAsync(fileName, data, installedBy);

            if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var package = FromZip(data, out var error);
                return package == null ? new PluginLoadResult(false, error!) : await InstallPackage(package, installedBy);
            }

            if (extension.Equals(".pkg", StringComparison.OrdinalIgnoreCase))
            {
                var package = await GetPackageFromByteArray(data);
                return package == null ? new PluginLoadResult(false, "core.admin.plugins.package.invalid") : await InstallPackage(package, installedBy);
            }

            return new PluginLoadResult(false, "core.admin.plugins.package.unsupported");
        }

        public static Package? FromZip(byte[] data, out string? error)
        {
            error = null;
            try
            {
                using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(data), System.IO.Compression.ZipArchiveMode.Read);
                if (archive.Entries.Count > MaxEntries)
                {
                    error = "core.admin.plugins.package.tooMany";
                    return null;
                }

                var entries = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
                var names = entries.Select(entry => entry.FullName.Replace('\\', '/')).ToList();
                var prefix = names.Count > 0 && names.All(name => name.Contains('/')) && names.All(name => name.StartsWith(names[0][..(names[0].IndexOf('/') + 1)], StringComparison.Ordinal))
                    ? names[0][..(names[0].IndexOf('/') + 1)]
                    : string.Empty;

                var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                foreach (var entry in entries)
                {
                    var relative = entry.FullName.Replace('\\', '/')[prefix.Length..];
                    var parts = relative.Split('/');
                    if (relative.StartsWith('/') || relative.Contains(':') || parts.Any(part => part == ".."))
                    {
                        error = "core.admin.plugins.package.badPath";
                        return null;
                    }

                    if (parts.Any(part => part.StartsWith('.')))
                        continue;

                    total += entry.Length;
                    if (total > MaxExtractedBytes)
                    {
                        error = "core.admin.plugins.package.tooLarge";
                        return null;
                    }

                    using var stream = entry.Open();
                    using var buffer = new MemoryStream();
                    stream.CopyTo(buffer);
                    files[relative] = buffer.ToArray();
                }

                var mains = files
                    .Where(file => !file.Key.Contains('/') && file.Key.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && PluginLoadContext.IsPluginAssembly(file.Value))
                    .ToList();
                if (mains.Count != 1)
                {
                    error = mains.Count == 0 ? "core.admin.plugins.package.noPlugin" : "core.admin.plugins.package.manyPlugins";
                    return null;
                }

                var main = mains[0];
                files.Remove(main.Key);
                return new Package { Name = Path.GetFileNameWithoutExtension(main.Key), PluginDllData = main.Value, FileDataList = files };
            }
            catch (InvalidDataException)
            {
                error = "core.admin.plugins.package.invalid";
                return null;
            }
        }

        public Task<Package?> GetPackageFromByteArray(byte[] data)
        {
            try
            {
                var json = Encoding.UTF8.GetString(data);
                if (string.IsNullOrWhiteSpace(json)) return Task.FromResult<Package?>(null);

                var package = JsonConvert.DeserializeObject<Package>(json);
                if (package == null || package.PluginDllData == null || package.Name == null) return Task.FromResult<Package?>(null);

                return Task.FromResult<Package?>(package);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex.Message);
                return Task.FromResult<Package?>(null);
            }
        }
    }

    public class Package
    {
        public string Name = "";
        public byte[] PluginDllData = [];
        public Dictionary<string, byte[]> FileDataList = new Dictionary<string, byte[]>();
    }
}
