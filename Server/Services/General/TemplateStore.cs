using System.Text.Json;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;

namespace SharpPress.Services
{
    public class SiteTemplate
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Version { get; set; } = "1.0.0";
        public string Icon { get; set; } = string.Empty;
        public string Screenshot { get; set; } = string.Empty;
        public string MinVersion { get; set; } = string.Empty;
        public TemplateTheme? Theme { get; set; }
        public List<TemplatePlugin> Plugins { get; set; } = new();
        public Dictionary<string, List<TemplateMenuItem>> Menus { get; set; } = new();
        public Dictionary<string, List<TemplateWidget>> Widgets { get; set; } = new();
        public List<TemplatePage> Pages { get; set; } = new();
    }

    public class TemplateTheme
    {
        public string Id { get; set; } = string.Empty;
        public Dictionary<string, string> Settings { get; set; } = new();
    }

    public class TemplatePlugin
    {
        public string Name { get; set; } = string.Empty;
        public Dictionary<string, JsonElement> Settings { get; set; } = new();
    }

    public class TemplateMenuItem
    {
        public string Label { get; set; } = string.Empty;
        public string Url { get; set; } = "/";
        public List<TemplateMenuItem> Children { get; set; } = new();
    }

    public class TemplateWidget
    {
        public string Type { get; set; } = string.Empty;
        public string? Title { get; set; }
        public Dictionary<string, string> Settings { get; set; } = new();
    }

    public class TemplatePage
    {
        public string Title { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string Excerpt { get; set; } = string.Empty;
        public PostType Type { get; set; } = PostType.Page;
    }

    public sealed class TemplateApplyResult
    {
        public List<LocalizedText> Errors { get; } = new();
        public List<string> Installed { get; } = new();
        public bool NeedsSetup { get; set; }
        public bool Succeeded => Errors.Count == 0;
    }

    public class TemplateStore
    {
        public const string DefaultUrl = "https://github.com/SharpPress/SharpPress_Plugins/raw/refs/heads/main/templates.json";
        public const string EnvUrl = "SHARPPRESS_TEMPLATE_STORE";

        private sealed class Manifest
        {
            public List<SiteTemplate> Templates { get; set; } = new();
        }

        private readonly HttpClient _http;
        private readonly System.Version _hostVersion;
        private readonly IServiceProvider _services;

        public TemplateStore(IHttpClientFactory factory, IServiceProvider services)
            : this(factory.CreateClient(nameof(TemplateStore)), services, ThemeManifestReader.AppVersionNumber(), Environment.GetEnvironmentVariable(EnvUrl))
        {
        }

        public TemplateStore(HttpClient http, IServiceProvider services, System.Version hostVersion, string? url)
        {
            _http = http;
            _services = services;
            _hostVersion = hostVersion;
            Url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url;
        }

        public string Url { get; }

        public async Task<IReadOnlyList<SiteTemplate>> ListAsync(CancellationToken cancellationToken = default)
        {
            var json = await _http.GetStringAsync(Url, cancellationToken);
            var manifest = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (manifest?.Templates ?? new()).Where(template => ThemeManifestReader.IsValidId(template.Id) && !string.IsNullOrWhiteSpace(template.Name)).ToList();
        }

        public bool IsIncompatible(SiteTemplate template)
            => System.Version.TryParse(template.MinVersion, out var minimum) && minimum > _hostVersion;

        public async Task<TemplateApplyResult> ApplyAsync(string id, string user, CancellationToken cancellationToken = default)
        {
            var result = new TemplateApplyResult();
            SiteTemplate? template;
            try
            {
                template = (await ListAsync(cancellationToken)).FirstOrDefault(item => item.Id == id);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                result.Errors.Add(new("core.admin.templates.loadFailed"));
                return result;
            }

            if (template == null)
            {
                result.Errors.Add(new("core.admin.templates.notFound"));
                return result;
            }

            if (IsIncompatible(template))
            {
                result.Errors.Add(new("core.admin.store.requires", new { version = template.MinVersion }));
                return result;
            }

            await ApplyAsync(template, user, result, cancellationToken);
            return result;
        }

        public async Task ApplyAsync(SiteTemplate template, string user, TemplateApplyResult result, CancellationToken cancellationToken = default)
        {
            var queue = _services.GetRequiredService<SetupQueue>();
            await ApplyPluginsAsync(template, user, result, queue, cancellationToken);
            if (!result.Succeeded)
                return;

            if (template.Theme != null && !await ApplyThemeAsync(template.Theme, result, queue, cancellationToken))
                return;

            ApplyMenus(template, result);
            ApplyWidgets(template, result);
            await ApplyPagesAsync(template, user);
            result.NeedsSetup = queue.Current != null;
        }

        private async Task ApplyPluginsAsync(SiteTemplate template, string user, TemplateApplyResult result, SetupQueue queue, CancellationToken cancellationToken)
        {
            if (template.Plugins.Count == 0)
                return;

            var plugins = _services.GetRequiredService<PluginManager>();
            var store = _services.GetRequiredService<PluginStore>();
            var settings = _services.GetRequiredService<PluginSettingsStore>();

            foreach (var plugin in template.Plugins.Where(item => PluginPaths.IsSafeName(item.Name)))
            {
                if (!plugins.PluginToAssemblyPath.ContainsKey(plugin.Name))
                {
                    var installed = await store.InstallAsync(plugin.Name, user, cancellationToken);
                    if (!installed.Succeeded)
                    {
                        result.Errors.Add(installed.Error!);
                        return;
                    }

                    result.Installed.AddRange(installed.Dependencies.Append(plugin.Name));
                }

                if (plugin.Settings.Count > 0)
                    settings.Merge(plugin.Name, plugin.Settings.ToDictionary(pair => pair.Key, pair => pair.Value.GetRawText()));

                if (plugins.RunningVersion(plugin.Name) == null && !await plugins.EnablePluginAsync(plugin.Name))
                {
                    result.Errors.Add(new("core.admin.plugins.enableFailed", new { name = plugin.Name }));
                    return;
                }

                queue.AddPlugin(plugin.Name);
            }
        }

        private async Task<bool> ApplyThemeAsync(TemplateTheme theme, TemplateApplyResult result, SetupQueue queue, CancellationToken cancellationToken)
        {
            var themes = _services.GetRequiredService<ThemeManager>();
            if (themes.Find(theme.Id) == null)
            {
                var installed = await _services.GetRequiredService<ThemeStore>().InstallAsync(theme.Id, cancellationToken);
                if (!installed.Succeeded)
                {
                    result.Errors.Add(installed.Error!);
                    return false;
                }

                result.Installed.Add(theme.Id);
            }

            if (theme.Settings.Count > 0)
            {
                var store = _services.GetRequiredService<ThemeSettingsStore>();
                var merged = store.EffectiveValues(theme.Id).ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.OrdinalIgnoreCase);
                foreach (var pair in theme.Settings)
                    merged[pair.Key] = pair.Value;
                store.Save(theme.Id, merged);
            }

            var problems = await _services.GetRequiredService<ThemeInstaller>().ActivateAsync(theme.Id);
            if (problems.Count > 0)
            {
                result.Errors.Add(new("core.admin.themes.notActivated", new { reason = string.Join(" ", problems) }));
                return false;
            }

            queue.AddTheme(theme.Id);
            return true;
        }

        private void ApplyMenus(SiteTemplate template, TemplateApplyResult result)
        {
            var menus = _services.GetRequiredService<MenuStore>();
            foreach (var (location, items) in template.Menus)
            {
                var rows = items.SelectMany(item => new[] { new MenuRow(item.Label, item.Url, false) }.Concat(item.Children.Select(child => new MenuRow(child.Label, child.Url, true)))).ToList();
                result.Errors.AddRange(menus.Save(location, rows));
            }
        }

        private void ApplyWidgets(SiteTemplate template, TemplateApplyResult result)
        {
            var widgets = _services.GetRequiredService<WidgetStore>();
            foreach (var (region, items) in template.Widgets)
            {
                foreach (var existing in widgets.Get(region))
                    widgets.Remove(region, existing.Id);

                foreach (var item in items)
                {
                    if (widgets.Add(region, item.Type, item.Title) is { } error)
                    {
                        result.Errors.Add(error);
                        continue;
                    }

                    var added = widgets.Get(region)[^1];
                    if (item.Settings.Count > 0 && widgets.Update(region, added.Id, added.Title, item.Settings) is { } updateError)
                        result.Errors.Add(updateError);
                }
            }
        }

        private async Task ApplyPagesAsync(SiteTemplate template, string user)
        {
            if (template.Pages.Count == 0)
                return;

            using var scope = _services.CreateScope();
            var posts = scope.ServiceProvider.GetRequiredService<IPostService>();
            foreach (var page in template.Pages.Where(page => !string.IsNullOrWhiteSpace(page.Title)))
            {
                if (!string.IsNullOrWhiteSpace(page.Slug) && await posts.GetPostBySlugAsync(page.Slug) != null)
                    continue;

                await posts.CreatePostAsync(new Post
                {
                    Title = page.Title,
                    Slug = page.Slug,
                    Content = page.Content,
                    Excerpt = page.Excerpt,
                    Type = page.Type,
                    Status = PostStatus.Published,
                    AuthorUsername = user,
                    PublishedAt = DateTime.UtcNow
                });
            }
        }
    }
}
