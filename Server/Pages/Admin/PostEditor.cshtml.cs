using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Events;
using SharpPress.Helpers;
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

        [BindProperty]
        public string Visibility { get; set; } = "public";

        [BindProperty]
        public string? NewPassword { get; set; }

        [BindProperty]
        public string? PublishDate { get; set; }

        public List<Category> AllCategories { get; set; } = new();
        public List<Tag> AllTags { get; set; } = new();
        public bool IsNew { get; set; } = true;
        public int RevisionCount { get; private set; }

        public string SiteUrl => SharpPress.Services.Themes.ThemePages.SiteUrl(HttpContext.RequestServices.GetService<ConfigManager>()?.Config.PanelDomain, Request).TrimEnd('/');

        public string SiteNow => SharpPress.Localization.SiteTime.Input(DateTime.UtcNow);

        public string PermalinkUrl => SiteUrl + HomeRoute.LinkFor(Post);

        public string PreviewHref => (Request.PathBase.Value ?? string.Empty) + HomeRoute.LinkFor(Post) + (Post.Status == PostStatus.Published ? string.Empty : "?preview=1");

        public string PrefixesJson => System.Text.Json.JsonSerializer.Serialize(Enum.GetValues<PostType>().ToDictionary(
            type => ((int)type).ToString(CultureInfo.InvariantCulture),
            type => Permalinks.Build(new Post { Id = Post.Id, Type = type, PublishedAt = Post.PublishedAt, ScheduledAt = Post.ScheduledAt, UpdatedAt = Post.UpdatedAt }, Permalinks.Pattern, "{slug}")));

        public string DateInput => Post.Status switch
        {
            PostStatus.Scheduled => SharpPress.Localization.SiteTime.Input(Post.ScheduledAt),
            PostStatus.Published => SharpPress.Localization.SiteTime.Input(Post.PublishedAt),
            _ => string.Empty
        };

        public bool PasswordIsSet => !string.IsNullOrEmpty(Post.Password);

        public string PrimaryKey => Post.Status switch
        {
            PostStatus.Scheduled => "core.admin.editor.schedule",
            PostStatus.Published or PostStatus.Archived => "core.admin.editor.update",
            _ => "core.admin.editor.publish"
        };

        public async Task<IActionResult> OnGetAsync(int id, string? type = null)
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
                Visibility = string.IsNullOrEmpty(post.Password) ? "public" : "password";

                var postCats = await _postService.GetPostCategoriesAsync(id);
                SelectedCategoryIds = postCats.Select(c => c.Id).ToList();

                var postTags = await _postService.GetPostTagsAsync(id);
                SelectedTagIds = postTags.Select(t => t.Id).ToList();

                Meta = await _metaService.GetAllAsync(id);
                Autosave = Autosaved.Read(Meta.TryGetValue(AutosaveKey, out var stored) ? stored : null) is { } copy && copy.SavedAt > post.UpdatedAt ? copy : null;
            }

            if (id == 0 && Enum.TryParse<PostType>(type, true, out var requested) && Enum.IsDefined(requested))
                Post.Type = requested;

            await LoadRevisionCountAsync();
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

        public async Task<IActionResult> OnPostAsync(string? intent = null)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            foreach (var key in ModelState.Keys.Where(key => key.StartsWith("Post.", StringComparison.Ordinal)).ToList())
                ModelState.Remove(key);

            var stored = Post.Id > 0 ? await _postService.GetPostByIdAsync(Post.Id) : null;
            var now = DateTime.UtcNow;

            DateTime? when = null;
            if (!string.IsNullOrWhiteSpace(PublishDate))
            {
                if (DateTime.TryParseExact(PublishDate.Trim(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                    when = SharpPress.Localization.SiteTime.FromSite(local);
                else
                    ModelState.AddModelError("PublishDate", T["core.admin.quickEdit.badDate"]);
            }

            if (string.IsNullOrWhiteSpace(Post.Title))
                ModelState.AddModelError("Post.Title", T["core.admin.posts.titleRequired"]);

            ApplyStatus(intent, when, stored, now);
            ApplyVisibility(stored);

            if (!ModelState.IsValid)
            {
                IsNew = Post.Id == 0;
                await LoadTaxonomyAsync();
                return Page();
            }

            if (string.IsNullOrWhiteSpace(Post.Slug))
                Post.Slug = await _postService.GenerateUniqueSlugAsync(Post.Title);

            Post.AuthorUsername = User.Identity.Name;
            if (stored != null)
                Post.CreatedAt = stored.CreatedAt;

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
                IsNew = Post.Id == 0;
                await LoadTaxonomyAsync();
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

            var revisions = HttpContext.RequestServices.GetService<PostRevisions>();
            if (revisions != null)
                await revisions.RecordAsync(Post, user.Username);

            TempData["Flash"] = T["core.admin.posts.saved"];
            return RedirectToPage("/Admin/Posts");
        }

        private void ApplyStatus(string? intent, DateTime? when, Post? stored, DateTime now)
        {
            if (intent == "draft")
                Post.Status = PostStatus.Draft;
            else if (Post.Status == PostStatus.Draft)
                Post.Status = when is { } date && date > now ? PostStatus.Scheduled : PostStatus.Published;

            switch (Post.Status)
            {
                case PostStatus.Scheduled:
                    if (when is not { } scheduled || scheduled <= now)
                    {
                        ModelState.AddModelError("PublishDate", T["core.admin.quickEdit.scheduleFuture"]);
                        Post.ScheduledAt = stored?.ScheduledAt;
                        Post.PublishedAt = stored?.PublishedAt;
                        return;
                    }
                    Post.ScheduledAt = scheduled;
                    Post.PublishedAt = stored?.PublishedAt;
                    break;
                case PostStatus.Published:
                    Post.PublishedAt = when ?? stored?.PublishedAt ?? now;
                    Post.ScheduledAt = stored?.ScheduledAt;
                    break;
                default:
                    Post.PublishedAt = stored?.PublishedAt;
                    Post.ScheduledAt = stored?.ScheduledAt;
                    break;
            }
        }

        private void ApplyVisibility(Post? stored)
        {
            if (Visibility != "password")
            {
                Post.Password = string.Empty;
                return;
            }

            if (!string.IsNullOrWhiteSpace(NewPassword))
            {
                Post.Password = HttpContext.RequestServices.GetRequiredService<IAuthenticationService>().HashPassword(NewPassword.Trim());
                return;
            }

            Post.Password = stored?.Password ?? string.Empty;
            if (Post.Password.Length == 0)
                ModelState.AddModelError("NewPassword", T["core.admin.editor.passwordRequired"]);
        }

        private async Task LoadTaxonomyAsync()
        {
            AllCategories = await _taxonomyService.GetAllCategoriesAsync();
            AllTags = await _taxonomyService.GetAllTagsAsync();
            await LoadRevisionCountAsync();
        }

        private async Task LoadRevisionCountAsync()
        {
            var revisions = HttpContext.RequestServices.GetService<PostRevisions>();
            RevisionCount = revisions != null && Post.Id > 0 ? (await revisions.ListAsync(Post.Id)).Count : 0;
        }
    }
}
