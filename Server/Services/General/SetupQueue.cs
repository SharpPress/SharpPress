using Newtonsoft.Json;
using SharpPress.Plugins;
using SharpPress.Services.Themes;

namespace SharpPress.Services
{
    public sealed record SetupStep(string Kind, string Id)
    {
        public const string Plugin = "plugin";
        public const string Theme = "theme";
        public const string Page = "page";

        public static SetupStep ForPage(string plugin, string key) => new(Page, plugin + "/" + key);

        public (string Plugin, string Key) PageParts
        {
            get
            {
                var cut = Id.IndexOf('/');
                return cut < 0 ? (Id, string.Empty) : (Id[..cut], Id[(cut + 1)..]);
            }
        }
    }

    public class SetupQueue
    {
        private readonly object _lock = new();
        private readonly string _path;
        private readonly PluginSettingsStore _plugins;
        private readonly ThemeManager _themes;
        private List<SetupStep> _steps;

        public SetupQueue(PluginSettingsStore plugins, ThemeManager themes)
            : this(plugins, themes, Path.Combine(PluginPaths.DataRoot, "setup-queue.json"))
        {
        }

        public SetupQueue(PluginSettingsStore plugins, ThemeManager themes, string path)
        {
            _plugins = plugins;
            _themes = themes;
            _path = path;
            _steps = Load();
        }

        public IReadOnlyList<SetupStep> Steps
        {
            get
            {
                lock (_lock)
                    return _steps.Where(HasFields).ToList();
            }
        }

        public SetupStep? Current => Steps.FirstOrDefault();

        public bool HasFields(SetupStep step) => step.Kind switch
        {
            SetupStep.Plugin => _plugins.FindSection(step.Id)?.SetupProperties.Count > 0,
            SetupStep.Theme => ThemeFields(step.Id).Count > 0,
            SetupStep.Page => FindPage(step) != null,
            _ => false
        };

        public ISetupPage? FindPage(SetupStep step)
        {
            if (step.Kind != SetupStep.Page)
                return null;
            var (plugin, key) = step.PageParts;
            return _plugins.FindPage(plugin, key);
        }

        public IReadOnlyList<SharpPress.Themes.ThemeSetting> ThemeFields(string themeId)
        {
            var setup = _themes.Find(themeId)?.Manifest?.Setup ?? new List<string>();
            return _themes.SettingsFor(themeId).Where(setting => setup.Contains(setting.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        public bool AddPlugin(string name)
        {
            var added = Add(new SetupStep(SetupStep.Plugin, name));
            foreach (var page in _plugins.PagesOf(name).Where(page => page.Needed))
                added |= Add(SetupStep.ForPage(name, page.Key));
            return added;
        }

        public bool AddTheme(string id) => Add(new SetupStep(SetupStep.Theme, id));

        public bool Add(SetupStep step)
        {
            if (!HasFields(step))
                return false;

            lock (_lock)
            {
                if (!_steps.Contains(step))
                    _steps.Add(step);
                Save();
            }

            return true;
        }

        public void Complete(SetupStep step)
        {
            lock (_lock)
            {
                _steps.Remove(step);
                Save();
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _steps.Clear();
                Save();
            }
        }

        private List<SetupStep> Load()
        {
            try
            {
                return File.Exists(_path) ? JsonConvert.DeserializeObject<List<SetupStep>>(File.ReadAllText(_path)) ?? new() : new();
            }
            catch (JsonException)
            {
                return new();
            }
        }

        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonConvert.SerializeObject(_steps, Formatting.Indented));
        }
    }
}
