using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Helpers;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    public class MenusModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly MenuStore _menus;
        private readonly IPostService _posts;
        private readonly ITaxonomyService _taxonomy;

        public MenusModel(IUserService userService, MenuStore menus, IPostService posts, ITaxonomyService taxonomy)
        {
            _userService = userService;
            _menus = menus;
            _posts = posts;
            _taxonomy = taxonomy;
        }

        public IReadOnlyList<string> Locations { get; private set; } = Array.Empty<string>();
        public string Location { get; private set; } = "primary";
        public List<MenuRow> Rows { get; private set; } = new();
        public List<(string Group, string Label, string Url)> Suggestions { get; private set; } = new();

        public static string LocationLabel(SharpPress.Localization.ITranslator t, string location)
            => t.Has("core.admin.menus.location." + location) ? t["core.admin.menus.location." + location] : ThemeManager.LayoutLabel(location);

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnGetAsync(string? location)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Locations = _menus.Locations();
            Location = Locations.FirstOrDefault(item => string.Equals(item, location, StringComparison.OrdinalIgnoreCase)) ?? Locations[0];
            Rows = Flatten(_menus.Get(Location));
            await LoadSuggestionsAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string location)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (!_menus.Locations().Contains(location, StringComparer.OrdinalIgnoreCase))
                return RedirectToPage();

            var labels = Request.Form["label"];
            var urls = Request.Form["url"];
            var levels = Request.Form["level"];
            var rows = new List<MenuRow>();
            for (var i = 0; i < labels.Count; i++)
                rows.Add(new MenuRow(labels[i] ?? string.Empty, i < urls.Count ? urls[i] ?? string.Empty : string.Empty, i < levels.Count && levels[i] == "child"));

            var errors = _menus.Save(location, rows);
            if (errors.Count > 0)
                TempData["FlashError"] = string.Join(" ", errors.Take(5).Select(error => error.In(T)));
            else
                TempData["Flash"] = T.Get("core.admin.menus.saved", new { name = LocationLabel(T, location) });

            return RedirectToPage(new { location });
        }

        public static List<MenuRow> Flatten(IEnumerable<MenuItem> items)
            => items.SelectMany(item => new[] { new MenuRow(item.Label, item.Url, false) }
                .Concat(item.Children.Select(child => new MenuRow(child.Label, child.Url, true)))).ToList();

        private async Task LoadSuggestionsAsync()
        {
            Suggestions.Add(("core.admin.menus.groupSite", "core.admin.menus.home", "/"));
            foreach (var post in (await _posts.GetPublishedPostsAsync()).OrderBy(post => post.Title).Take(200))
                Suggestions.Add((post.Type == PostType.Page ? "core.admin.menus.groupPages" : "core.admin.nav.posts", post.Title, HomeRoute.LinkFor(post)));
            foreach (var category in (await _taxonomy.GetAllCategoriesAsync()).OrderBy(category => category.Name))
                Suggestions.Add(("core.admin.nav.categories", category.Name, $"/category/{category.Slug}"));
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
