using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
    public class TagsModel : PageModel
    {
        private readonly ITaxonomyService _taxonomyService;
        private readonly IUserService _userService;

        public TagsModel(ITaxonomyService taxonomyService, IUserService userService)
        {
            _taxonomyService = taxonomyService;
            _userService = userService;
        }

        public IReadOnlyList<Tag> Tags { get; private set; } = Array.Empty<Tag>();
        public IReadOnlyDictionary<int, int> Counts { get; private set; } = new Dictionary<int, int>();
        public ListView List { get; private set; } = null!;

        public bool Editing { get; private set; }

        public const string Screen = "tags";

        [BindProperty]
        public Tag NewTag { get; set; } = new();

        public static ListDefinition<Tag> Definition(SharpPress.Localization.ITranslator t, IReadOnlyDictionary<int, int> counts)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<Tag>("name", t["core.admin.common.name"], tag => tag.Name.ToLowerInvariant(), Primary: true),
                    new ListColumn<Tag>("slug", t["core.admin.common.slug"], tag => tag.Slug.ToLowerInvariant()),
                    new ListColumn<Tag>("count", t["core.admin.list.count"], tag => counts.TryGetValue(tag.Id, out var count) ? count : 0, DescendingFirst: true)
                },
                Search = (tag, text) => ListTable.Contains(tag.Name, text) || ListTable.Contains(tag.Slug, text),
                DefaultOrderBy = "name"
            };

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var services = HttpContext.RequestServices;
            Counts = await CategoriesModel.CountsAsync(services.GetRequiredService<IPostService>(), true);
            var options = services.GetRequiredService<ScreenOptionsStore>().Get(user.Username, Screen);
            var allTags = await _taxonomyService.GetAllTagsAsync();
            if (int.TryParse(Request.Query["edit"], out var editId) && allTags.FirstOrDefault(tag => tag.Id == editId) is { } editing)
            {
                NewTag = editing;
                Editing = true;
            }
            var result = ListTable.Apply(allTags, ListQuery.From(Request.Query), Definition(T, Counts), Request.PathBase + "/admin/tags", options);
            Tags = result.Rows;
            List = result.View.With(new[] { new ListBulkAction("delete", T["core.admin.common.delete"], T["core.admin.tags.confirmBulkDelete"]) }, T["core.admin.tags.search"], T["core.admin.tags.notFound"]);
            return Page();
        }

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, int[]? ids)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var done = 0;
            if (bulkAction == "delete")
            {
                foreach (var id in (ids ?? Array.Empty<int>()).Distinct())
                {
                    await _taxonomyService.DeleteTagAsync(id);
                    done++;
                }
            }
            if (done > 0)
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.tags.bulkDeleted", done)));
            return RedirectToPage();
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnPostCreateAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            if (!string.IsNullOrWhiteSpace(NewTag.Name))
            {
                await _taxonomyService.CreateTagAsync(NewTag);
                TempData["Flash"] = HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>()["core.admin.tags.added"];
            }
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostUpdateAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var tag = await _taxonomyService.GetTagByIdAsync(NewTag.Id);
            if (tag == null)
                return RedirectToPage();

            var translator = HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();
            var name = (NewTag.Name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                TempData.Notify(AdminNotice.Error(translator["core.admin.tags.nameRequired"]));
                return RedirectToPage(new { edit = tag.Id });
            }

            var slug = PostService.GenerateSlug(string.IsNullOrWhiteSpace(NewTag.Slug) ? name : NewTag.Slug);
            var clash = await _taxonomyService.GetTagBySlugAsync(slug);
            if (clash != null && clash.Id != tag.Id)
            {
                TempData.Notify(AdminNotice.Error(translator["core.admin.tags.slugTaken"]));
                return RedirectToPage(new { edit = tag.Id });
            }

            tag.Name = name;
            tag.Slug = slug;
            await _taxonomyService.UpdateTagAsync(tag);
            TempData.Notify(AdminNotice.Success(translator["core.admin.tags.updated"]));
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            await _taxonomyService.DeleteTagAsync(id);
            TempData["Flash"] = HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>()["core.admin.tags.deleted"];
            return RedirectToPage();
        }
    }
}
