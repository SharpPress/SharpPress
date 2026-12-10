using System.Globalization;
using System.Xml.Linq;
using SharpPress.Services.General;
using SharpPress.Services.Themes;

namespace SharpPress.Helpers
{
    public static class SitemapBuilder
    {
        public static readonly XNamespace Namespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

        public static readonly string[] DisallowedPaths = { "/admin", "/api", "/login", "/register", "/logout", "/setup", "/search" };

        public static XElement Build(string baseUrl, PostIndex index, IEnumerable<string> staticPaths)
        {
            var root = baseUrl.TrimEnd('/');
            var entries = new List<(string Path, DateTime? Modified)>();
            entries.AddRange(staticPaths.Select(path => (path, index.Listed.Count > 0 && path == "/" ? (DateTime?)index.Listed[0].UpdatedAt : null)));
            entries.AddRange(index.Published.Where(post => !PostPasswords.IsProtected(post)).Select(post => (HomeRoute.LinkFor(post), (DateTime?)post.UpdatedAt)));
            entries.AddRange(index.CategoriesWithPosts().Select(item => (ThemePages.CategoryLink(item.Category.Slug), (DateTime?)item.Latest.UpdatedAt)));
            entries.AddRange(index.TagsWithPosts().Select(item => (ThemePages.TagLink(item.Tag.Slug), (DateTime?)item.Latest.UpdatedAt)));
            entries.AddRange(index.Authors().Select(item => (ThemePages.AuthorLink(item.Author), (DateTime?)item.Latest.UpdatedAt)));

            return new XElement(Namespace + "urlset",
                entries.Where(entry => !IsDisallowed(entry.Path))
                    .GroupBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(group => Url(root, group.Key, group.First().Modified)));
        }

        public static bool IsDisallowed(string path)
            => DisallowedPaths.Any(blocked => string.Equals(path, blocked, StringComparison.OrdinalIgnoreCase) || path.StartsWith(blocked + "/", StringComparison.OrdinalIgnoreCase));

        public static string Robots(string baseUrl, bool discourage = false)
            => discourage
                ? "User-agent: *\nDisallow: /\n"
                : "User-agent: *\n"
               + string.Concat(DisallowedPaths.Select(path => $"Disallow: {path}\n"))
               + "Allow: /\n\n"
               + $"Sitemap: {baseUrl.TrimEnd('/')}/sitemap.xml\n";

        private static XElement Url(string root, string path, DateTime? modified)
        {
            var url = new XElement(Namespace + "url", new XElement(Namespace + "loc", root + (path.StartsWith('/') ? path : "/" + path)));
            if (modified.HasValue)
                url.Add(new XElement(Namespace + "lastmod", SeoBuilder.IsoTime(modified.Value)));
            return url;
        }
    }
}
