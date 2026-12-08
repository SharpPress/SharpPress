using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services.Themes;

namespace SharpPress.Pages
{
    public class PostViewModel : PageModel
    {
        private readonly ThemePages _themePages;
        private readonly SharpPress.Services.IPostMetaService _meta;

        private readonly SharpPress.Services.IPostService _posts;
        private readonly SharpPress.Services.General.PostQueries _queries;

        public const int RelatedCount = 3;

        public PostViewModel(ThemePages themePages, SharpPress.Services.IPostMetaService meta, SharpPress.Services.IPostService posts, SharpPress.Services.General.PostQueries queries)
        {
            _themePages = themePages;
            _meta = meta;
            _posts = posts;
            _queries = queries;
        }

        public Post? Post { get; set; }
        public string Html { get; private set; } = string.Empty;

        public async Task<IActionResult> OnGetAsync()
        {
            if (HttpContext.Items.TryGetValue("ResolvedPost", out var resolvedPost) && resolvedPost is Post post)
                Post = post;

            if (Post == null)
                return NotFound();

            var view = _themePages.Create(HttpContext, Post.Title);
            view.Description = Post.Excerpt ?? string.Empty;
            view.Template = Post.Type == PostType.Page ? "page" : "post";
            view.BodyClass = $"page-{Post.Type.ToString().ToLowerInvariant()}";
            var isPage = Post.Type == PostType.Page;
            var categories = isPage ? new List<Category>() : await _posts.GetPostCategoriesAsync(Post.Id);
            var tags = isPage ? new List<Tag>() : await _posts.GetPostTagsAsync(Post.Id);
            view.Post = _themePages.ToThemePost(Post, true, categories, tags);
            view.OgType = isPage ? "website" : "article";
            view.Breadcrumbs = ThemePages.PostBreadcrumbs(view.Site.Name, view.Post);
            if (!isPage)
            {
                var index = await _queries.IndexAsync();
                var (previous, next) = index.Adjacent(Post);
                view.PreviousPost = previous == null ? null : _themePages.ToThemePost(previous, index);
                view.NextPost = next == null ? null : _themePages.ToThemePost(next, index);
                view.Related = index.Related(Post, RelatedCount).Select(related => _themePages.ToThemePost(related, index)).ToList();
            }
            view.Layout = await _meta.GetAsync(Post.Id, ThemePages.LayoutMetaKey) is { Length: > 0 } layout ? layout : "default";

            Html = await _themePages.RenderAsync(view, HttpContext.RequestServices);
            return Page();
        }
    }
}
