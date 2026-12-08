using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SharpPress.Services.Themes
{
    public static class SeoBuilder
    {
        public const string StructuredDataKey = "structuredData";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            Encoder = JavaScriptEncoder.Default,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        public static string Head(ThemeView view)
        {
            var html = new StringBuilder();
            var title = string.IsNullOrEmpty(view.Title) ? view.Site.Name : view.Title;
            var description = Description(view);
            var canonical = view.CanonicalUrl;
            var image = view.Image;

            if (description.Length > 0)
                Meta(html, "name", "description", description);
            Meta(html, "name", "robots", view.Robots);
            if (view.StatusCode < 400)
                Link(html, "canonical", canonical);
            if (view.Pager?.PrevUrl is { } prev)
                Link(html, "prev", view.Absolute(view.PathBase + prev));
            if (view.Pager?.NextUrl is { } next)
                Link(html, "next", view.Absolute(view.PathBase + next));

            foreach (var alternate in view.Alternates)
                html.Append("<link rel=\"alternate\" hreflang=\"").Append(Encode(alternate.Code)).Append("\" href=\"").Append(Encode(alternate.Url)).Append("\" />\n");

            Meta(html, "property", "og:site_name", view.Site.Name);
            Meta(html, "property", "og:type", view.OgType);
            Meta(html, "property", "og:title", title);
            if (description.Length > 0)
                Meta(html, "property", "og:description", description);
            Meta(html, "property", "og:url", canonical);
            Meta(html, "property", "og:locale", OgLocale(view.Lang));
            if (image.Length > 0)
                Meta(html, "property", "og:image", image);

            if (view.Post is { } post && view.OgType == "article")
            {
                if (post.PublishedAt.HasValue)
                    Meta(html, "property", "article:published_time", IsoTime(post.PublishedAt.Value));
                if (post.UpdatedAt.HasValue)
                    Meta(html, "property", "article:modified_time", IsoTime(post.UpdatedAt.Value));
                if (post.Author.Length > 0)
                    Meta(html, "property", "article:author", post.Author);
                foreach (var category in post.Categories.Take(1))
                    Meta(html, "property", "article:section", category.Label);
                foreach (var tag in post.Tags)
                    Meta(html, "property", "article:tag", tag.Label);
            }

            Meta(html, "name", "twitter:card", image.Length > 0 ? "summary_large_image" : "summary");
            Meta(html, "name", "twitter:title", title);
            if (description.Length > 0)
                Meta(html, "name", "twitter:description", description);
            if (image.Length > 0)
                Meta(html, "name", "twitter:image", image);

            html.Append("<link rel=\"alternate\" type=\"application/rss+xml\" title=\"").Append(Encode(view.Site.Name)).Append("\" href=\"").Append(Encode(view.Absolute("/rss.xml"))).Append("\" />\n");

            if (view.StatusCode < 400)
                html.Append("<script type=\"application/ld+json\">").Append(StructuredJson(view)).Append("</script>\n");

            return html.ToString();
        }

        public static string Description(ThemeView view)
        {
            var text = view.Description.Length > 0 ? view.Description : view.Post?.Excerpt is { Length: > 0 } excerpt ? excerpt : view.Site.Description;
            text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", " ");
            text = System.Text.RegularExpressions.Regex.Replace(text, "\\s+", " ").Trim();
            return text.Length <= 160 ? text : text[..157].TrimEnd() + "...";
        }

        public static string StructuredJson(ThemeView view)
            => JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org",
                ["@graph"] = view.StructuredDataFilter(Graph(view)).Select(Prune).ToList()
            }, JsonOptions);

        private static object? Prune(object? value)
        {
            switch (value)
            {
                case System.Collections.IDictionary map:
                    return map.Keys.Cast<object>()
                        .Where(key => map[key] != null)
                        .ToDictionary(key => Convert.ToString(key, CultureInfo.InvariantCulture) ?? string.Empty, key => Prune(map[key]));
                case System.Collections.IEnumerable items when value is not string:
                    return items.Cast<object?>().Where(item => item != null).Select(Prune).ToList();
                default:
                    return value;
            }
        }

        public static IList<object> Graph(ThemeView view)
        {
            var siteId = view.Absolute("/") + "#website";
            var organizationId = view.Absolute("/") + "#organization";
            var graph = new List<object>
            {
                new Dictionary<string, object?>
                {
                    ["@type"] = "WebSite",
                    ["@id"] = siteId,
                    ["name"] = view.Site.Name,
                    ["description"] = NullIfEmpty(view.Site.Description),
                    ["url"] = view.Absolute("/"),
                    ["inLanguage"] = view.Lang,
                    ["publisher"] = new Dictionary<string, object?> { ["@id"] = organizationId },
                    ["potentialAction"] = new Dictionary<string, object?>
                    {
                        ["@type"] = "SearchAction",
                        ["target"] = view.Absolute("/search") + "?q={search_term_string}",
                        ["query-input"] = "required name=search_term_string"
                    }
                },
                new Dictionary<string, object?>
                {
                    ["@type"] = "Organization",
                    ["@id"] = organizationId,
                    ["name"] = view.Site.Name,
                    ["url"] = view.Absolute("/"),
                    ["logo"] = NullIfEmpty(view.Absolute(view.Site.Logo))
                }
            };

            if (view.Post is { } post)
            {
                var isArticle = view.OgType == "article";
                graph.Add(new Dictionary<string, object?>
                {
                    ["@type"] = isArticle ? "BlogPosting" : "WebPage",
                    ["@id"] = view.CanonicalUrl + "#main",
                    ["headline"] = isArticle ? post.Title : null,
                    ["name"] = isArticle ? null : post.Title,
                    ["description"] = NullIfEmpty(Description(view)),
                    ["url"] = view.CanonicalUrl,
                    ["mainEntityOfPage"] = view.CanonicalUrl,
                    ["image"] = NullIfEmpty(view.Absolute(post.Image)),
                    ["datePublished"] = post.PublishedAt.HasValue ? IsoTime(post.PublishedAt.Value) : null,
                    ["dateModified"] = post.UpdatedAt.HasValue ? IsoTime(post.UpdatedAt.Value) : null,
                    ["inLanguage"] = view.Lang,
                    ["isPartOf"] = new Dictionary<string, object?> { ["@id"] = siteId },
                    ["author"] = isArticle && post.Author.Length > 0
                        ? new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = post.Author, ["url"] = NullIfEmpty(view.Absolute(post.AuthorUrl)) }
                        : null,
                    ["publisher"] = isArticle ? new Dictionary<string, object?> { ["@id"] = organizationId } : null,
                    ["keywords"] = isArticle && post.Tags.Count > 0 ? string.Join(", ", post.Tags.Select(tag => tag.Label)) : null,
                    ["articleSection"] = isArticle ? post.Categories.FirstOrDefault()?.Label : null
                });
            }
            else if (view.Archive != null || view.Template == "home")
            {
                graph.Add(new Dictionary<string, object?>
                {
                    ["@type"] = view.Archive?.Kind == "search" ? "SearchResultsPage" : "CollectionPage",
                    ["@id"] = view.CanonicalUrl + "#main",
                    ["name"] = string.IsNullOrEmpty(view.Title) ? view.Site.Name : view.Title,
                    ["url"] = view.CanonicalUrl,
                    ["inLanguage"] = view.Lang,
                    ["isPartOf"] = new Dictionary<string, object?> { ["@id"] = siteId }
                });
            }

            if (view.Breadcrumbs.Count > 1)
            {
                graph.Add(new Dictionary<string, object?>
                {
                    ["@type"] = "BreadcrumbList",
                    ["itemListElement"] = view.Breadcrumbs.Select((crumb, index) => new Dictionary<string, object?>
                    {
                        ["@type"] = "ListItem",
                        ["position"] = index + 1,
                        ["name"] = crumb.Label,
                        ["item"] = view.Absolute(view.PathBase + crumb.Url)
                    }).ToList()
                });
            }

            foreach (var item in view.StructuredData)
                graph.Add(item);

            if (view.Data.TryGetValue(StructuredDataKey, out var extra) && extra != null)
            {
                if (extra is IEnumerable<object> many && extra is not string && extra is not System.Collections.IDictionary)
                    graph.AddRange(many.Where(item => item is not string));
                else if (extra is not string)
                    graph.Add(extra);
            }

            return graph;
        }

        public static string OgLocale(string lang)
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo(lang);
                var specific = culture.IsNeutralCulture ? CultureInfo.CreateSpecificCulture(culture.Name) : culture;
                return string.IsNullOrEmpty(specific.Name) || !specific.Name.Contains('-') ? "en_US" : specific.Name.Replace('-', '_');
            }
            catch (CultureNotFoundException)
            {
                return "en_US";
            }
        }

        public static string IsoTime(DateTime value)
            => DateTime.SpecifyKind(value, value.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : value.Kind).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        private static object? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

        private static string Encode(string value) => WebUtility.HtmlEncode(value);

        private static void Meta(StringBuilder html, string attribute, string name, string content)
            => html.Append("<meta ").Append(attribute).Append("=\"").Append(Encode(name)).Append("\" content=\"").Append(Encode(content)).Append("\" />\n");

        private static void Link(StringBuilder html, string rel, string href)
            => html.Append("<link rel=\"").Append(rel).Append("\" href=\"").Append(Encode(href)).Append("\" />\n");
    }
}
