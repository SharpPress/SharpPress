using System.Text.Json;
using SharpPress.Themes;

namespace SharpPress.Services.Themes
{
    public sealed class InstalledTheme
    {
        public required string Id { get; init; }
        public required string Directory { get; init; }
        public ThemeManifest? Manifest { get; init; }
        public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
        public bool IsValid => Manifest != null && Errors.Count == 0;
        public bool IsBuiltIn => Id == ThemeManager.DefaultThemeId;
        public string Name => Manifest?.Name ?? Id;
    }

    public class ThemeManager
    {
        public const string DefaultThemeId = "default";
        private const string StateFileName = "theme-state.json";

        private readonly object _gate = new();
        private readonly System.Version _hostVersion;
        private Dictionary<string, InstalledTheme> _themes = new(StringComparer.OrdinalIgnoreCase);
        private string _activeId = DefaultThemeId;

        public ThemeManager() : this(Path.Combine(AppContext.BaseDirectory, "themes"), ThemeManifestReader.AppVersionNumber())
        {
        }

        public ThemeManager(string root, System.Version hostVersion)
        {
            Root = root;
            _hostVersion = hostVersion;
            Directory.CreateDirectory(Root);
            Reload();
        }

        public string Root { get; }

        public event Action? Changed;

        private FileSystemWatcher? _watcher;
        private Timer? _debounce;

        public void StartWatching()
        {
            if (_watcher != null)
                return;

            _debounce = new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
            _watcher = new FileSystemWatcher(Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Deleted += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.EnableRaisingEvents = true;
        }

        public static bool IsWatchedPath(string root, string fullPath)
        {
            var relative = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
            return !relative.StartsWith("..") && !relative.Split('/').Any(part => part.StartsWith('.'));
        }

        private void OnFileEvent(object sender, FileSystemEventArgs args)
        {
            if (IsWatchedPath(Root, args.FullPath))
                _debounce?.Change(400, Timeout.Infinite);
        }

        public string ActiveId
        {
            get { lock (_gate) return _activeId; }
        }

        public IReadOnlyList<InstalledTheme> Themes
        {
            get { lock (_gate) return _themes.Values.OrderBy(theme => theme.IsBuiltIn ? 0 : 1).ThenBy(theme => theme.Name).ToList(); }
        }

        public InstalledTheme? Find(string? id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            lock (_gate)
                return _themes.TryGetValue(id, out var theme) ? theme : null;
        }

        public Func<string, string?> PluginVersion { get; set; } = _ => null;

        public IReadOnlyList<SharpPress.Services.PluginRequirement> RequirementsOf(InstalledTheme theme)
            => SharpPress.Services.PluginDependencies.FromMap(theme.Manifest?.Requires, theme.Manifest?.Suggests);

        public IReadOnlyList<SharpPress.Services.UnmetRequirement> UnmetFor(string themeId)
            => Chain(themeId).SelectMany(theme => SharpPress.Services.PluginDependencies.Unmet(RequirementsOf(theme), PluginVersion)).ToList();

        public InstalledTheme Active
        {
            get
            {
                var active = Find(ActiveId);
                if (active is { IsValid: true } && UnmetFor(active.Id).Count == 0)
                    return active;

                return Find(DefaultThemeId) ?? throw new InvalidOperationException("The default theme is missing.");
            }
        }

        public void Reload()
        {
            var themes = new Dictionary<string, InstalledTheme>(StringComparer.OrdinalIgnoreCase);
            foreach (var directory in Directory.EnumerateDirectories(Root))
            {
                var name = Path.GetFileName(directory);
                if (name.StartsWith('.'))
                    continue;

                var theme = Load(directory, _hostVersion);
                themes[theme.Id] = theme;
            }

            var active = ReadActiveId();
            lock (_gate)
            {
                _themes = themes;
                _activeId = active;
            }

            Changed?.Invoke();
        }

        public static InstalledTheme Load(string directory, System.Version hostVersion)
        {
            var folderName = Path.GetFileName(directory);
            var path = Path.Combine(directory, ThemeManifestReader.FileName);
            if (!File.Exists(path))
                return new InstalledTheme { Id = folderName, Directory = directory, Errors = new[] { $"{ThemeManifestReader.FileName} is missing." } };

            var result = ThemeManifestReader.Parse(File.ReadAllText(path), hostVersion);
            var errors = result.Errors.ToList();
            if (result.Manifest != null && !string.Equals(result.Manifest.Id, folderName, StringComparison.OrdinalIgnoreCase))
                errors.Add($"The folder name '{folderName}' must match the theme id '{result.Manifest.Id}'.");

            return new InstalledTheme { Id = folderName, Directory = directory, Manifest = result.Manifest, Errors = errors };
        }

        public IReadOnlyList<InstalledTheme> Chain(string? id = null)
        {
            var chain = new List<InstalledTheme>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var current = id != null ? Find(id) ?? Active : Active;

            while (current is { IsValid: true } && seen.Add(current.Id))
            {
                chain.Add(current);
                current = Find(current.Manifest!.Parent);
            }

            if (!seen.Contains(DefaultThemeId) && Find(DefaultThemeId) is { } fallback)
                chain.Add(fallback);

            return chain;
        }

        public IReadOnlyList<string> ProblemsFor(string id)
        {
            var theme = Find(id);
            if (theme == null)
                return new[] { $"Theme '{id}' is not installed." };

            var problems = theme.Errors.ToList();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { theme.Id };
            var parentId = theme.Manifest?.Parent;
            while (parentId != null)
            {
                if (!seen.Add(parentId))
                {
                    problems.Add("The parent themes form a loop.");
                    break;
                }

                var parent = Find(parentId);
                if (parent == null)
                {
                    problems.Add($"Parent theme '{parentId}' is not installed.");
                    break;
                }

                if (!parent.IsValid)
                {
                    problems.Add($"Parent theme '{parentId}' has errors.");
                    break;
                }

                parentId = parent.Manifest!.Parent;
            }

            if (problems.Count == 0)
            {
                foreach (var unmet in UnmetFor(theme.Id))
                {
                    problems.Add(unmet.InstalledVersion == null
                        ? $"Needs the plugin {unmet.Requirement.Describe()}, which is not installed or turned on."
                        : $"Needs the plugin {unmet.Requirement.Describe()}, but version {unmet.InstalledVersion} is running.");
                }
            }

            return problems;
        }

        public void Activate(string id)
        {
            var problems = ProblemsFor(id);
            if (problems.Count > 0)
                throw new InvalidOperationException(string.Join(" ", problems));

            var theme = Find(id)!;
            lock (_gate)
                _activeId = theme.Id;

            WriteActiveId(theme.Id);
            Changed?.Invoke();
        }

        public ThemeSetting? FindSetting(string key)
            => Chain().Select(theme => theme.Manifest!.Settings.FirstOrDefault(setting => setting.Key == key)).FirstOrDefault(setting => setting != null);

        public IReadOnlyList<string> LayoutsFor(string? id = null)
            => Chain(id).SelectMany(theme => theme.Manifest!.Layouts).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        public static string LayoutLabel(string layout)
        {
            var words = layout.Replace('-', ' ').Replace('_', ' ').Trim();
            return words.Length == 0 ? layout : char.ToUpperInvariant(words[0]) + words[1..];
        }

        public IReadOnlyList<ThemeSetting> SettingsFor(string? id = null)
        {
            var merged = new List<ThemeSetting>();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var theme in Chain(id))
            {
                foreach (var setting in theme.Manifest!.Settings)
                {
                    if (keys.Add(setting.Key))
                        merged.Add(setting);
                }
            }

            return merged;
        }

        private string StatePath => Path.Combine(Root, ".data", StateFileName);

        private string ReadActiveId()
        {
            try
            {
                if (File.Exists(StatePath))
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(StatePath));
                    if (document.RootElement.TryGetProperty("active", out var active) && active.GetString() is { } id && ThemeManifestReader.IsValidId(id))
                        return id;
                }
            }
            catch (JsonException)
            {
                return DefaultThemeId;
            }

            return DefaultThemeId;
        }

        private void WriteActiveId(string id)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(new { active = id }));
        }
    }
}
