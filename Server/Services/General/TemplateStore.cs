using System.Text.Json;
using SharpPress.Helpers;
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
        public List<string> Labels { get; set; } = new();
        public List<string> Languages { get; set; } = new();
        public TemplateTheme? Theme { get; set; }
        public List<TemplatePlugin> Plugins { get; set; } = new();
        public TemplateSite? Site { get; set; }
        public List<TemplateMedia> Media { get; set; } = new();
        public List<TemplateTerm> Categories { get; set; } = new();
        public List<TemplateTerm> Tags { get; set; } = new();
        public Dictionary<string, List<TemplateMenuItem>> Menus { get; set; } = new();
        public Dictionary<string, List<TemplateWidget>> Widgets { get; set; } = new();
        public List<TemplatePage> Pages { get; set; } = new();
        public List<TemplatePost> Posts { get; set; } = new();
        public Dictionary<string, StoreTranslation> Translations { get; set; } = new();
        public string LocalName => StoreText.Name(Translations, Name);
        public string LocalDescription => StoreText.Description(Translations, Description);
    }

    public class TemplateTheme
    {
        public string Id { get; set; } = string.Empty;
        public Dictionary<string, string> Settings { get; set; } = new();
        public bool SkipSetup { get; set; }
    }

    public class TemplatePlugin
    {
        public string Name { get; set; } = string.Empty;
        public string MinVersion { get; set; } = string.Empty;
        public Dictionary<string, JsonElement> Settings { get; set; } = new();
        public JsonElement? Content { get; set; }
        public bool SkipSetup { get; set; }
    }

    public class TemplateSite
    {
        public string? Name { get; set; }
        public string? Tagline { get; set; }
        public string? DefaultLanguage { get; set; }
        public List<string>? EnabledLanguages { get; set; }
        public int? PostsPerPage { get; set; }
        public string? HomePage { get; set; }
    }

    public class TemplateMedia
    {
        public string Name { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public string Alt { get; set; } = string.Empty;
    }

    public class TemplateTerm
    {
        public string Name { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Parent { get; set; } = string.Empty;
    }

    public class TemplatePost : TemplatePage
    {
        public TemplatePost()
        {
            Type = PostType.BlogPost;
        }

        public List<string> Categories { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public string Image { get; set; } = string.Empty;
        public bool Featured { get; set; }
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

        public SharpPress.Services.General.StoreFeedCache Feed { get; } = new();

        public async Task<IReadOnlyList<SiteTemplate>> ListAsync(CancellationToken cancellationToken = default)
        {
            var json = await Feed.GetAsync(Url, token => _http.GetStringAsync(Url, token), cancellationToken);
            var manifest = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (manifest?.Templates ?? new()).Where(template => ThemeManifestReader.IsValidId(template.Id) && !string.IsNullOrWhiteSpace(template.Name)).ToList();
        }

        public async Task<SiteTemplate?> FindAsync(string id, CancellationToken cancellationToken = default)
            => (await ListAsync(cancellationToken)).FirstOrDefault(item => item.Id == id);

        public bool IsIncompatible(SiteTemplate template)
            => System.Version.TryParse(template.MinVersion, out var minimum) && minimum > _hostVersion;

        public async Task<TemplateSiteFacts> FactsAsync()
        {
            var themes = _services.GetRequiredService<ThemeManager>();
            var plugins = _services.GetService<PluginManager>();
            using var scope = _services.CreateScope();
            var posts = scope.ServiceProvider.GetService<IPostService>();
            var taxonomy = scope.ServiceProvider.GetService<ITaxonomyService>();

            return new TemplateSiteFacts
            {
                ThemeInstalled = id => themes.Find(id) != null,
                PluginInstalled = name => plugins?.PluginToAssemblyPath.ContainsKey(name) == true,
                ContentSlugs = posts == null ? new HashSet<string>() : (await posts.GetAllPostsAsync()).Select(post => post.Slug).Where(slug => !string.IsNullOrEmpty(slug)).ToHashSet(StringComparer.OrdinalIgnoreCase),
                CategorySlugs = taxonomy == null ? new HashSet<string>() : (await taxonomy.GetAllCategoriesAsync()).Select(category => category.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase),
                TagSlugs = taxonomy == null ? new HashSet<string>() : (await taxonomy.GetAllTagsAsync()).Select(tag => tag.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase),
                MediaNames = (await KnownMediaAsync()).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase)
            };
        }

        public async Task<TemplatePlan> PlanAsync(SiteTemplate template) => TemplatePlan.Build(template, await FactsAsync());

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

            var media = await ApplyMediaAsync(template, user, result, cancellationToken);
            ResolveMedia(template, media, result);

            if (template.Theme != null && !await ApplyThemeAsync(template.Theme, result, queue, cancellationToken))
                return;

            await ApplyContentAsync(template, user, result);
            result.Errors.AddRange(await _services.GetRequiredService<PluginTemplateRegistry>().ApplyAsync(template.Plugins, user));
            ApplyMenus(template, result);
            ApplyWidgets(template, result);
            await ApplySiteAsync(template.Site, user, result);
            result.NeedsSetup = queue.Current != null;
        }

        public const long MaxMediaBytes = 10 * 1024 * 1024;

        public static readonly IReadOnlyDictionary<string, string> MediaTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
            [".webp"] = "image/webp",
            [".gif"] = "image/gif",
            [".avif"] = "image/avif"
        };

        public async Task<Dictionary<string, string>> KnownMediaAsync()
        {
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (_services.GetService<TemplateMediaStore>() is not { } store)
                return known;

            using var scope = _services.CreateScope();
            var media = scope.ServiceProvider.GetService<IMediaService>();
            foreach (var (name, entry) in store.All())
            {
                if (media != null && await media.GetByIdAsync(entry.Id) != null)
                    known[name] = entry.Url;
            }
            return known;
        }

        private async Task<Dictionary<string, string>> ApplyMediaAsync(SiteTemplate template, string user, TemplateApplyResult result, CancellationToken cancellationToken)
        {
            var urls = await KnownMediaAsync();
            var wanted = template.Media.Where(item => !string.IsNullOrWhiteSpace(item.Name) && !urls.ContainsKey(item.Name)).GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
            if (wanted.Count == 0)
                return urls;

            var store = _services.GetRequiredService<TemplateMediaStore>();
            using var scope = _services.CreateScope();
            var media = scope.ServiceProvider.GetRequiredService<IMediaService>();

            foreach (var item in wanted)
            {
                var error = await ImportMediaAsync(item, user, media, store, urls, cancellationToken);
                if (error != null)
                    result.Errors.Add(new(error, new { name = item.Name }));
            }

            return urls;
        }

        private async Task<string?> ImportMediaAsync(TemplateMedia item, string user, IMediaService media, TemplateMediaStore store, Dictionary<string, string> urls, CancellationToken cancellationToken)
        {
            if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(item.Sha256))
                return "core.admin.templates.mediaUnsafe";

            var extension = Path.GetExtension(uri.LocalPath);
            if (!MediaTypes.TryGetValue(extension, out var contentType))
                return "core.admin.templates.mediaType";

            byte[] data;
            try
            {
                using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxMediaBytes)
                    return "core.admin.templates.mediaDownload";

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > MaxMediaBytes)
                        return "core.admin.templates.mediaDownload";
                }
                data = buffer.ToArray();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return "core.admin.templates.mediaDownload";
            }

            if (!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).Equals(item.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                return "core.admin.store.checksum";

            var fileName = Path.GetFileNameWithoutExtension(item.Name) + extension.ToLowerInvariant();
            var saved = await media.UploadAsync(new MemoryStream(data), fileName, contentType, user);
            if (!string.IsNullOrWhiteSpace(item.Alt))
                await media.UpdateAltTextAsync(saved.Id, item.Alt.Trim());

            var url = "/media/" + saved.FilePath;
            store.Set(item.Name, new TemplateMediaEntry(saved.Id, url));
            urls[item.Name] = url;
            return null;
        }

        public static void ResolveMedia(SiteTemplate template, IReadOnlyDictionary<string, string> urls, TemplateApplyResult result)
        {
            var missing = new List<string>();
            string? Lookup(string name) => urls.TryGetValue(name, out var url) ? url : null;
            string Fix(string? text) => string.IsNullOrEmpty(text) ? text ?? string.Empty : TemplatePlan.ReplaceMedia(text, Lookup, missing);

            if (template.Site != null)
            {
                template.Site.Name = template.Site.Name == null ? null : Fix(template.Site.Name);
                template.Site.Tagline = template.Site.Tagline == null ? null : Fix(template.Site.Tagline);
            }

            if (template.Theme != null)
            {
                foreach (var key in template.Theme.Settings.Keys.ToList())
                    template.Theme.Settings[key] = Fix(template.Theme.Settings[key]);
            }

            foreach (var page in template.Pages.Concat(template.Posts))
            {
                page.Content = Fix(page.Content);
                page.Excerpt = Fix(page.Excerpt);
            }

            foreach (var post in template.Posts)
                post.Image = Fix(post.Image);

            foreach (var widget in template.Widgets.Values.SelectMany(items => items))
            {
                foreach (var key in widget.Settings.Keys.ToList())
                    widget.Settings[key] = Fix(widget.Settings[key]);
            }

            foreach (var term in template.Categories.Concat(template.Tags))
                term.Description = Fix(term.Description);

            foreach (var plugin in template.Plugins.Where(plugin => plugin.Content is { ValueKind: JsonValueKind.Object or JsonValueKind.Array }))
            {
                var raw = plugin.Content!.Value.GetRawText();
                var fixedText = Fix(raw);
                if (fixedText != raw)
                    plugin.Content = JsonDocument.Parse(fixedText).RootElement.Clone();
            }

            foreach (var name in missing)
                result.Errors.Add(new("core.admin.templates.mediaMissing", new { name }));
        }

        private async Task ApplySiteAsync(TemplateSite? site, string user, TemplateApplyResult result)
        {
            if (site == null)
                return;

            var config = _services.GetRequiredService<ConfigManager>();
            var settings = config.Config.SiteSettings ??= new SiteSettings();
            var general = settings.General ??= new GeneralSettings();

            if (!string.IsNullOrWhiteSpace(site.Name))
                general.SiteName = site.Name.Trim();
            if (!string.IsNullOrWhiteSpace(site.Tagline))
                general.SiteDescription = site.Tagline.Trim();

            var available = _services.GetService<TranslationRegistry>()?.AvailableCultures() ?? Array.Empty<string>();
            string? Known(string? code) => available.FirstOrDefault(item => string.Equals(item, code?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(site.DefaultLanguage))
            {
                if (Known(site.DefaultLanguage) is { } language)
                    general.DefaultLanguage = language;
                else
                    result.Errors.Add(new("core.admin.templates.languageMissing", new { name = site.DefaultLanguage }));
            }

            if (site.EnabledLanguages is { Count: > 0 } languages)
            {
                foreach (var missing in languages.Where(code => Known(code) == null))
                    result.Errors.Add(new("core.admin.templates.languageMissing", new { name = missing }));
                general.EnabledLanguages = languages.Select(Known).Where(code => code != null).Select(code => code!)
                    .Prepend(general.DefaultLanguage).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }

            if (!string.IsNullOrWhiteSpace(site.HomePage))
            {
                var home = site.HomePage.Trim();
                var (path, slug) = HomeRoute.Choice(home);
                if (path == null && slug == null && !string.Equals(home, "posts", StringComparison.OrdinalIgnoreCase))
                    result.Errors.Add(new("core.admin.templates.homeMissing", new { name = home }));
                else
                    general.HomePage = path ?? (slug == null ? string.Empty : TemplatePlan.Slug(slug));
            }

            if (site.PostsPerPage is { } perPage)
            {
                var themes = _services.GetRequiredService<ThemeManager>();
                if (perPage is < 1 or > 100)
                    result.Errors.Add(new("core.admin.templates.perPageRange"));
                else if (themes.FindSetting("postsPerPage") != null)
                {
                    var store = _services.GetRequiredService<ThemeSettingsStore>();
                    var merged = store.EffectiveValues(themes.ActiveId).ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.OrdinalIgnoreCase);
                    merged["postsPerPage"] = perPage.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    store.Save(themes.ActiveId, merged);
                }
            }

            await config.SaveConfig();
            if (_services.GetService<IEventBus>() is { } events)
                await events.PublishAsync(new SharpPress.Events.SettingsUpdatedEvent(settings, user));
        }

        private async Task ApplyPluginsAsync(SiteTemplate template, string user, TemplateApplyResult result, SetupQueue queue, CancellationToken cancellationToken)
        {
            if (template.Plugins.Count == 0)
                return;

            var plugins = _services.GetRequiredService<PluginManager>();
            var store = _services.GetRequiredService<PluginStore>();
            var settings = _services.GetRequiredService<PluginSettingsStore>();

            foreach (var plugin in NamedPlugins(template))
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
                else if (plugins.GetLoadedPlugins().TryGetValue(plugin.Name, out var loaded) && IsTooOld(loaded.Version, plugin.MinVersion))
                {
                    var updated = await store.UpdateAsync(plugin.Name, user, cancellationToken);
                    if (!updated.Succeeded)
                    {
                        result.Errors.Add(new("core.admin.templates.pluginTooOld", new { name = plugin.Name, version = plugin.MinVersion }));
                        return;
                    }

                    result.Installed.AddRange(updated.Dependencies.Append(plugin.Name));
                }

                if (plugin.Settings.Count > 0)
                    settings.Merge(plugin.Name, plugin.Settings.ToDictionary(pair => pair.Key, pair => pair.Value.GetRawText()));

                if (plugins.RunningVersion(plugin.Name) == null && !await plugins.EnablePluginAsync(plugin.Name))
                {
                    result.Errors.Add(new("core.admin.plugins.enableFailed", new { name = plugin.Name }));
                    return;
                }

                if (plugin.SkipSetup)
                    queue.Complete(new SetupStep(SetupStep.Plugin, plugin.Name));
                else
                    queue.AddPlugin(plugin.Name);
            }
        }

        public static IReadOnlyList<TemplatePlugin> NamedPlugins(SiteTemplate template)
            => template.Plugins.Where(plugin => !string.IsNullOrWhiteSpace(plugin.Name)).ToList();

        public static bool IsTooOld(string? installed, string? needed)
            => System.Version.TryParse(needed, out var minimum)
                && (!System.Version.TryParse(installed, out var current) || current < minimum);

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

            if (theme.SkipSetup)
                queue.Complete(new SetupStep(SetupStep.Theme, theme.Id));
            else
                queue.AddTheme(theme.Id);
            return true;
        }

        private void ApplyMenus(SiteTemplate template, TemplateApplyResult result)
        {
            var menus = _services.GetRequiredService<MenuStore>();
            foreach (var (location, items) in template.Menus)
            {
                var rows = items.SelectMany(item => new[] { new MenuRow(item.Label, item.Url, 0) }.Concat(item.Children.Select(child => new MenuRow(child.Label, child.Url, 1)))).ToList();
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
                        result.Errors.Add(error.Key == "core.admin.widgets.typeMissing" ? new("core.admin.templates.widgetMissing", new { type = item.Type, region }) : error);
                        continue;
                    }

                    var added = widgets.Get(region)[^1];
                    if (item.Settings.Count > 0 && widgets.Update(region, added.Id, added.Title, item.Settings) is { } updateError)
                        result.Errors.Add(updateError);
                }
            }
        }

        public const string FeaturedMetaKey = "featured";

        private async Task ApplyContentAsync(SiteTemplate template, string user, TemplateApplyResult result)
        {
            if (template.Pages.Count == 0 && template.Posts.Count == 0 && template.Categories.Count == 0 && template.Tags.Count == 0)
                return;

            using var scope = _services.CreateScope();
            var posts = scope.ServiceProvider.GetRequiredService<IPostService>();
            var taxonomy = scope.ServiceProvider.GetService<ITaxonomyService>();
            var categories = taxonomy == null ? new Dictionary<string, int>() : await ApplyCategoriesAsync(template.Categories, taxonomy);
            var tags = taxonomy == null ? new Dictionary<string, int>() : await ApplyTagsAsync(template.Tags, taxonomy);

            var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var now = DateTime.UtcNow;
            var index = 0;
            foreach (var page in template.Pages.Concat(template.Posts).Where(page => !string.IsNullOrWhiteSpace(page.Title)))
            {
                var slug = TemplatePlan.SlugOf(page);
                if (slug.Length == 0 || !created.Add(slug) || await posts.GetPostBySlugAsync(slug) != null)
                    continue;

                var post = page as TemplatePost;
                var saved = await posts.CreatePostAsync(new Post
                {
                    Title = page.Title.Trim(),
                    Slug = slug,
                    Content = page.Content,
                    Excerpt = page.Excerpt,
                    Type = page.Type,
                    FeaturedImage = post?.Image ?? string.Empty,
                    Status = PostStatus.Published,
                    AuthorUsername = user,
                    PublishedAt = now.AddMinutes(-index++)
                });

                if (post == null)
                    continue;

                var categoryIds = post.Categories.Select(TemplatePlan.Slug).Distinct().Select(key => categories.TryGetValue(key, out var id) ? id : 0).ToList();
                foreach (var missing in post.Categories.Where(name => !categories.ContainsKey(TemplatePlan.Slug(name))))
                    result.Errors.Add(new("core.admin.templates.categoryMissing", new { name = missing }));
                if (categoryIds.Any(id => id > 0))
                    await posts.SetPostCategoriesAsync(saved.Id, categoryIds.Where(id => id > 0).ToList());

                var tagIds = new List<int>();
                foreach (var name in post.Tags.Where(name => !string.IsNullOrWhiteSpace(name)))
                {
                    if (tags.TryGetValue(TemplatePlan.Slug(name), out var tagId))
                        tagIds.Add(tagId);
                    else if (taxonomy != null)
                    {
                        var tag = await taxonomy.GetOrCreateTagByNameAsync(name.Trim());
                        tags[TemplatePlan.Slug(name)] = tag.Id;
                        tagIds.Add(tag.Id);
                    }
                }
                if (tagIds.Count > 0)
                    await posts.SetPostTagsAsync(saved.Id, tagIds.Distinct().ToList());

                if (post.Featured && scope.ServiceProvider.GetService<IPostMetaService>() is { } meta)
                    await meta.SetAsync(saved.Id, FeaturedMetaKey, "true");
            }
        }

        private static async Task<Dictionary<string, int>> ApplyCategoriesAsync(IReadOnlyList<TemplateTerm> terms, ITaxonomyService taxonomy)
        {
            var ids = (await taxonomy.GetAllCategoriesAsync()).GroupBy(category => category.Slug, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
            var pending = terms.Where(term => TemplatePlan.SlugOf(term).Length > 0).ToList();
            var sort = 0;
            while (pending.Count > 0)
            {
                var ready = pending.Where(term => string.IsNullOrWhiteSpace(term.Parent) || ids.ContainsKey(TemplatePlan.Slug(term.Parent)) || pending.All(other => TemplatePlan.SlugOf(other) != TemplatePlan.Slug(term.Parent))).ToList();
                if (ready.Count == 0)
                    ready = pending.ToList();

                foreach (var term in ready)
                {
                    pending.Remove(term);
                    var slug = TemplatePlan.SlugOf(term);
                    if (ids.ContainsKey(slug))
                        continue;

                    var parent = string.IsNullOrWhiteSpace(term.Parent) ? 0 : ids.GetValueOrDefault(TemplatePlan.Slug(term.Parent));
                    var category = await taxonomy.CreateCategoryAsync(new Category
                    {
                        Name = (string.IsNullOrWhiteSpace(term.Name) ? slug : term.Name).Trim(),
                        Slug = slug,
                        Description = term.Description,
                        ParentId = parent,
                        SortOrder = sort++
                    });
                    ids[slug] = category.Id;
                }
            }
            return ids;
        }

        private static async Task<Dictionary<string, int>> ApplyTagsAsync(IReadOnlyList<TemplateTerm> terms, ITaxonomyService taxonomy)
        {
            var ids = (await taxonomy.GetAllTagsAsync()).GroupBy(tag => tag.Slug, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
            foreach (var term in terms)
            {
                var slug = TemplatePlan.SlugOf(term);
                if (slug.Length == 0 || ids.ContainsKey(slug))
                    continue;

                var tag = await taxonomy.CreateTagAsync(new Tag { Name = (string.IsNullOrWhiteSpace(term.Name) ? slug : term.Name).Trim(), Slug = slug });
                ids[slug] = tag.Id;
            }
            return ids;
        }
    }
}
