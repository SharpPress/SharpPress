using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Middlewares;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Themes;

namespace SharpPress.Pages
{
    public class HomeModel : PageModel
    {
        public const int DefaultPerPage = 10;

        private readonly PostQueries _queries;
        private readonly ThemePages _themePages;

        public HomeModel(PostQueries queries, ThemePages themePages)
        {
            _queries = queries;
            _themePages = themePages;
        }

        public string Html { get; private set; } = string.Empty;

        public static int SitePerPage(IServiceProvider services)
            => services.GetService<ConfigManager>()?.Config.SiteSettings?.General?.PostsPerPage ?? 0;

        public static int PerPage(ThemeView view, int sitePerPage)
        {
            if (sitePerPage > 0)
                return Math.Min(sitePerPage, 50);
            return int.TryParse(view.Setting("postsPerPage"), NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0 ? Math.Min(count, 50) : DefaultPerPage;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            var index = await _queries.IndexAsync();
            var view = _themePages.Create(HttpContext, string.Empty);
            var perPage = PerPage(view, SitePerPage(HttpContext.RequestServices));
            var requested = ThemePager.Parse(Request.Query["page"]);

            if (ThemePager.IsOutOfRange(requested, perPage, index.Listed.Count))
            {
                Html = await _themePages.RenderNotFoundAsync(HttpContext);
                return Page();
            }

            var postsTitle = HttpContext.Items.TryGetValue(SlugRoutingMiddleware.PostsPageTitleKey, out var title) ? title as string : null;
            var basePath = postsTitle == null ? "/" : HttpContext.Items[SlugRoutingMiddleware.OriginalPathKey] as string ?? "/";
            view.Pager = new ThemePager(requested, perPage, index.Listed.Count, basePath);
            view.Title = postsTitle ?? view.Site.Name;
            view.Description = view.Site.Description;
            view.Template = "home";
            view.BodyClass = "page-home";
            view.Posts = index.Listed.Skip(view.Pager.Skip).Take(perPage).Select(post => _themePages.ToThemePost(post, index)).ToList();
            Html = await _themePages.RenderAsync(view, HttpContext.RequestServices);
            return Page();
        }
    }
}
