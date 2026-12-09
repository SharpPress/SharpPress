using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using SharpPress.Helpers;
using SharpPress.Models;
using SharpPress.Services.Localization;

namespace SharpPress.Services.Themes
{
    public enum WidgetFieldType
    {
        Text,
        Textarea,
        Number,
        Url,
        Select,
        Image
    }

    public sealed record WidgetField(string Key, string Label, WidgetFieldType Type, string Default = "", IReadOnlyList<string>? Options = null);

    public sealed class WidgetRenderContext
    {
        public required ThemeView View { get; init; }
        public required IReadOnlyDictionary<string, string> Settings { get; init; }
        public required IServiceProvider Services { get; init; }

        public string Get(string key) => Settings.TryGetValue(key, out var value) ? value : string.Empty;
    }

    public sealed class WidgetType
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public string Owner { get; init; } = "core";
        public IReadOnlyList<WidgetField> Fields { get; init; } = Array.Empty<WidgetField>();
        public required Func<WidgetRenderContext, Task<string>> Render { get; init; }
    }

    public class WidgetInstance
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
        public string Type { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public Dictionary<string, string> Settings { get; set; } = new();
    }

    public class WidgetRegistry
    {
        private readonly ConcurrentDictionary<string, WidgetType> _types = new(StringComparer.OrdinalIgnoreCase);

        public WidgetRegistry()
        {
            foreach (var type in BuiltIn())
                _types[type.Id] = type;
        }

        public IReadOnlyList<WidgetType> Types => _types.Values.OrderBy(type => type.Owner == "core" ? 0 : 1).ThenBy(type => type.Name).ToList();

        public WidgetType? Find(string id) => _types.TryGetValue(id, out var type) ? type : null;

        public IDisposable Register(WidgetType type)
        {
            if (!_types.TryAdd(type.Id, type))
                throw new InvalidOperationException($"A widget type with id '{type.Id}' is already registered.");

            return new Registration(() => _types.TryRemove(new KeyValuePair<string, WidgetType>(type.Id, type)));
        }

        private sealed class Registration : IDisposable
        {
            private Action? _dispose;

            public Registration(Action dispose) => _dispose = dispose;

            public void Dispose()
            {
                _dispose?.Invoke();
                _dispose = null;
            }
        }

        public static string Paragraphs(string text)
        {
            var builder = new StringBuilder();
            foreach (var block in text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                builder.Append("<p>").Append(WebUtility.HtmlEncode(block).Replace("\n", "<br />")).Append("</p>");
            return builder.ToString();
        }

        private static IEnumerable<WidgetType> BuiltIn()
        {
            yield return new WidgetType
            {
                Id = "text",
                Name = "core.widgets.text.name",
                Fields = new[] { new WidgetField("text", "core.widgets.text.text", WidgetFieldType.Textarea) },
                Render = context => Task.FromResult(Paragraphs(context.Get("text")))
            };

            yield return new WidgetType
            {
                Id = "image",
                Name = "core.widgets.image.name",
                Fields = new[]
                {
                    new WidgetField("src", "core.widgets.image.src", WidgetFieldType.Image),
                    new WidgetField("alt", "core.widgets.image.alt", WidgetFieldType.Text),
                    new WidgetField("link", "core.widgets.image.link", WidgetFieldType.Url)
                },
                Render = context =>
                {
                    var src = context.Get("src");
                    if (!MenuStore.IsSafeUrl(src))
                        return Task.FromResult(string.Empty);

                    var image = $"<img src=\"{WebUtility.HtmlEncode(src)}\" alt=\"{WebUtility.HtmlEncode(context.Get("alt"))}\" class=\"widget-image\" loading=\"lazy\" />";
                    var link = context.Get("link");
                    return Task.FromResult(link.Length > 0 && MenuStore.IsSafeUrl(link) ? $"<a href=\"{WebUtility.HtmlEncode(link)}\">{image}</a>" : image);
                }
            };

            yield return new WidgetType
            {
                Id = "menu",
                Name = "core.widgets.menu.name",
                Fields = new[] { new WidgetField("location", "core.widgets.menu.location", WidgetFieldType.Text, "footer") },
                Render = context =>
                {
                    var items = context.View.Menu(context.Get("location"));
                    if (items.Count == 0)
                        return Task.FromResult(string.Empty);

                    var builder = new StringBuilder("<ul class=\"widget-links\">");
                    foreach (var item in items.Concat(items.SelectMany(item => item.Children)))
                        builder.Append($"<li><a href=\"{WebUtility.HtmlEncode(item.Url)}\">{WebUtility.HtmlEncode(item.Label)}</a></li>");
                    return Task.FromResult(builder.Append("</ul>").ToString());
                }
            };

            yield return new WidgetType
            {
                Id = "recent-posts",
                Name = "core.widgets.recent.name",
                Fields = new[] { new WidgetField("count", "core.widgets.recent.count", WidgetFieldType.Number, "5") },
                Render = async context =>
                {
                    var count = int.TryParse(context.Get("count"), out var parsed) ? Math.Clamp(parsed, 1, 20) : 5;
                    var posts = context.Services.GetService(typeof(IPostService)) is IPostService service
                        ? (await service.GetPublishedPostsAsync()).Where(post => post.Type != PostType.Page).OrderByDescending(post => post.PublishedAt).Take(count).ToList()
                        : new List<Post>();
                    if (posts.Count == 0)
                        return string.Empty;

                    var builder = new StringBuilder("<ul class=\"widget-links\">");
                    foreach (var post in posts)
                        builder.Append($"<li><a href=\"{WebUtility.HtmlEncode(HomeRoute.LinkFor(post))}\">{WebUtility.HtmlEncode(post.Title)}</a></li>");
                    return builder.Append("</ul>").ToString();
                }
            };
        }
    }

    public class WidgetStore
    {
        public const int MaxPerRegion = 30;

        private readonly ThemeManager _themes;
        private readonly WidgetRegistry _registry;
        private readonly object _gate = new();
        private Dictionary<string, List<WidgetInstance>>? _regions;

        public WidgetStore(ThemeManager themes, WidgetRegistry registry)
        {
            _themes = themes;
            _registry = registry;
        }

        private string FilePath => Path.Combine(_themes.Root, ".data", "widgets.json");

        public IReadOnlyList<string> Regions(string? themeId = null)
            => _themes.Chain(themeId).SelectMany(theme => theme.Manifest!.Regions).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        public IReadOnlyList<WidgetInstance> Get(string region)
        {
            lock (_gate)
            {
                Load();
                return _regions!.TryGetValue(region, out var widgets) ? widgets.Select(Clone).ToList() : new List<WidgetInstance>();
            }
        }

        public LocalizedText? Add(string region, string type, string? title = null)
        {
            if (_registry.Find(type) is not { } widgetType)
                return new("core.admin.widgets.typeMissing");

            return Change(region, widgets =>
            {
                if (widgets.Count >= MaxPerRegion)
                    return new LocalizedText("core.admin.widgets.tooMany", new { count = MaxPerRegion });

                widgets.Add(new WidgetInstance
                {
                    Type = widgetType.Id,
                    Title = title ?? widgetType.Name,
                    Settings = widgetType.Fields.ToDictionary(field => field.Key, field => field.Default)
                });
                return null;
            });
        }

        public LocalizedText? Update(string region, string id, string title, IReadOnlyDictionary<string, string> settings)
            => Change(region, widgets =>
            {
                var widget = widgets.FirstOrDefault(item => item.Id == id);
                if (widget == null)
                    return new LocalizedText("core.admin.widgets.gone");

                var type = _registry.Find(widget.Type);
                widget.Title = title.Trim().Length > 100 ? title.Trim()[..100] : title.Trim();
                foreach (var field in type?.Fields ?? Array.Empty<WidgetField>())
                {
                    var value = settings.TryGetValue(field.Key, out var submitted) ? submitted.Trim() : string.Empty;
                    if (field.Type is WidgetFieldType.Url or WidgetFieldType.Image && value.Length > 0 && !MenuStore.IsSafeUrl(value))
                        return new LocalizedText("core.admin.widgets.badUrl", new { field = field.Label });
                    if (field.Type == WidgetFieldType.Number && value.Length > 0 && !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                        return new LocalizedText("core.admin.widgets.notNumber", new { field = field.Label });
                    widget.Settings[field.Key] = value.Length > 10000 ? value[..10000] : value;
                }

                return null;
            });

        public LocalizedText? Move(string region, string id, int offset)
            => Change(region, widgets =>
            {
                var index = widgets.FindIndex(item => item.Id == id);
                var target = index + offset;
                if (index < 0 || target < 0 || target >= widgets.Count)
                    return null;

                (widgets[index], widgets[target]) = (widgets[target], widgets[index]);
                return null;
            });

        public LocalizedText? Remove(string region, string id)
            => Change(region, widgets =>
            {
                widgets.RemoveAll(item => item.Id == id);
                return null;
            });

        private LocalizedText? Change(string region, Func<List<WidgetInstance>, LocalizedText?> change)
        {
            lock (_gate)
            {
                Load();
                if (!_regions!.TryGetValue(region, out var widgets))
                    _regions[region] = widgets = new List<WidgetInstance>();

                var copy = widgets.Select(Clone).ToList();
                var error = change(copy);
                if (error != null)
                    return error;

                _regions[region] = copy;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(_regions, new JsonSerializerOptions { WriteIndented = true }));
                return null;
            }
        }

        public async Task<IReadOnlyDictionary<string, string>> RenderAsync(ThemeView view, IServiceProvider services, Action<string>? onError = null)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var region in Regions(view.ThemeId))
            {
                var builder = new StringBuilder();
                foreach (var widget in Get(region))
                {
                    if (_registry.Find(widget.Type) is not { } type)
                        continue;

                    string body;
                    try
                    {
                        body = await type.Render(new WidgetRenderContext { View = view, Settings = widget.Settings, Services = services });
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        onError?.Invoke($"Widget '{widget.Title}' ({type.Id}) failed: {ex.Message}");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(body))
                        continue;

                    builder.Append($"<section class=\"widget widget-{WebUtility.HtmlEncode(type.Id)}\">");
                    if (widget.Title.Length > 0)
                        builder.Append($"<h2 class=\"widget-title\">{WebUtility.HtmlEncode(widget.Title)}</h2>");
                    builder.Append(body).Append("</section>");
                }

                result[region] = builder.ToString();
            }

            return result;
        }

        private void Load()
        {
            if (_regions != null)
                return;

            _regions = new Dictionary<string, List<WidgetInstance>>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(FilePath))
                return;

            try
            {
                if (JsonSerializer.Deserialize<Dictionary<string, List<WidgetInstance>>>(File.ReadAllText(FilePath)) is { } stored)
                    _regions = new Dictionary<string, List<WidgetInstance>>(stored, StringComparer.OrdinalIgnoreCase);
            }
            catch (JsonException)
            {
                _regions = new Dictionary<string, List<WidgetInstance>>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static WidgetInstance Clone(WidgetInstance widget)
            => new() { Id = widget.Id, Type = widget.Type, Title = widget.Title, Settings = new Dictionary<string, string>(widget.Settings) };
    }
}
