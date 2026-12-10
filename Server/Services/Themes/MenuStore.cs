using System.Text.Json;

namespace SharpPress.Services.Themes
{
    public class MenuItem
    {
        public string Label { get; set; } = string.Empty;
        public string Url { get; set; } = "/";
        public List<MenuItem> Children { get; set; } = new();
    }

    public class ThemeMenuItem
    {
        public string Label { get; init; } = string.Empty;
        public string Url { get; init; } = "/";
        public bool IsCurrent { get; init; }
        public IReadOnlyList<ThemeMenuItem> Children { get; init; } = Array.Empty<ThemeMenuItem>();
    }

    public sealed record MenuRow(string Label, string Url, int Depth);

    public class MenuStore
    {
        public const int MaxItems = 100;
        public const int MaxDepth = 2;

        private readonly ThemeManager _themes;
        private readonly object _gate = new();
        private Dictionary<string, List<MenuItem>>? _menus;

        public MenuStore(ThemeManager themes)
        {
            _themes = themes;
        }

        private string FilePath => Path.Combine(_themes.Root, ".data", "menus.json");

        public IReadOnlyList<string> Locations(string? themeId = null)
        {
            var locations = _themes.Chain(themeId).SelectMany(theme => theme.Manifest!.Menus).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return locations.Count > 0 ? locations : new List<string> { "primary" };
        }

        public static bool IsSafeUrl(string url)
            => (url.StartsWith('/') && !url.StartsWith("//"))
               || url.StartsWith('#')
               || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("tel:", StringComparison.OrdinalIgnoreCase);

        public IReadOnlyList<MenuItem> Get(string location)
        {
            lock (_gate)
            {
                Load();
                return _menus!.TryGetValue(location, out var items) ? Clone(items) : new List<MenuItem>();
            }
        }

        public static int CountItems(IEnumerable<MenuItem> items)
            => items.Sum(item => 1 + CountItems(item.Children));

        public IReadOnlyList<SharpPress.Services.Localization.LocalizedText> Save(string location, IReadOnlyList<MenuRow> rows)
        {
            var errors = new List<SharpPress.Services.Localization.LocalizedText>();
            var items = new List<MenuItem>();
            var path = new List<MenuItem>();
            var previousDepth = -1;
            foreach (var row in rows.Take(MaxItems + 1))
            {
                var label = row.Label.Trim();
                var url = row.Url.Trim();
                if (label.Length == 0 && url.Length == 0)
                    continue;

                if (label.Length == 0 || label.Length > 100)
                {
                    errors.Add(new("core.admin.menus.needsName", new { url }));
                    continue;
                }
                if (!IsSafeUrl(url) || url.Length > 500)
                {
                    errors.Add(new("core.admin.menus.badUrl", new { label }));
                    continue;
                }

                var depth = Math.Min(Math.Clamp(row.Depth, 0, MaxDepth), previousDepth + 1);
                var item = new MenuItem { Label = label, Url = url };
                if (depth == 0)
                {
                    items.Add(item);
                    path.Clear();
                }
                else
                {
                    path[depth - 1].Children.Add(item);
                    path.RemoveRange(depth, path.Count - depth);
                }
                path.Add(item);
                previousDepth = depth;
            }

            if (rows.Count > MaxItems || CountItems(items) > MaxItems)
                errors.Add(new("core.admin.menus.tooMany", new { count = MaxItems }));

            if (errors.Count > 0)
                return errors;

            lock (_gate)
            {
                Load();
                _menus![location] = items;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(_menus, new JsonSerializerOptions { WriteIndented = true }));
            }

            return errors;
        }

        public IReadOnlyDictionary<string, IReadOnlyList<ThemeMenuItem>> ForView(string? themeId, string currentPath)
        {
            var result = new Dictionary<string, IReadOnlyList<ThemeMenuItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var location in Locations(themeId))
                result[location] = Get(location).Select(item => ToView(item, currentPath)).ToList();

            return result;
        }

        private static ThemeMenuItem ToView(MenuItem item, string currentPath)
            => new()
            {
                Label = item.Label,
                Url = item.Url,
                IsCurrent = string.Equals(item.Url.TrimEnd('/'), currentPath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase),
                Children = item.Children.Select(child => ToView(child, currentPath)).ToList()
            };

        private void Load()
        {
            if (_menus != null)
                return;

            _menus = new Dictionary<string, List<MenuItem>>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(FilePath))
                return;

            try
            {
                if (JsonSerializer.Deserialize<Dictionary<string, List<MenuItem>>>(File.ReadAllText(FilePath)) is { } stored)
                    _menus = new Dictionary<string, List<MenuItem>>(stored, StringComparer.OrdinalIgnoreCase);
            }
            catch (JsonException)
            {
                _menus = new Dictionary<string, List<MenuItem>>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static List<MenuItem> Clone(IEnumerable<MenuItem> items)
            => items.Select(item => new MenuItem { Label = item.Label, Url = item.Url, Children = Clone(item.Children) }).ToList();
    }
}
