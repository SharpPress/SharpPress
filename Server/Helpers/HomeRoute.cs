using SharpPress.Models;

namespace SharpPress.Helpers
{
    public static class HomeRoute
    {
        public const string PagePath = "/Home";

        public static bool ShouldShowHomePage(string? requestPath, string publicRoot)
            => requestPath == "/"
               && !File.Exists(Path.Combine(publicRoot, "index.php"))
               && !File.Exists(Path.Combine(publicRoot, "index.html"));

        public static (string? Path, string? Slug) Choice(string? homePage)
        {
            var value = (homePage ?? string.Empty).Trim();
            if (value.Length == 0 || string.Equals(value, "posts", StringComparison.OrdinalIgnoreCase))
                return (null, null);

            if (value.StartsWith('/'))
            {
                var safe = value.Length > 1 && value.Length <= 200 && !value.StartsWith("//") && !value.Contains('\\') && !value.Contains('?') && !value.Contains('#')
                           && Uri.IsWellFormedUriString(value, UriKind.Relative);
                return safe ? (value.TrimEnd('/'), null) : (null, null);
            }

            return (null, value);
        }

        public static string LinkFor(Post post)
        {
            var prefix = post.Type switch
            {
                PostType.Page => "page",
                PostType.Article => "article",
                _ => "blog"
            };

            return $"/{prefix}/{Uri.EscapeDataString(post.Slug ?? "")}";
        }
    }
}
