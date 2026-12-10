using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Services.General;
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
            if (!ResolvePost())
                return NotFound();

            return await RenderAsync(wrongPassword: false);
        }

        public async Task<IActionResult> OnPostAsync(string? password)
        {
            if (!ResolvePost())
                return NotFound();

            if (!PostPasswords.IsProtected(Post!))
                return Redirect(Request.PathBase.Value + OriginalPath());

            var auth = HttpContext.RequestServices.GetRequiredService<SharpPress.Services.IAuthenticationService>();
            if (string.IsNullOrEmpty(password) || !auth.VerifyPassword(password, Post!.Password))
                return await RenderAsync(wrongPassword: true);

            var protection = HttpContext.RequestServices.GetRequiredService<IDataProtectionProvider>();
            Response.Cookies.Append(PostPasswords.CookieName(Post.Id), PostPasswords.Seal(protection, Post), new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                MaxAge = TimeSpan.FromDays(10),
                Path = (Request.PathBase.Value ?? string.Empty) + "/"
            });
            return Redirect(Request.PathBase.Value + OriginalPath());
        }

        private bool ResolvePost()
        {
            if (HttpContext.Items.TryGetValue("ResolvedPost", out var resolvedPost) && resolvedPost is Post post)
                Post = post;
            return Post != null;
        }

        private string OriginalPath() => HttpContext.Items[SlugRoutingMiddleware.OriginalPathKey] as string ?? "/";

        private async Task<IActionResult> RenderAsync(bool wrongPassword)
        {
            var post = Post!;
            var protection = HttpContext.RequestServices.GetRequiredService<IDataProtectionProvider>();
            var locked = PostPasswords.IsProtected(post)
                && (wrongPassword || !PostPasswords.IsUnlocked(protection, post, Request.Cookies[PostPasswords.CookieName(post.Id)]));

            var view = _themePages.Create(HttpContext, post.Title);
            view.Description = locked ? string.Empty : post.Excerpt ?? string.Empty;
            view.Template = post.Type == PostType.Page ? "page" : "post";
            view.BodyClass = $"page-{post.Type.ToString().ToLowerInvariant()}";
            var isPage = post.Type == PostType.Page;
            var categories = isPage ? new List<Category>() : await _posts.GetPostCategoriesAsync(post.Id);
            var tags = isPage ? new List<Tag>() : await _posts.GetPostTagsAsync(post.Id);
            view.Post = _themePages.ToThemePost(post, !locked, categories, tags);
            view.OgType = isPage ? "website" : "article";
            view.Breadcrumbs = ThemePages.PostBreadcrumbs(view.Site.Name, view.Post);
            if (!isPage)
            {
                var index = await _queries.IndexAsync();
                var (previous, next) = index.Adjacent(post);
                view.PreviousPost = previous == null ? null : _themePages.ToThemePost(previous, index);
                view.NextPost = next == null ? null : _themePages.ToThemePost(next, index);
                view.Related = index.Related(post, RelatedCount).Select(related => _themePages.ToThemePost(related, index)).ToList();
            }
            view.Layout = await _meta.GetAsync(post.Id, ThemePages.LayoutMetaKey) is { Length: > 0 } layout ? layout : "default";

            if (locked)
            {
                var translator = HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();
                view.Post.Content = PasswordForm(translator, wrongPassword);
                view.Title = translator.Get("core.public.protected.titlePrefix", new { title = post.Title });
                view.Robots = "noindex,nofollow";
            }
            if (HttpContext.Items.ContainsKey(SlugRoutingMiddleware.PreviewKey))
                view.Robots = "noindex,nofollow";

            var barTranslator = HttpContext.RequestServices.GetService<SharpPress.Localization.ITranslator>();
            if (barTranslator != null)
                view.AdminBarHtml = AdminBar.Html(view, barTranslator);

            Html = await _themePages.RenderAsync(view, HttpContext.RequestServices);
            return Page();
        }

        private string PasswordForm(SharpPress.Localization.ITranslator translator, bool wrongPassword)
        {
            var encoder = System.Text.Encodings.Web.HtmlEncoder.Default;
            var token = HttpContext.RequestServices.GetService<IAntiforgery>()?.GetAndStoreTokens(HttpContext).RequestToken ?? string.Empty;
            var error = wrongPassword ? $"<p role=\"alert\">{encoder.Encode(translator["core.public.protected.wrong"])}</p>" : string.Empty;
            return $"<form method=\"post\" class=\"sp-post-password\"><p>{encoder.Encode(translator["core.public.protected.intro"])}</p>{error}"
                + $"<label for=\"sp-post-password\">{encoder.Encode(translator["core.public.protected.label"])}</label>"
                + "<input type=\"password\" id=\"sp-post-password\" name=\"password\" required autocomplete=\"current-password\" />"
                + $"<input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"{encoder.Encode(token)}\" />"
                + $"<button type=\"submit\">{encoder.Encode(translator["core.public.protected.submit"])}</button></form>";
        }
    }
}
