using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
    public class PostEditorModel : PageModel
    {
        private readonly IPostService _postService;
        private readonly ITaxonomyService _taxonomyService;
        private readonly IUserService _userService;
        private readonly IPostMetaService _metaService;
        private readonly SharpPress.Services.Themes.ThemeManager _themes;

        public PostEditorModel(IPostService postService, ITaxonomyService taxonomyService, IMediaService mediaService, IUserService userService, IPostMetaService metaService, SharpPress.Services.Themes.ThemeManager themes)
        {
            _themes = themes;
            _postService = postService;
            _taxonomyService = taxonomyService;
            _userService = userService;
            _metaService = metaService;
        }

        [BindProperty]
        public Dictionary<string, string> Meta { get; set; } = new();

        public IReadOnlyList<MetaField> MetaFields => _metaService.Fields;

        public IReadOnlyList<string> Layouts => _themes.LayoutsFor();

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        [BindProperty]
        public Post Post { get; set; } = new();

        [BindProperty]
        public List<int> SelectedCategoryIds { get; set; } = new();

        [BindProperty]
        public List<int> SelectedTagIds { get; set; } = new();

        public List<Category> AllCategories { get; set; } = new();
        public List<Tag> AllTags { get; set; } = new();
        public bool IsNew { get; set; } = true;

        public async Task<IActionResult> OnGetAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            AllCategories = await _taxonomyService.GetAllCategoriesAsync();
            AllTags = await _taxonomyService.GetAllTagsAsync();

            if (id > 0)
            {
                var post = await _postService.GetPostByIdAsync(id);
                if (post == null) return RedirectToPage("/Admin/Posts");
                if (post.Status == PostStatus.Trash)
                {
                    TempData.Notify(AdminNotice.Error(HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>()["core.admin.posts.inTrash"]));
                    return Redirect(Request.PathBase + "/admin/posts?status=trash");
                }

                Post = post;
                IsNew = false;

                var postCats = await _postService.GetPostCategoriesAsync(id);
                SelectedCategoryIds = postCats.Select(c => c.Id).ToList();

                var postTags = await _postService.GetPostTagsAsync(id);
                SelectedTagIds = postTags.Select(t => t.Id).ToList();

                Meta = await _metaService.GetAllAsync(id);
                Autosave = Autosaved.Read(Meta.TryGetValue(AutosaveKey, out var stored) ? stored : null) is { } copy && copy.SavedAt > post.UpdatedAt ? copy : null;
            }

            return Page();
        }

        public const string AutosaveKey = "_sp_autosave";

        public sealed record Autosaved(string Title, string Slug, string Excerpt, string Content, DateTime SavedAt)
        {
            public static Autosaved? Read(string? json)
            {
                if (string.IsNullOrEmpty(json))
                    return null;
                try
                {
                    return System.Text.Json.JsonSerializer.Deserialize<Autosaved>(json);
                }
                catch (System.Text.Json.JsonException)
                {
                    return null;
                }
            }

            public string Write() => System.Text.Json.JsonSerializer.Serialize(this);
        }

        public Autosaved? Autosave { get; private set; }

        public static bool SavesInPlace(PostStatus status) => status is PostStatus.Draft or PostStatus.Scheduled;

        public async Task<IActionResult> OnPostAutosaveAsync(int id, string? title, string? slug, string? excerpt, string? content)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return Forbid();

            var post = await _postService.GetPostByIdAsync(id);
            if (post == null)
                return NotFound();
            if (post.Status == PostStatus.Trash)
                return StatusCode(StatusCodes.Status409Conflict, T["core.admin.posts.inTrash"]);

            var now = DateTime.UtcNow;
            if (SavesInPlace(post.Status))
            {
                if (!string.IsNullOrWhiteSpace(title))
                    post.Title = title.Trim();
                if (!string.IsNullOrWhiteSpace(slug))
                {
                    var wanted = PostService.GenerateSlug(slug.Trim());
                    var unique = wanted;
                    for (var counter = 1; await _postService.GetPostBySlugAsync(unique) is { } other && other.Id != post.Id; counter++)
                        unique = $"{wanted}-{counter}";
                    post.Slug = unique;
                }
                post.Excerpt = excerpt ?? "";
                post.Content = content ?? "";
                try
                {
                    await _postService.UpdatePostAsync(post);
                }
                catch (EventCancelledException ex)
                {
                    return StatusCode(StatusCodes.Status422UnprocessableEntity, ex.Message);
                }
                await _metaService.SetAsync(id, AutosaveKey, null);
            }
            else
            {
                await _metaService.SetAsync(id, AutosaveKey, new Autosaved(title ?? "", slug ?? "", excerpt ?? "", content ?? "", now).Write());
            }

            var time = SharpPress.Localization.SiteTime.ToSite(now).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            return new JsonResult(new { saved = true, message = T.Get("core.admin.autosave.savedAt", new { time }) });
        }

        public async Task<IActionResult> OnPostDiscardAutosaveAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return Forbid();

            await _metaService.SetAsync(id, AutosaveKey, null);
            return new NoContentResult();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            if (Post.ScheduledAt is { } scheduled)
                Post.ScheduledAt = SharpPress.Localization.SiteTime.FromSite(scheduled);

            if (string.IsNullOrWhiteSpace(Post.Title))
            {
                ModelState.AddModelError("Post.Title", T["core.admin.posts.titleRequired"]);
                AllCategories = await _taxonomyService.GetAllCategoriesAsync();
                AllTags = await _taxonomyService.GetAllTagsAsync();
                return Page();
            }

            if (string.IsNullOrWhiteSpace(Post.Slug))
                Post.Slug = await _postService.GenerateUniqueSlugAsync(Post.Title);

            Post.AuthorUsername = User.Identity.Name;

            try
            {
                if (Post.Id == 0)
                {
                    await _postService.CreatePostAsync(Post);
                }
                else
                {
                    await _postService.UpdatePostAsync(Post);
                }
            }
            catch (EventCancelledException ex)
            {
                ModelState.AddModelError("Post.Title", ex.Message);
                AllCategories = await _taxonomyService.GetAllCategoriesAsync();
                AllTags = await _taxonomyService.GetAllTagsAsync();
                return Page();
            }

            foreach (var field in _metaService.Fields)
            {
                Meta.TryGetValue(field.Key, out var submitted);

                if (field.Type == MetaFieldType.Checkbox)
                    await _metaService.SetAsync(Post.Id, field.Key, string.IsNullOrEmpty(submitted) ? "false" : "true");
                else
                    await _metaService.SetAsync(Post.Id, field.Key, string.IsNullOrEmpty(submitted) ? null : submitted);
            }

            await _metaService.SetAsync(Post.Id, AutosaveKey, null);

            Meta.TryGetValue(SharpPress.Services.Themes.ThemePages.LayoutMetaKey, out var layout);
            await _metaService.SetAsync(Post.Id, SharpPress.Services.Themes.ThemePages.LayoutMetaKey, Layouts.Contains(layout ?? string.Empty) ? layout : null);

            if (SelectedCategoryIds != null && SelectedCategoryIds.Any())
                await _postService.SetPostCategoriesAsync(Post.Id, SelectedCategoryIds);
            else
                await _postService.SetPostCategoriesAsync(Post.Id, new List<int>());

            if (SelectedTagIds != null && SelectedTagIds.Any())
                await _postService.SetPostTagsAsync(Post.Id, SelectedTagIds);
            else
                await _postService.SetPostTagsAsync(Post.Id, new List<int>());

            TempData["Flash"] = T["core.admin.posts.saved"];
            return RedirectToPage("/Admin/Posts");
        }
    }
}
