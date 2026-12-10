using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Services.General;
using SharpPress.Services.Themes;

namespace SharpPress.Pages
{
    public sealed record ArchiveMatch(ThemeArchive Archive, IReadOnlyList<Post> Posts, string BasePath, string Query);

    public class ArchiveModel : PageModel
    {
        public const int MaxQueryLength = 100;

        private readonly PostQueries _queries;
        private readonly ThemePages _themePages;

        public ArchiveModel(PostQueries queries, ThemePages themePages)
        {
            _queries = queries;
            _themePages = themePages;
        }

        public string Html { get; private set; } = string.Empty;

        public static ArchiveMatch? Find(PostIndex index, string kind, string slug, string? query)
        {
            switch (kind)
            {
                case "category":
                    var category = index.Category(slug);
                    return category == null ? null : Match("category", category.Name, category.Description, index.InCategory(category.Id), ThemePages.CategoryLink(category.Slug));
                case "tag":
                    var tag = index.Tag(slug);
                    return tag == null ? null : Match("tag", tag.Name, string.Empty, index.WithTag(tag.Id), ThemePages.TagLink(tag.Slug));
                case "author":
                    var author = index.Author(slug);
                    return author == null ? null : Match("author", author, string.Empty, index.ByAuthor(author), ThemePages.AuthorLink(author));
                case "search":
                    var term = (query ?? string.Empty).Trim();
                    if (term.Length > MaxQueryLength)
                        term = term[..MaxQueryLength];
                    var results = index.Search(term);
                    return new ArchiveMatch(new ThemeArchive { Kind = "search", Name = term, Query = term, Total = results.Count }, results, "/search", term.Length == 0 ? string.Empty : "q=" + Uri.EscapeDataString(term));
                default:
                    return null;
            }
        }

        private static ArchiveMatch Match(string kind, string name, string description, IReadOnlyList<Post> posts, string path)
            => new(new ThemeArchive { Kind = kind, Name = name, Description = description, Total = posts.Count }, posts, path, string.Empty);

        public async Task<IActionResult> OnGetAsync()
        {
            var kind = HttpContext.Items[SlugRoutingMiddleware.ArchiveKindKey] as string ?? string.Empty;
            var slug = HttpContext.Items[SlugRoutingMiddleware.ArchiveSlugKey] as string ?? string.Empty;
            var index = await _queries.IndexAsync();
            var match = Find(index, kind, slug, Request.Query["q"]);
            var view = _themePages.Create(HttpContext, string.Empty);
            var perPage = HomeModel.PerPage(view, HomeModel.SitePerPage(HttpContext.RequestServices));
            var requested = ThemePager.Parse(Request.Query["page"]);

            if (match == null || ThemePager.IsOutOfRange(requested, perPage, match.Posts.Count))
            {
                Html = await _themePages.RenderNotFoundAsync(HttpContext);
                return Page();
            }

            var archive = match.Archive;
            view.Archive = archive;
            view.Pager = new ThemePager(requested, perPage, match.Posts.Count, match.BasePath, match.Query);
            view.Title = archive.Kind == "search"
                ? (archive.Query.Length == 0 ? view.T("theme.search.title") : view.T("theme.search.resultsFor", new { query = archive.Query }))
                : archive.Name;
            view.Description = archive.Description;
            view.Template = archive.Kind == "search" && _themePages.HasTemplate("search", view.ThemeId) ? "search"
                : _themePages.HasTemplate("archive", view.ThemeId) ? "archive"
                : "home";
            view.BodyClass = $"page-archive page-{archive.Kind}";
            view.Breadcrumbs = new[] { new ThemeLink(view.Site.Name, "/"), new ThemeLink(view.Title, match.BasePath) };
            if (archive.Kind == "search")
            {
                view.Robots = "noindex,follow";
                view.CanonicalUrl = view.Absolute(view.PathBase + "/search");
            }
            view.Posts = match.Posts.Skip(view.Pager.Skip).Take(perPage).Select(post => _themePages.ToThemePost(post, index)).ToList();
            Html = await _themePages.RenderAsync(view, HttpContext.RequestServices);
            return Page();
        }
    }
}
