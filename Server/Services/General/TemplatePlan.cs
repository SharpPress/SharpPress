using System.Text.RegularExpressions;
using SharpPress.Services.Localization;

namespace SharpPress.Services
{
    public sealed class TemplateSiteFacts
    {
        public Func<string, bool> ThemeInstalled { get; init; } = _ => false;
        public Func<string, bool> PluginInstalled { get; init; } = _ => false;
        public ISet<string> ContentSlugs { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public ISet<string> CategorySlugs { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public ISet<string> TagSlugs { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public ISet<string> MediaNames { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed record TemplateSiteChange(string Field, string Value);

    public sealed class TemplatePlan
    {
        public string? Theme { get; init; }
        public bool InstallTheme { get; init; }
        public IReadOnlyList<string> InstallPlugins { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> PluginContent { get; init; } = Array.Empty<string>();
        public IReadOnlyList<TemplateSiteChange> SiteChanges { get; init; } = Array.Empty<TemplateSiteChange>();
        public IReadOnlyList<string> AddMedia { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> AddCategories { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> AddTags { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> AddPages { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> AddPosts { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> KeepExisting { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> ReplaceMenus { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> ReplaceWidgetAreas { get; init; } = Array.Empty<string>();
        public IReadOnlyList<LocalizedText> Problems { get; init; } = Array.Empty<LocalizedText>();

        public bool ChangesNothing
            => Theme == null && InstallPlugins.Count == 0 && PluginContent.Count == 0 && SiteChanges.Count == 0 && AddMedia.Count == 0
               && AddCategories.Count == 0 && AddTags.Count == 0 && AddPages.Count == 0 && AddPosts.Count == 0
               && ReplaceMenus.Count == 0 && ReplaceWidgetAreas.Count == 0;

        private static readonly Regex MediaReference = new(@"media:([A-Za-z0-9][A-Za-z0-9._-]*)", RegexOptions.Compiled);

        public static string Slug(string value)
        {
            var slug = Regex.Replace(value.Trim().ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');
            return slug.Length > 180 ? slug[..180] : slug;
        }

        public static string SlugOf(TemplateTerm term) => Slug(string.IsNullOrWhiteSpace(term.Slug) ? term.Name : term.Slug);

        public static string SlugOf(TemplatePage page) => Slug(string.IsNullOrWhiteSpace(page.Slug) ? page.Title : page.Slug);

        public static string ReplaceMedia(string text, Func<string, string?> lookup, ICollection<string> missing)
            => MediaReference.Replace(text, match =>
            {
                var name = match.Groups[1].Value;
                if (lookup(name) is { } url)
                    return url;
                if (!missing.Contains(name))
                    missing.Add(name);
                return match.Value;
            });

        public static IEnumerable<string> MediaReferences(string? text)
            => string.IsNullOrEmpty(text) ? Enumerable.Empty<string>() : MediaReference.Matches(text).Select(match => match.Groups[1].Value);

        public static IEnumerable<string> MediaReferences(SiteTemplate template)
        {
            var texts = new List<string?>();
            if (template.Site != null)
                texts.AddRange(new[] { template.Site.Name, template.Site.Tagline });
            if (template.Theme != null)
                texts.AddRange(template.Theme.Settings.Values);
            foreach (var page in template.Pages.Concat(template.Posts))
                texts.AddRange(new[] { page.Content, page.Excerpt });
            texts.AddRange(template.Posts.Select(post => post.Image));
            texts.AddRange(template.Widgets.Values.SelectMany(items => items).SelectMany(item => item.Settings.Values));
            texts.AddRange(template.Categories.Concat(template.Tags).Select(term => term.Description));
            return texts.SelectMany(MediaReferences).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public static TemplatePlan Build(SiteTemplate template, TemplateSiteFacts facts)
        {
            var problems = new List<LocalizedText>();
            var keep = new List<string>();

            var plugins = template.Plugins.Where(plugin => !string.IsNullOrWhiteSpace(plugin.Name)).ToList();
            var installPlugins = plugins.Where(plugin => !facts.PluginInstalled(plugin.Name)).Select(plugin => plugin.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var pluginContent = plugins.Where(plugin => plugin.Content is { ValueKind: not System.Text.Json.JsonValueKind.Undefined and not System.Text.Json.JsonValueKind.Null }).Select(plugin => plugin.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var theme = string.IsNullOrWhiteSpace(template.Theme?.Id) ? null : template.Theme!.Id;

            var mediaNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var addMedia = new List<string>();
            foreach (var media in template.Media)
            {
                if (string.IsNullOrWhiteSpace(media.Name) || !mediaNames.Add(media.Name))
                {
                    problems.Add(new("core.admin.templates.mediaDuplicate", new { name = media.Name }));
                    continue;
                }

                if (!Uri.TryCreate(media.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(media.Sha256))
                    problems.Add(new("core.admin.templates.mediaUnsafe", new { name = media.Name }));
                else if (!TemplateStore.MediaTypes.ContainsKey(Path.GetExtension(uri.LocalPath)))
                    problems.Add(new("core.admin.templates.mediaType", new { name = media.Name }));
                else if (facts.MediaNames.Contains(media.Name))
                    keep.Add("media:" + media.Name);
                else
                    addMedia.Add(media.Name);
            }

            foreach (var reference in MediaReferences(template).Where(name => !mediaNames.Contains(name) && !facts.MediaNames.Contains(name)))
                problems.Add(new("core.admin.templates.mediaMissing", new { name = reference }));

            var categories = Terms(template.Categories, facts.CategorySlugs, "category", problems, keep);
            var tags = Terms(template.Tags, facts.TagSlugs, "tag", problems, keep);

            var categorySlugs = new HashSet<string>(facts.CategorySlugs.Concat(template.Categories.Select(SlugOf)), StringComparer.OrdinalIgnoreCase);
            foreach (var parent in template.Categories.Where(term => !string.IsNullOrWhiteSpace(term.Parent)).Select(term => Slug(term.Parent)).Where(parent => !categorySlugs.Contains(parent)).Distinct())
                problems.Add(new("core.admin.templates.categoryMissing", new { name = parent }));
            foreach (var missing in template.Posts.SelectMany(post => post.Categories).Select(Slug).Where(slug => !categorySlugs.Contains(slug)).Distinct())
                problems.Add(new("core.admin.templates.categoryMissing", new { name = missing }));

            var contentSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pages = Content(template.Pages.Where(page => !string.IsNullOrWhiteSpace(page.Title)), facts.ContentSlugs, contentSlugs, problems, keep);
            var posts = Content(template.Posts.Where(post => !string.IsNullOrWhiteSpace(post.Title)), facts.ContentSlugs, contentSlugs, problems, keep);

            var site = ChangesOf(template.Site);
            var home = template.Site?.HomePage?.Trim();
            if (!string.IsNullOrEmpty(home) && home != "posts" && !home.StartsWith('/') && !contentSlugs.Contains(Slug(home)) && !facts.ContentSlugs.Contains(Slug(home)))
                problems.Add(new("core.admin.templates.homeMissing", new { name = home }));
            if (template.Site?.PostsPerPage is { } perPage && (perPage < 1 || perPage > 100))
                problems.Add(new("core.admin.templates.perPageRange"));

            return new TemplatePlan
            {
                Theme = theme,
                InstallTheme = theme != null && !facts.ThemeInstalled(theme),
                InstallPlugins = installPlugins,
                PluginContent = pluginContent,
                SiteChanges = site,
                AddMedia = addMedia,
                AddCategories = categories,
                AddTags = tags,
                AddPages = pages,
                AddPosts = posts,
                KeepExisting = keep,
                ReplaceMenus = template.Menus.Keys.ToList(),
                ReplaceWidgetAreas = template.Widgets.Keys.ToList(),
                Problems = problems
            };
        }

        private static List<string> Terms(IEnumerable<TemplateTerm> terms, ISet<string> existing, string kind, List<LocalizedText> problems, List<string> keep)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var added = new List<string>();
            foreach (var term in terms)
            {
                var slug = SlugOf(term);
                if (slug.Length == 0 || !seen.Add(slug))
                {
                    problems.Add(new("core.admin.templates.duplicate", new { name = string.IsNullOrWhiteSpace(term.Name) ? term.Slug : term.Name }));
                    continue;
                }

                if (existing.Contains(slug))
                    keep.Add(kind + ":" + slug);
                else
                    added.Add(slug);
            }
            return added;
        }

        private static List<string> Content(IEnumerable<TemplatePage> items, ISet<string> existing, HashSet<string> seen, List<LocalizedText> problems, List<string> keep)
        {
            var added = new List<string>();
            foreach (var item in items)
            {
                var slug = SlugOf(item);
                if (slug.Length == 0 || !seen.Add(slug))
                {
                    problems.Add(new("core.admin.templates.duplicate", new { name = item.Title }));
                    continue;
                }

                if (existing.Contains(slug))
                    keep.Add("content:" + slug);
                else
                    added.Add(slug);
            }
            return added;
        }

        private static List<TemplateSiteChange> ChangesOf(TemplateSite? site)
        {
            var changes = new List<TemplateSiteChange>();
            if (site == null)
                return changes;

            void Add(string field, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    changes.Add(new(field, value.Trim()));
            }

            Add("name", site.Name);
            Add("tagline", site.Tagline);
            Add("defaultLanguage", site.DefaultLanguage);
            if (site.EnabledLanguages is { Count: > 0 } languages)
                Add("languages", string.Join(", ", languages));
            if (site.PostsPerPage is { } perPage)
                Add("postsPerPage", perPage.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Add("homePage", site.HomePage);
            return changes;
        }
    }
}
