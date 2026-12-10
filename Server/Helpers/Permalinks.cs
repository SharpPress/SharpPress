using System.Globalization;
using System.Text.RegularExpressions;
using SharpPress.Localization;
using SharpPress.Models;

namespace SharpPress.Helpers
{
    public sealed record PermalinkMatch(string? Slug, int? Id, int? Year, int? Month, int? Day);

    public static class Permalinks
    {
        public const int MaxLength = 100;

        public static readonly string[] Presets = { "", "/{slug}", "/{year}/{month}/{slug}", "/{year}/{month}/{day}/{slug}", "/archives/{id}" };

        private static readonly string[] Tokens = { "{year}", "{month}", "{day}", "{slug}", "{id}", "{type}" };

        private static readonly string[] ReservedWords =
        {
            "admin", "api", "login", "logout", "register", "setup", "search", "category", "tag", "author", "assets",
            "page", "blog", "article", "rss.xml", "sitemap.xml", "robots.txt", "shop", "fa"
        };

        private static readonly Regex TokenPattern = new(@"\{[a-z]+\}", RegexOptions.Compiled);
        private static readonly Regex LiteralPattern = new(@"^[a-z0-9_/-]*$", RegexOptions.Compiled);

        private static volatile string _pattern = string.Empty;

        public static string Pattern => _pattern;

        public static void Use(string? pattern)
            => _pattern = Validate(pattern) == null ? pattern ?? string.Empty : string.Empty;

        public static string? Validate(string? pattern, IEnumerable<string>? languages = null)
        {
            var value = pattern ?? string.Empty;
            if (value.Length == 0)
                return null;
            if (value.Length > MaxLength)
                return "core.admin.permalinks.tooLong";
            if (!value.StartsWith('/'))
                return "core.admin.permalinks.badChars";

            var segments = value[1..].Split('/');
            if (segments.Any(segment => segment.Length == 0))
                return "core.admin.permalinks.badChars";

            foreach (var segment in segments)
            {
                if (!segment.Contains('{') && !segment.Contains('}'))
                    continue;

                var tokens = TokenPattern.Matches(segment).Select(match => match.Value).ToList();
                if (tokens.Count != 1 || tokens[0] != segment)
                    return "core.admin.permalinks.tokenSegment";
                if (!Tokens.Contains(tokens[0]))
                    return "core.admin.permalinks.badChars";
            }

            if (!LiteralPattern.IsMatch(TokenPattern.Replace(value, string.Empty)))
                return "core.admin.permalinks.badChars";
            if (!segments[0].Contains('{') && IsReserved(segments[0], languages))
                return "core.admin.permalinks.reserved";
            if (!value.Contains("{slug}") && !value.Contains("{id}"))
                return "core.admin.permalinks.needsSlug";
            return null;
        }

        public static bool IsReserved(string firstSegment, IEnumerable<string>? languages)
            => ReservedWords.Contains(firstSegment, StringComparer.OrdinalIgnoreCase)
               || (languages ?? Array.Empty<string>()).Any(code => string.Equals(code, firstSegment, StringComparison.OrdinalIgnoreCase));

        public static string For(Post post, string? pattern = null)
            => Build(post, pattern ?? Pattern, Uri.EscapeDataString(post.Slug ?? string.Empty));

        public static string Build(Post post, string pattern, string slugText)
        {
            if (pattern.Length == 0)
                return "/" + TypePrefix(post.Type) + "/" + slugText;
            if (post.Type == PostType.Page)
                return "/" + slugText;

            var when = post.PublishedAt ?? post.ScheduledAt ?? post.UpdatedAt;
            return Fill(pattern, when, slugText, post.Id, TypePrefix(post.Type));
        }

        public static string Example(string pattern, DateTime nowUtc)
            => pattern.Length == 0
                ? "/blog/sample-post"
                : Fill(pattern, nowUtc, "sample-post", 123, "blog");

        public static PermalinkMatch? Match(string path, string? pattern = null)
        {
            var value = pattern ?? Pattern;
            var expected = value.Trim('/');
            var actual = path.Trim('/');
            if (value.Length == 0 || expected.Length == 0 || actual.Length == 0)
                return null;

            var expectedParts = expected.Split('/');
            var actualParts = actual.Split('/');
            if (actualParts.Length != expectedParts.Length || actualParts.Any(part => part.Length == 0))
                return null;

            string? slug = null;
            int? id = null, year = null, month = null, day = null;
            for (var i = 0; i < expectedParts.Length; i++)
            {
                var part = expectedParts[i];
                var actualPart = actualParts[i];
                if (!part.StartsWith('{'))
                {
                    if (!string.Equals(part, actualPart, StringComparison.OrdinalIgnoreCase))
                        return null;
                    continue;
                }

                switch (part)
                {
                    case "{slug}":
                        slug = actualPart;
                        break;
                    case "{id}" when IsDigits(actualPart, 0):
                        id = int.Parse(actualPart, CultureInfo.InvariantCulture);
                        break;
                    case "{year}" when IsDigits(actualPart, 4):
                        year = int.Parse(actualPart, CultureInfo.InvariantCulture);
                        break;
                    case "{month}" when IsDigits(actualPart, 2):
                        month = int.Parse(actualPart, CultureInfo.InvariantCulture);
                        break;
                    case "{day}" when IsDigits(actualPart, 2):
                        day = int.Parse(actualPart, CultureInfo.InvariantCulture);
                        break;
                    case "{type}" when actualPart is "blog" or "article" or "page":
                        break;
                    default:
                        return null;
                }
            }

            return new PermalinkMatch(slug, id, year, month, day);
        }

        private static bool IsDigits(string text, int length)
            => text.Length > 0 && text.All(char.IsAsciiDigit) && (length == 0 || text.Length == length);

        private static string Fill(string pattern, DateTime utc, string slugText, int id, string type)
        {
            var when = SiteTime.ToSite(utc);
            return pattern
                .Replace("{year}", when.ToString("yyyy", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{month}", when.ToString("MM", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{day}", when.ToString("dd", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{slug}", slugText, StringComparison.Ordinal)
                .Replace("{id}", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{type}", type, StringComparison.Ordinal);
        }

        private static string TypePrefix(PostType type) => type switch
        {
            PostType.Page => "page",
            PostType.Article => "article",
            _ => "blog"
        };
    }
}
