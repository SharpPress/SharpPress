using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Pages.Admin
{
    public class TemplatesModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly TemplateStore _store;

        public TemplatesModel(IUserService userService, TemplateStore store)
        {
            _userService = userService;
            _store = store;
        }

        public IReadOnlyList<SiteTemplate> Templates { get; private set; } = Array.Empty<SiteTemplate>();
        public IReadOnlyList<SiteTemplate> Shown { get; private set; } = Array.Empty<SiteTemplate>();
        public StoreGridView Grid { get; private set; } = new("/admin/templates", "template-store", string.Empty, 1, 1, 0, 0);
        public const int PerPage = 6;
        public string? ErrorMessage { get; private set; }

        public bool IsIncompatible(SiteTemplate template) => _store.IsIncompatible(template);

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnGetAsync()
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            try
            {
                Templates = await _store.ListAsync(HttpContext.RequestAborted);
                (Shown, Grid) = StoreGrid.Apply(Templates, Request.Query["s"], Request.Query["paged"], PerPage,
                    template => StoreGrid.Texts(template.Name, template.Description, template.Author, template.Translations).Concat(template.Labels), Request.PathBase + "/admin/templates", "template-store");
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
            {
                ErrorMessage = T["core.admin.templates.loadFailed"];
            }

            return Page();
        }

        public async Task<IActionResult> OnPostApplyAsync(string id)
        {
            var admin = await AdminAsync();
            if (admin == null)
                return RedirectToPage("/Login");

            var result = await _store.ApplyAsync(id, admin.Username, HttpContext.RequestAborted);
            if (!result.Succeeded)
            {
                TempData["FlashError"] = string.Join(" ", result.Errors.Take(5).Select(error => error.In(T)));
                return RedirectToPage();
            }

            TempData["Flash"] = T["core.admin.templates.applied"];
            return result.NeedsSetup ? Redirect(Request.PathBase + "/admin/setup") : Redirect(Request.PathBase + "/admin");
        }

        private async Task<User?> AdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }
    }
}
