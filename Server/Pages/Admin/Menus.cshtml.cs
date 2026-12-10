using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Helpers;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    public sealed record MenuSource(string Label, string Url);

    public class MenusModel : PageModel
    {
        public const int MaxPostSources = 50;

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
        public IReadOnlyList<MenuSource> PageSources { get; private set; } = Array.Empty<MenuSource>();
        public IReadOnlyList<MenuSource> PostSources { get; private set; } = Array.Empty<MenuSource>();
        public IReadOnlyList<MenuSource> CategorySources { get; private set; } = Array.Empty<MenuSource>();
        public IReadOnlyDictionary<string, int> ItemCounts { get; private set; } = new Dictionary<string, int>();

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
            ItemCounts = Locations.ToDictionary(item => item, item => MenuStore.CountItems(_menus.Get(item)), StringComparer.OrdinalIgnoreCase);
            await LoadSourcesAsync();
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
            var depths = Request.Form["depth"];
            var rows = new List<MenuRow>();
            for (var i = 0; i < labels.Count; i++)
            {
                var depth = i < depths.Count && int.TryParse(depths[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
                rows.Add(new MenuRow(labels[i] ?? string.Empty, i < urls.Count ? urls[i] ?? string.Empty : string.Empty, depth));
            }

            var errors = _menus.Save(location, rows);
            if (errors.Count > 0)
                TempData["FlashError"] = string.Join(" ", errors.Take(5).Select(error => error.In(T)));
            else
                TempData["Flash"] = T.Get("core.admin.menus.saved", new { name = LocationLabel(T, location) });

            return RedirectToPage(new { location });
        }

        public static List<MenuRow> Flatten(IEnumerable<MenuItem> items, int depth = 0)
            => items.SelectMany(item => new[] { new MenuRow(item.Label, item.Url, depth) }
                .Concat(Flatten(item.Children, depth + 1))).ToList();

        private async Task LoadSourcesAsync()
        {
            var published = await _posts.GetPublishedPostsAsync();
            PageSources = published.Where(post => post.Type == PostType.Page)
                .OrderBy(post => post.Title)
                .Select(post => new MenuSource(post.Title, HomeRoute.LinkFor(post)))
                .ToList();
            PostSources = published.Where(post => post.Type != PostType.Page)
                .OrderByDescending(post => post.PublishedAt ?? post.CreatedAt)
                .Take(MaxPostSources)
                .Select(post => new MenuSource(post.Title, HomeRoute.LinkFor(post)))
                .ToList();
            CategorySources = (await _taxonomy.GetAllCategoriesAsync())
                .OrderBy(category => category.Name)
                .Select(category => new MenuSource(category.Name, SharpPress.Services.Themes.ThemePages.CategoryLink(category.Slug)))
                .ToList();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
