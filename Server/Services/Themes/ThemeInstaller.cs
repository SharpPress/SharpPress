using System.IO.Compression;
using SharpPress.Plugins;

namespace SharpPress.Services.Themes
{
    public sealed class ThemeInstallResult
    {
        public string? ThemeId { get; init; }
        public List<string> Errors { get; } = new();
        public bool Succeeded => Errors.Count == 0 && ThemeId != null;
    }

    public class ThemeInstaller
    {
        public const long MaxPackageBytes = 50L * 1024 * 1024;
        public const long MaxExtractedBytes = 200L * 1024 * 1024;
        public const int MaxEntries = 2000;

        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".json", ".cshtml", ".css", ".js", ".map", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".ico",
            ".woff", ".woff2", ".ttf", ".otf", ".txt", ".md"
        };

        private readonly ThemeManager _themes;
        private readonly ThemeRenderer _renderer;

        public ThemeInstaller(ThemeManager themes, ThemeRenderer renderer)
        {
            _themes = themes;
            _renderer = renderer;
        }

        public static ThemeView SampleView() => new()
        {
            Title = "Preview",
            Description = "Sample page",
            Body = "<p>Sample</p>",
            Posts = new[]
            {
                new ThemePost { Title = "Sample post", Url = "/blog/sample", Excerpt = "Sample excerpt", Content = "<p>Sample</p>", PublishedAt = DateTime.UtcNow, Author = "admin" }
            },
            Post = new ThemePost { Title = "Sample post", Url = "/blog/sample", Excerpt = "Sample excerpt", Content = "<p>Sample</p>", PublishedAt = DateTime.UtcNow, Author = "admin" }
        };

        public async Task<IReadOnlyList<string>> CheckAsync(string themeId)
        {
            var problems = _themes.ProblemsFor(themeId).ToList();
            if (problems.Count > 0)
                return problems;

            return await _renderer.TestRenderAsync(themeId, SampleView());
        }

        public async Task<IReadOnlyList<string>> ActivateAsync(string themeId)
        {
            var problems = await CheckAsync(themeId);
            if (problems.Count == 0)
                _themes.Activate(themeId);

            return problems;
        }

        public async Task<ThemeInstallResult> InstallAsync(Stream package)
        {
            var result = new ThemeInstallResult();
            var staging = Path.Combine(_themes.Root, ".staging-" + Guid.NewGuid().ToString("N"));
            string? backup = null;
            string? target = null;

            try
            {
                var extracted = Extract(package, staging, result.Errors);
                if (extracted == null)
                    return result;

                var manifest = ThemeManifestReader.ReadFile(Path.Combine(extracted, ThemeManifestReader.FileName));
                if (!manifest.IsValid)
                {
                    result.Errors.AddRange(manifest.Errors);
                    return result;
                }

                var id = manifest.Manifest!.Id;
                if (id == ThemeManager.DefaultThemeId)
                {
                    result.Errors.Add("The built-in default theme cannot be replaced. Give your theme another id.");
                    return result;
                }

                target = Path.Combine(_themes.Root, id);
                if (Directory.Exists(target))
                {
                    backup = Path.Combine(_themes.Root, ".backup-" + id + "-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(target, backup);
                }

                Directory.Move(extracted, target);
                _themes.Reload();

                var problems = await CheckAsync(id);
                if (problems.Count > 0)
                {
                    result.Errors.AddRange(problems);
                    Directory.Delete(target, true);
                    if (backup != null)
                    {
                        Directory.Move(backup, target);
                        backup = null;
                    }

                    _themes.Reload();
                    return result;
                }

                return new ThemeInstallResult { ThemeId = id };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Errors.Add($"The theme could not be installed: {ex.Message}");
                if (backup != null && target != null && !Directory.Exists(target))
                    Directory.Move(backup, target);
                _themes.Reload();
                return result;
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
                if (backup != null && Directory.Exists(backup))
                    Directory.Delete(backup, true);
            }
        }

        private static string? Extract(Stream package, string staging, List<string> errors)
        {
            using var archive = new ZipArchive(package, ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries)
            {
                errors.Add($"The package has more than {MaxEntries} files.");
                return null;
            }

            var files = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
            var prefix = CommonFolder(files.Select(entry => entry.FullName.Replace('\\', '/')).ToList());
            long total = 0;

            Directory.CreateDirectory(staging);
            foreach (var entry in files)
            {
                var relative = entry.FullName.Replace('\\', '/')[prefix.Length..];
                var parts = relative.Split('/');
                if (parts.Any(part => part == "..") || relative.StartsWith('/') || relative.Contains(':'))
                {
                    errors.Add($"'{entry.FullName}' points outside the theme folder.");
                    return null;
                }

                if (parts.Any(part => part.StartsWith('.')))
                    continue;

                if (!AllowedExtensions.Contains(Path.GetExtension(relative)))
                {
                    errors.Add($"'{relative}' has a file type that themes cannot contain.");
                    return null;
                }

                total += entry.Length;
                if (total > MaxExtractedBytes)
                {
                    errors.Add("The package is too large once unpacked.");
                    return null;
                }

                var destination = Path.GetFullPath(Path.Combine(staging, relative));
                if (!PluginPaths.IsInside(staging, destination))
                {
                    errors.Add($"'{entry.FullName}' points outside the theme folder.");
                    return null;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, true);
            }

            if (!File.Exists(Path.Combine(staging, ThemeManifestReader.FileName)))
            {
                errors.Add($"The package has no {ThemeManifestReader.FileName} at its top level.");
                return null;
            }

            return staging;
        }

        private static string CommonFolder(IReadOnlyList<string> paths)
        {
            if (paths.Count == 0 || paths.Any(path => !path.Contains('/')))
                return string.Empty;

            var first = paths[0][..(paths[0].IndexOf('/') + 1)];
            return paths.All(path => path.StartsWith(first, StringComparison.Ordinal)) && !paths.Contains(ThemeManifestReader.FileName) ? first : string.Empty;
        }

        public IReadOnlyList<string> Delete(string themeId)
        {
            var theme = _themes.Find(themeId);
            if (theme == null)
                return new[] { "That theme is not installed." };
            if (theme.IsBuiltIn)
                return new[] { "The built-in default theme cannot be deleted." };
            if (string.Equals(_themes.ActiveId, theme.Id, StringComparison.OrdinalIgnoreCase))
                return new[] { "Activate another theme before deleting this one." };
            if (_themes.Themes.Any(other => string.Equals(other.Manifest?.Parent, theme.Id, StringComparison.OrdinalIgnoreCase)))
                return new[] { "Another installed theme uses this one as its parent." };

            Directory.Delete(theme.Directory, true);
            _themes.Reload();
            return Array.Empty<string>();
        }
    }
}
