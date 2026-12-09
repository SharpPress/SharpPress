using System.Text.Json;

namespace SharpPress.Pages
{
    public sealed class ScreenOptionsStore : IScreenOptionsStore
    {
        private readonly string _path;
        private readonly object _gate = new();

        public ScreenOptionsStore() : this(Path.Combine(AppContext.BaseDirectory, "data", "screen-options.json"))
        {
        }

        public ScreenOptionsStore(string path)
        {
            _path = path;
        }

        private static string Key(string user, string screen) => $"{user.ToLowerInvariant()}|{screen.ToLowerInvariant()}";

        public ScreenOptions Get(string? user, string screen)
        {
            if (string.IsNullOrEmpty(user))
                return ScreenOptions.Default;
            lock (_gate)
                return Read().TryGetValue(Key(user, screen), out var options) ? options : ScreenOptions.Default;
        }

        public ScreenOptions Set(string user, string screen, int perPage, IEnumerable<string> hidden)
        {
            var options = new ScreenOptions(Math.Clamp(perPage, 1, ListTable.MaxPerPage), hidden.Where(column => !string.IsNullOrWhiteSpace(column)).Select(column => column.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList());
            lock (_gate)
            {
                var all = Read();
                all[Key(user, screen)] = options;
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
            }
            return options;
        }

        private Dictionary<string, ScreenOptions> Read()
        {
            var empty = new Dictionary<string, ScreenOptions>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(_path))
                return empty;
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, ScreenOptions>>(File.ReadAllText(_path)) is { } stored
                    ? new Dictionary<string, ScreenOptions>(stored, StringComparer.OrdinalIgnoreCase)
                    : empty;
            }
            catch (JsonException)
            {
                return empty;
            }
        }
    }
}
