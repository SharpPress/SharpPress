using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Pages
{
    public class HomeModel : PageModel
    {
        private readonly IPostService _postService;
        private readonly ThemePages _themePages;

        public HomeModel(IPostService postService, ThemePages themePages)
        {
            _postService = postService;
            _themePages = themePages;
        }

        public string Html { get; private set; } = string.Empty;

        public async Task OnGetAsync()
        {
            var posts = (await _postService.GetPublishedPostsAsync())
                .Where(p => p.Type != PostType.Page)
                .OrderByDescending(p => p.PublishedAt)
                .Take(20)
                .ToList();

            var view = _themePages.Create(HttpContext, string.Empty);
            view.Title = view.Site.Name;
            view.Description = view.Site.Description;
            view.Template = "home";
            view.BodyClass = "page-home";
            view.Posts = posts.Select(post => _themePages.ToThemePost(post, false)).ToList();
            Html = await _themePages.RenderAsync(view, HttpContext.RequestServices);
        }
    }
}
