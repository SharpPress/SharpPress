using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    public class WidgetsModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly WidgetStore _store;
        private readonly WidgetRegistry _registry;
        private readonly MenuStore _menus;

        public WidgetsModel(IUserService userService, WidgetStore store, WidgetRegistry registry, MenuStore menus)
        {
            _userService = userService;
            _store = store;
            _registry = registry;
            _menus = menus;
        }

        public IReadOnlyList<string> Regions { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<WidgetType> Types => _registry.Types;
        public IReadOnlyList<string> MenuLocations => _menus.Locations();

        public IReadOnlyList<WidgetInstance> WidgetsIn(string region) => _store.Get(region);

        public WidgetType? TypeOf(WidgetInstance widget) => _registry.Find(widget.Type);

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Regions = _store.Regions();
            return Page();
        }

        public Task<IActionResult> OnPostAddAsync(string region, string type)
            => Run(region, () => _store.Add(region, type), "Widget added.");

        public Task<IActionResult> OnPostSaveAsync(string region, string id, string? title)
        {
            var settings = Request.Form.Keys
                .Where(key => key.StartsWith("setting.", StringComparison.Ordinal))
                .ToDictionary(key => key["setting.".Length..], key => Request.Form[key].ToString());
            return Run(region, () => _store.Update(region, id, title ?? string.Empty, settings), "Widget saved.");
        }

        public Task<IActionResult> OnPostMoveAsync(string region, string id, int offset)
            => Run(region, () => _store.Move(region, id, Math.Sign(offset)), null);

        public Task<IActionResult> OnPostRemoveAsync(string region, string id)
            => Run(region, () => _store.Remove(region, id), "Widget removed.");

        private async Task<IActionResult> Run(string region, Func<string?> action, string? success)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (!_store.Regions().Contains(region, StringComparer.OrdinalIgnoreCase))
            {
                TempData["FlashError"] = "The active theme has no region with that name.";
                return RedirectToPage();
            }

            var error = action();
            if (error != null)
                TempData["FlashError"] = error;
            else if (success != null)
                TempData["Flash"] = success;

            return Redirect($"/admin/appearance/widgets#region-{region}");
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
