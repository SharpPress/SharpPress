using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Pages.Admin
{
    public sealed class TemplateSummary
    {
        public string Name { get; set; } = string.Empty;
        public List<string> Installed { get; set; } = new();
        public int Media { get; set; }
        public int Categories { get; set; }
        public int Tags { get; set; }
        public int Pages { get; set; }
        public int Posts { get; set; }
        public int Kept { get; set; }
        public List<string> Problems { get; set; } = new();
        public bool NeedsSetup { get; set; }

        public static TemplateSummary Create(SiteTemplate template, TemplatePlan plan, TemplateApplyResult result, SharpPress.Localization.ITranslator translator) => new()
        {
            Name = template.LocalName,
            Installed = result.Installed.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Media = plan.AddMedia.Count,
            Categories = plan.AddCategories.Count,
            Tags = plan.AddTags.Count,
            Pages = plan.AddPages.Count,
            Posts = plan.AddPosts.Count,
            Kept = plan.KeepExisting.Count,
            Problems = result.Errors.Select(error => error.In(translator)).Distinct().Take(TemplatePreviewModel.MaxProblems).ToList(),
            NeedsSetup = result.NeedsSetup
        };
    }

    public class TemplatePreviewModel : PageModel
    {
        public const string SummaryKey = "TemplateSummary";
        public const int MaxProblems = 12;

        private readonly IUserService _userService;
        private readonly TemplateStore _store;

        public TemplatePreviewModel(IUserService userService, TemplateStore store)
        {
            _userService = userService;
            _store = store;
        }

        public SiteTemplate? Template { get; private set; }
        public TemplatePlan? Plan { get; private set; }
        public TemplateSummary? Summary { get; private set; }
        public string? ErrorMessage { get; private set; }
        public bool Incompatible { get; private set; }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnGetAsync(string id)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            if (TempData[SummaryKey] is string stored)
            {
                Summary = JsonSerializer.Deserialize<TemplateSummary>(stored);
                return Page();
            }

            if (!await LoadAsync(id))
                return Page();

            Plan = await _store.PlanAsync(Template!);
            return Page();
        }

        public async Task<IActionResult> OnPostApplyAsync(string id)
        {
            var admin = await AdminAsync();
            if (admin == null)
                return RedirectToPage("/Login");

            if (!await LoadAsync(id) || Incompatible)
                return Page();

            var plan = await _store.PlanAsync(Template!);
            var result = new TemplateApplyResult();
            await _store.ApplyAsync(Template!, admin.Username, result, HttpContext.RequestAborted);

            TempData[SummaryKey] = JsonSerializer.Serialize(TemplateSummary.Create(Template!, plan, result, T));
            return RedirectToPage(new { id });
        }

        private async Task<bool> LoadAsync(string id)
        {
            if (!SharpPress.Services.Themes.ThemeManifestReader.IsValidId(id))
            {
                ErrorMessage = T["core.admin.templates.notFound"];
                return false;
            }

            try
            {
                Template = await _store.FindAsync(id, HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                ErrorMessage = T["core.admin.templates.loadFailed"];
                return false;
            }

            if (Template == null)
            {
                ErrorMessage = T["core.admin.templates.notFound"];
                return false;
            }

            Incompatible = _store.IsIncompatible(Template);
            if (Incompatible)
                ErrorMessage = T.Get("core.admin.store.needs", new { version = Template.MinVersion });
            return true;
        }

        private async Task<User?> AdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }
    }
}
