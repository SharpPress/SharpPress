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

        public PostViewModel(ThemePages themePages, SharpPress.Services.IPostMetaService meta)
        {
            _themePages = themePages;
            _meta = meta;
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
            view.Post = _themePages.ToThemePost(Post, true);
            view.Layout = await _meta.GetAsync(Post.Id, ThemePages.LayoutMetaKey) is { Length: > 0 } layout ? layout : "default";
            if (!string.IsNullOrEmpty(Post.FeaturedImage))
                view.Head = $"<meta property=\"og:image\" content=\"{System.Net.WebUtility.HtmlEncode(Post.FeaturedImage)}\" />" + view.Head;

            Html = await _themePages.RenderAsync(view, HttpContext.RequestServices);
            return Page();
        }
    }
}
