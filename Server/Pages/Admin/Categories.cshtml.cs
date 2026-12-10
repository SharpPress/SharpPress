using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
    public class CategoriesModel : PageModel
    {
        private readonly ITaxonomyService _taxonomyService;
        private readonly IUserService _userService;

        public CategoriesModel(ITaxonomyService taxonomyService, IUserService userService)
        {
            _taxonomyService = taxonomyService;
            _userService = userService;
        }

        public List<Category> Categories { get; set; } = new();
        public List<CategoryNode> CategoryTree { get; set; } = new();
        public IReadOnlyList<(Category Category, int Depth)> Rows { get; private set; } = Array.Empty<(Category, int)>();
        public IReadOnlyDictionary<int, int> Counts { get; private set; } = new Dictionary<int, int>();
        public ListView List { get; private set; } = null!;

        public bool Editing { get; private set; }

        public const string Screen = "categories";

        [BindProperty]
        public Category NewCategory { get; set; } = new();

        public static ListDefinition<(Category Category, int Depth)> Definition(SharpPress.Localization.ITranslator t, IReadOnlyDictionary<int, int> counts)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<(Category Category, int Depth)>("name", t["core.admin.common.name"], row => row.Category.Name.ToLowerInvariant(), Primary: true),
                    new ListColumn<(Category Category, int Depth)>("description", t["core.admin.common.description"]),
                    new ListColumn<(Category Category, int Depth)>("slug", t["core.admin.common.slug"], row => row.Category.Slug.ToLowerInvariant()),
                    new ListColumn<(Category Category, int Depth)>("count", t["core.admin.list.count"], row => counts.TryGetValue(row.Category.Id, out var count) ? count : 0, DescendingFirst: true)
                },
                Search = (row, text) => ListTable.Contains(row.Category.Name, text) || ListTable.Contains(row.Category.Slug, text) || ListTable.Contains(row.Category.Description, text)
            };

        public static async Task<Dictionary<int, int>> CountsAsync(IPostService posts, bool tags)
        {
            var counts = new Dictionary<int, int>();
            foreach (var post in (await posts.GetAllPostsAsync()).Where(post => post.Status != PostStatus.Trash))
            {
                var ids = tags ? (await posts.GetPostTagsAsync(post.Id)).Select(tag => tag.Id) : (await posts.GetPostCategoriesAsync(post.Id)).Select(category => category.Id);
                foreach (var id in ids.Distinct())
                    counts[id] = counts.TryGetValue(id, out var count) ? count + 1 : 1;
            }
            return counts;
        }

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            Categories = await _taxonomyService.GetAllCategoriesAsync();
            if (int.TryParse(Request.Query["edit"], out var editId) && Categories.FirstOrDefault(category => category.Id == editId) is { } editing)
            {
                NewCategory = editing;
                Editing = true;
            }
            CategoryTree = _taxonomyService.BuildCategoryTree(Categories);
            var rows = new List<(Category Category, int Depth)>();
            void Add(IEnumerable<CategoryNode> nodes, int depth)
            {
                foreach (var node in nodes)
                {
                    rows.Add((node.Category, depth));
                    Add(node.Children, depth + 1);
                }
            }
            Add(CategoryTree, 0);

            var services = HttpContext.RequestServices;
            Counts = await CountsAsync(services.GetRequiredService<IPostService>(), false);
            var options = services.GetRequiredService<ScreenOptionsStore>().Get(user.Username, Screen);
            var query = ListQuery.From(Request.Query);
            var result = ListTable.Apply(rows, query, Definition(T, Counts), Request.PathBase + "/admin/categories", options);
            Rows = result.Rows;
            List = result.View.With(new[] { new ListBulkAction("delete", T["core.admin.common.delete"], T["core.admin.categories.confirmBulkDelete"]) }, T["core.admin.categories.search"], T["core.admin.categories.notFound"]);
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
                    await _taxonomyService.DeleteCategoryAsync(id);
                    done++;
                }
            }
            if (done > 0)
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.categories.bulkDeleted", done)));
            return RedirectToPage();
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnPostCreateAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            if (!string.IsNullOrWhiteSpace(NewCategory.Name))
            {
                await _taxonomyService.CreateCategoryAsync(NewCategory);
                TempData["Flash"] = HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>()["core.admin.categories.added"];
            }
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostUpdateAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var category = await _taxonomyService.GetCategoryByIdAsync(NewCategory.Id);
            if (category == null)
                return RedirectToPage();

            var translator = T;
            var name = (NewCategory.Name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                TempData.Notify(AdminNotice.Error(translator["core.admin.categories.nameRequired"]));
                return RedirectToPage(new { edit = category.Id });
            }

            var slug = PostService.GenerateSlug(string.IsNullOrWhiteSpace(NewCategory.Slug) ? name : NewCategory.Slug);
            var clash = await _taxonomyService.GetCategoryBySlugAsync(slug);
            if (clash != null && clash.Id != category.Id)
            {
                TempData.Notify(AdminNotice.Error(translator["core.admin.categories.slugTaken"]));
                return RedirectToPage(new { edit = category.Id });
            }

            var parentId = NewCategory.ParentId;
            if (parentId == category.Id)
            {
                TempData.Notify(AdminNotice.Error(translator["core.admin.categories.cannotParentSelf"]));
                return RedirectToPage(new { edit = category.Id });
            }
            if (parentId != 0 && (await _taxonomyService.GetChildCategoriesAsync(category.Id)).Count > 0)
            {
                TempData.Notify(AdminNotice.Error(translator["core.admin.categories.hasChildren"]));
                return RedirectToPage(new { edit = category.Id });
            }
            if (parentId != 0 && await _taxonomyService.GetCategoryByIdAsync(parentId) == null)
                parentId = 0;

            category.Name = name;
            category.Slug = slug;
            category.Description = (NewCategory.Description ?? string.Empty).Trim();
            category.ParentId = parentId;
            await _taxonomyService.UpdateCategoryAsync(category);
            TempData.Notify(AdminNotice.Success(translator["core.admin.categories.updated"]));
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            await _taxonomyService.DeleteCategoryAsync(id);
            TempData["Flash"] = HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>()["core.admin.categories.deleted"];
            return RedirectToPage();
        }
    }
}
