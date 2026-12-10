using System.Text.Json;

namespace SharpPress.Services.General
{
    public sealed record AutoUpdateToggle(string Url, bool On);

    public sealed class AutoUpdates
    {
        public const string OptionName = "auto-updates";
        public const string Plugins = "plugins";
        public const string Themes = "themes";

        private sealed class Lists
        {
            public List<string> Plugins { get; set; } = new();
            public List<string> Themes { get; set; } = new();
        }

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly ISiteOptionStore _options;

        public AutoUpdates(ISiteOptionStore options)
        {
            _options = options;
        }

        public static AutoUpdateToggle ToggleFor(string parameter, string name, bool on)
            => new($"?handler=AutoUpdate&{parameter}={Uri.EscapeDataString(name)}&on={(on ? "false" : "true")}", on);

        public async Task<bool> IsOnAsync(string kind, string name)
            => (await ListAsync(kind)).Contains(name, StringComparer.OrdinalIgnoreCase);

        public async Task<IReadOnlyList<string>> ListAsync(string kind)
        {
            if (!_options.IsAvailable)
            {
                Select(new Lists(), kind);
                return Array.Empty<string>();
            }

            return Select(await ReadAsync(), kind).ToList();
        }

        public async Task SetAsync(string kind, string name, bool on)
        {
            var lists = await ReadAsync();
            var names = Select(lists, kind);
            names.RemoveAll(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
            if (on)
                names.Add(name);
            await _options.SetAsync(OptionName, JsonSerializer.Serialize(lists, Json));
        }

        public async Task RunAsync(
            Func<Task<IReadOnlyCollection<string>>> pluginUpdates,
            Func<string, Task<bool>> updatePlugin,
            Func<Task<IReadOnlyCollection<string>>> themeUpdates,
            Func<string, Task<bool>> updateTheme,
            Action<string> log)
        {
            await RunKindAsync(Plugins, pluginUpdates, updatePlugin, log);
            await RunKindAsync(Themes, themeUpdates, updateTheme, log);
        }

        private async Task RunKindAsync(string kind, Func<Task<IReadOnlyCollection<string>>> available, Func<string, Task<bool>> update, Action<string> log)
        {
            IReadOnlyCollection<string> offered;
            try
            {
                offered = await available();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log($"Auto-update check for {kind} failed: {ex.Message}");
                return;
            }

            foreach (var name in await ListAsync(kind))
            {
                if (!offered.Contains(name, StringComparer.OrdinalIgnoreCase))
                    continue;

                try
                {
                    var ok = await update(name);
                    log(ok ? $"Auto-updated {kind} {name}." : $"Auto-update of {kind} {name} did not finish.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log($"Auto-update of {kind} {name} failed: {ex.Message}");
                }
            }
        }

        private async Task<Lists> ReadAsync()
        {
            var raw = await _options.GetAsync(OptionName);
            if (string.IsNullOrWhiteSpace(raw))
                return new Lists();

            try
            {
                return JsonSerializer.Deserialize<Lists>(raw, Json) ?? new Lists();
            }
            catch (JsonException)
            {
                return new Lists();
            }
        }

        private static List<string> Select(Lists lists, string kind) => kind switch
        {
            Plugins => lists.Plugins,
            Themes => lists.Themes,
            _ => throw new ArgumentException($"Unknown auto-update kind '{kind}'.", nameof(kind))
        };
    }
}
