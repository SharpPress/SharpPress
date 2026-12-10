using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
    public sealed record PostRowView(Post Post, ListView List, IReadOnlyList<Category> Categories);

    public sealed record QuickEditView(Post Post, ListView List, IReadOnlyList<Category> AllCategories, IReadOnlyList<Tag> AllTags, ISet<int> CategoryIds, ISet<int> TagIds, string? Error, string DateInput);

    public class PostsModel : PageModel
    {
        private readonly IPostService _postService;
        private readonly IUserService _userService;
        private readonly PostTrash? _trash;

        public PostsModel(IPostService postService, IUserService userService, PostTrash? trash = null)
        {
            _postService = postService;
            _userService = userService;
            _trash = trash;
        }

        private PostTrash Trash => _trash ?? HttpContext.RequestServices.GetRequiredService<PostTrash>();

        public IReadOnlyList<Post> Posts { get; private set; } = Array.Empty<Post>();
        public ListView List { get; private set; } = null!;
        public IReadOnlyDictionary<int, List<Category>> CategoriesOf { get; private set; } = new Dictionary<int, List<Category>>();
        public IReadOnlyList<Category> Categories { get; private set; } = Array.Empty<Category>();
        public IReadOnlyList<string> Months { get; private set; } = Array.Empty<string>();

        public bool InTrash { get; private set; }

        public bool HasAnyPosts { get; private set; }

        public IReadOnlyList<Post> BulkEditing { get; private set; } = Array.Empty<Post>();
        public IReadOnlyList<Tag> AllTags { get; private set; } = Array.Empty<Tag>();

        public const string Screen = "posts";

        public static ListDefinition<Post> Definition(SharpPress.Localization.ITranslator t, string username)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<Post>("title", t["core.admin.posts.title"], post => post.Title.ToLowerInvariant(), Primary: true),
                    new ListColumn<Post>("type", t["core.admin.posts.type"]),
                    new ListColumn<Post>("status", t["core.admin.posts.status"]),
                    new ListColumn<Post>("author", t["core.admin.posts.author"], post => post.AuthorUsername.ToLowerInvariant()),
                    new ListColumn<Post>("categories", t["core.admin.nav.categories"]),
                    new ListColumn<Post>("date", t["core.admin.list.date"], post => DateOf(post), DescendingFirst: true)
                },
                Statuses = new[]
                {
                    new ListStatus<Post>("all", t["core.admin.list.all"], post => post.Status != PostStatus.Trash),
                    new ListStatus<Post>("mine", t["core.admin.list.mine"], post => post.Status != PostStatus.Trash && string.Equals(post.AuthorUsername, username, StringComparison.OrdinalIgnoreCase)),
                    new ListStatus<Post>("published", t["core.admin.postStatus.Published"], post => post.Status == PostStatus.Published),
                    new ListStatus<Post>("draft", t["core.admin.postStatus.Draft"], post => post.Status == PostStatus.Draft),
                    new ListStatus<Post>("scheduled", t["core.admin.postStatus.Scheduled"], post => post.Status == PostStatus.Scheduled),
                    new ListStatus<Post>("archived", t["core.admin.postStatus.Archived"], post => post.Status == PostStatus.Archived),
                    new ListStatus<Post>("trash", t["core.admin.postStatus.Trash"], post => post.Status == PostStatus.Trash)
                },
                Search = (post, text) => ListTable.Contains(post.Title, text) || ListTable.Contains(post.Slug, text) || ListTable.Contains(post.Excerpt, text) || ListTable.Contains(post.Content, text),
                DefaultOrderBy = "date",
                DefaultOrder = "desc"
            };

        public static DateTime DateOf(Post post)
            => post.Status switch
            {
                PostStatus.Published => post.PublishedAt ?? post.UpdatedAt,
                PostStatus.Scheduled => post.ScheduledAt ?? post.UpdatedAt,
                _ => post.UpdatedAt
            };

        public static string MonthOf(DateTime date) => date.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var query = ListQuery.From(Request.Query);
            IEnumerable<Post> all = await _postService.GetAllPostsAsync();
            Months = all.Select(post => MonthOf(DateOf(post))).Distinct().OrderByDescending(month => month).ToList();
            HasAnyPosts = all.Any();
            Categories = await HttpContext.RequestServices.GetRequiredService<ITaxonomyService>().GetAllCategoriesAsync();

            var kind = query.Filter("type");
            if (string.Equals(kind, "post", StringComparison.OrdinalIgnoreCase))
                all = all.Where(post => post.Type != PostType.Page);
            else if (Enum.TryParse<PostType>(kind, true, out var type))
                all = all.Where(post => post.Type == type);
            if (query.Filter("month") is { Length: 7 } month)
                all = all.Where(post => MonthOf(DateOf(post)) == month);
            if (int.TryParse(query.Filter("category"), out var categoryId) && categoryId > 0)
            {
                var kept = new List<Post>();
                foreach (var post in all)
                    if ((await _postService.GetPostCategoriesAsync(post.Id)).Any(category => category.Id == categoryId))
                        kept.Add(post);
                all = kept;
            }

            var options = HttpContext.RequestServices.GetRequiredService<ScreenOptionsStore>().Get(user.Username, Screen);
            var result = ListTable.Apply(all, query, Definition(T, user.Username), Request.PathBase + "/admin/posts", options);
            Posts = result.Rows;
            InTrash = query.Status == "trash";
            List = result.View.With(InTrash
                ? new[]
                {
                    new ListBulkAction("restore", T["core.admin.posts.restore"]),
                    new ListBulkAction("delete", T["core.admin.posts.deletePermanently"], T["core.admin.posts.confirmBulkDelete"])
                }
                : new[]
                {
                    new ListBulkAction("edit", T["core.admin.bulkEdit.action"]),
                    new ListBulkAction("publish", T["core.admin.list.publish"]),
                    new ListBulkAction("draft", T["core.admin.list.toDraft"]),
                    new ListBulkAction("trash", T["core.admin.posts.moveToTrash"])
                }, T["core.admin.posts.search"], query.Search.Length > 0 || query.Filters.Count > 0 ? T["core.admin.posts.notFound"] : T["core.admin.posts.empty"]);

            BulkEditing = await LoadBulkEditAsync(Request.Query["bulk-edit"].ToString());
            if (BulkEditing.Count > 0)
                AllTags = await HttpContext.RequestServices.GetRequiredService<ITaxonomyService>().GetAllTagsAsync();

            var categories = new Dictionary<int, List<Category>>();
            foreach (var post in Posts)
                categories[post.Id] = await _postService.GetPostCategoriesAsync(post.Id);
            CategoriesOf = categories;
            return Page();
        }

        private async Task<IReadOnlyList<Post>> LoadBulkEditAsync(string raw)
        {
            var ids = raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0)
                .Distinct()
                .Take(200)
                .ToList();

            var posts = new List<Post>();
            foreach (var id in ids)
            {
                var post = await _postService.GetPostByIdAsync(id);
                if (post != null && post.Status != PostStatus.Trash)
                    posts.Add(post);
            }
            return posts;
        }

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, int[]? ids)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var chosen = (ids ?? Array.Empty<int>()).Distinct().ToList();
            if (chosen.Count == 0)
            {
                TempData.Notify(AdminNotice.Error(T["core.admin.notices.nothingSelected"]));
                return Redirect(Request.PathBase + "/admin/posts" + ReturnQuery());
            }
            if (bulkAction == "edit")
                return Redirect(ListUrl(string.Join(",", chosen)));
            var done = 0;
            if (chosen.Count > 0)
            {
                foreach (var id in chosen)
                {
                    if (bulkAction == "delete")
                    {
                        await _postService.DeletePostAsync(id);
                        done++;
                        continue;
                    }
                    if (bulkAction == "trash" || bulkAction == "restore")
                    {
                        if (bulkAction == "trash" ? await Trash.TrashAsync(id) : await Trash.RestoreAsync(id))
                            done++;
                        continue;
                    }

                    var post = await _postService.GetPostByIdAsync(id);
                    if (post == null)
                        continue;
                    if (bulkAction == "publish" && post.Status != PostStatus.Published)
                    {
                        post.Status = PostStatus.Published;
                        post.PublishedAt ??= DateTime.UtcNow;
                    }
                    else if (bulkAction == "draft" && post.Status != PostStatus.Draft)
                    {
                        post.Status = PostStatus.Draft;
                    }
                    else
                    {
                        continue;
                    }
                    await _postService.UpdatePostAsync(post);
                    done++;
                }
            }

            if (done > 0 && bulkAction == "trash")
                NotifyTrashed(chosen, done);
            else if (done > 0 && bulkAction is "delete" or "publish" or "draft" or "restore")
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.posts.bulk." + bulkAction, done)));

            return Redirect(Request.PathBase + "/admin/posts" + ReturnQuery());
        }

        private string ReturnQuery()
        {
            var referer = Request.Headers.Referer.ToString();
            if (!Uri.TryCreate(referer, UriKind.Absolute, out var uri) || !uri.AbsolutePath.EndsWith("/admin/posts", StringComparison.OrdinalIgnoreCase))
                return "";

            var kept = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(part => !part.StartsWith("bulk-edit", StringComparison.OrdinalIgnoreCase))
                .ToList();
            return kept.Count == 0 ? "" : "?" + string.Join("&", kept);
        }

        private string ListUrl(string? editIds)
        {
            var query = ReturnQuery();
            var edit = editIds == null ? string.Empty : (query.Length == 0 ? "?" : "&") + "bulk-edit=" + Uri.EscapeDataString(editIds);
            return Request.PathBase + "/admin/posts" + query + edit;
        }

        public async Task<IActionResult> OnPostBulkEditAsync(int[]? ids, int? status, int? type, int[]? addCategories, int[]? removeCategories, int[]? addTags, int[]? removeTags)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var chosen = (ids ?? Array.Empty<int>()).Distinct().ToList();
            var editIds = chosen.Count > 0 ? string.Join(",", chosen) : null;
            PostStatus? wanted = status is null or -1 ? null : (PostStatus?)status;
            if (wanted is { } choice && choice is not (PostStatus.Draft or PostStatus.Published or PostStatus.Archived))
            {
                TempData.Notify(AdminNotice.Error(T["core.admin.bulkEdit.badStatus"]));
                return Redirect(ListUrl(editIds));
            }
            PostType? kind = type is null or -1 || !Enum.IsDefined(typeof(PostType), type.Value) ? null : (PostType)type.Value;

            var count = 0;
            foreach (var id in chosen)
            {
                var post = await _postService.GetPostByIdAsync(id);
                if (post == null || post.Status == PostStatus.Trash)
                    continue;

                var metaChanged = false;
                if (wanted is { } newStatus && newStatus != post.Status)
                {
                    post.Status = newStatus;
                    if (newStatus == PostStatus.Published)
                        post.PublishedAt ??= DateTime.UtcNow;
                    metaChanged = true;
                }
                if (kind is { } newType && newType != post.Type)
                {
                    post.Type = newType;
                    metaChanged = true;
                }
                if (metaChanged)
                    await _postService.UpdatePostAsync(post);

                var termsChanged = await ChangeTermsAsync(id, addCategories, removeCategories, addTags, removeTags);
                if (metaChanged || termsChanged)
                    count++;
            }

            TempData.Notify(count == 0
                ? AdminNotice.Info(T["core.admin.bulkEdit.nothing"])
                : AdminNotice.Success(T.Plural("core.admin.bulkEdit.done", count)));
            return Redirect(ListUrl(null));
        }

        private async Task<bool> ChangeTermsAsync(int postId, int[]? addCategories, int[]? removeCategories, int[]? addTags, int[]? removeTags)
        {
            var changed = false;

            var categories = (await _postService.GetPostCategoriesAsync(postId)).Select(category => category.Id).ToList();
            var newCategories = categories.Union(addCategories ?? Array.Empty<int>()).Except(removeCategories ?? Array.Empty<int>()).Distinct().ToList();
            if (!newCategories.OrderBy(id => id).SequenceEqual(categories.OrderBy(id => id)))
            {
                await _postService.SetPostCategoriesAsync(postId, newCategories);
                changed = true;
            }

            var tags = (await _postService.GetPostTagsAsync(postId)).Select(tag => tag.Id).ToList();
            var newTags = tags.Union(addTags ?? Array.Empty<int>()).Except(removeTags ?? Array.Empty<int>()).Distinct().ToList();
            if (!newTags.OrderBy(id => id).SequenceEqual(tags.OrderBy(id => id)))
            {
                await _postService.SetPostTagsAsync(postId, newTags);
                changed = true;
            }

            return changed;
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        private ListView RowList(string username)
            => ListTable.Apply(Array.Empty<Post>(), ListQuery.From(Request.Query), Definition(T, username), Request.PathBase + "/admin/posts",
                HttpContext.RequestServices.GetRequiredService<ScreenOptionsStore>().Get(username, Screen)).View;

        private PartialViewResult Fragment<TView>(string view, TView model, int status = StatusCodes.Status200OK)
        {
            Response.StatusCode = status;
            return new PartialViewResult
            {
                ViewName = view,
                StatusCode = status,
                ViewData = new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary<TView>(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(), ModelState) { Model = model }
            };
        }

        private async Task<QuickEditView> QuickEditViewAsync(Post post, string username, string? error, IEnumerable<int>? categoryIds = null, IEnumerable<int>? tagIds = null, string? date = null)
        {
            var taxonomy = HttpContext.RequestServices.GetRequiredService<ITaxonomyService>();
            return new QuickEditView(post, RowList(username),
                (await taxonomy.GetAllCategoriesAsync()).OrderBy(category => category.Name).ToList(),
                (await taxonomy.GetAllTagsAsync()).OrderBy(tag => tag.Name).ToList(),
                (categoryIds ?? (await _postService.GetPostCategoriesAsync(post.Id)).Select(category => category.Id)).ToHashSet(),
                (tagIds ?? (await _postService.GetPostTagsAsync(post.Id)).Select(tag => tag.Id)).ToHashSet(),
                error,
                date ?? QuickDate(post));
        }

        public static string QuickDate(Post post)
            => SharpPress.Localization.SiteTime.Input(post.Status == PostStatus.Scheduled ? post.ScheduledAt : post.Status == PostStatus.Published ? post.PublishedAt : null);

        public async Task<IActionResult> OnGetQuickEditAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return Forbid();

            var post = await _postService.GetPostByIdAsync(id);
            if (post == null)
                return NotFound();
            if (post.Status == PostStatus.Trash)
                return StatusCode(StatusCodes.Status409Conflict, T["core.admin.posts.inTrash"]);

            return Fragment("_PostQuickEdit", await QuickEditViewAsync(post, user.Username, null));
        }

        public async Task<IActionResult> OnPostQuickSaveAsync(int id, string? title, string? slug, int status, string? date, int[]? categoryIds, int[]? tagIds)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return Forbid();

            var post = await _postService.GetPostByIdAsync(id);
            if (post == null)
                return NotFound();
            if (post.Status == PostStatus.Trash)
                return StatusCode(StatusCodes.Status409Conflict, T["core.admin.posts.inTrash"]);

            var categories = (categoryIds ?? Array.Empty<int>()).Distinct().ToList();
            var tags = (tagIds ?? Array.Empty<int>()).Distinct().ToList();
            var (error, when) = ValidateQuick(title, status, date, DateTime.UtcNow);
            if (error != null)
            {
                var typed = new Post { Id = post.Id, Title = title ?? "", Slug = slug ?? "", Status = Enum.IsDefined(typeof(PostStatus), status) ? (PostStatus)status : post.Status };
                return Fragment("_PostQuickEdit", await QuickEditViewAsync(typed, user.Username, T[error], categories, tags, date ?? ""), StatusCodes.Status422UnprocessableEntity);
            }

            post.Title = title!.Trim();
            var wanted = SharpPress.Services.General.PostService.GenerateSlug(string.IsNullOrWhiteSpace(slug) ? post.Title : slug.Trim());
            var unique = wanted;
            for (var counter = 1; await _postService.GetPostBySlugAsync(unique) is { } other && other.Id != post.Id; counter++)
                unique = $"{wanted}-{counter}";
            post.Slug = unique;
            post.Status = (PostStatus)status;
            if (post.Status == PostStatus.Scheduled)
                post.ScheduledAt = when;
            else if (post.Status == PostStatus.Published && when != null)
                post.PublishedAt = when;

            try
            {
                await _postService.UpdatePostAsync(post);
            }
            catch (EventCancelledException ex)
            {
                return Fragment("_PostQuickEdit", await QuickEditViewAsync(post, user.Username, ex.Message, categories, tags, date ?? ""), StatusCodes.Status422UnprocessableEntity);
            }
            await _postService.SetPostCategoriesAsync(post.Id, categories);
            await _postService.SetPostTagsAsync(post.Id, tags);

            return Fragment("_PostRow", new PostRowView(post, RowList(user.Username), await _postService.GetPostCategoriesAsync(post.Id)));
        }

        public static (string? Error, DateTime? When) ValidateQuick(string? title, int status, string? date, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(title))
                return ("core.admin.posts.titleRequired", null);
            if (!Enum.IsDefined(typeof(PostStatus), status) || status == (int)PostStatus.Trash)
                return ("core.admin.quickEdit.badStatus", null);

            DateTime? when = null;
            if (!string.IsNullOrWhiteSpace(date))
            {
                if (!DateTime.TryParseExact(date, "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var local))
                    return ("core.admin.quickEdit.badDate", null);
                when = SharpPress.Localization.SiteTime.FromSite(local);
            }

            if (status == (int)PostStatus.Scheduled && (when == null || when <= nowUtc))
                return ("core.admin.quickEdit.scheduleFuture", null);
            return (null, when);
        }

        private void NotifyTrashed(IEnumerable<int> ids, int count)
            => TempData.Notify(AdminNotice.Success(T.Plural("core.admin.posts.bulk.trash", count))
                .With(new NoticeAction(T["core.admin.posts.undo"], Request.PathBase + "/admin/posts?handler=Restore&" + string.Join("&", ids.Select(id => "ids=" + id)), true)));

        public async Task<IActionResult> OnPostTrashAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            if (await Trash.TrashAsync(id))
                NotifyTrashed(new[] { id }, 1);
            return Redirect(Request.PathBase + "/admin/posts" + ReturnQuery());
        }

        public async Task<IActionResult> OnPostRestoreAsync(int[]? ids)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var done = 0;
            foreach (var id in (ids ?? Array.Empty<int>()).Distinct())
                if (await Trash.RestoreAsync(id))
                    done++;
            if (done > 0)
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.posts.bulk.restore", done)));
            return Redirect(Request.PathBase + "/admin/posts" + ReturnQuery());
        }

        public async Task<IActionResult> OnPostEmptyTrashAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var done = await Trash.EmptyAsync();
            if (done > 0)
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.posts.bulk.delete", done)));
            return Redirect(Request.PathBase + "/admin/posts");
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            await _postService.DeletePostAsync(id);
            TempData.Notify(AdminNotice.Success(T["core.admin.posts.deleted"]));
            return Redirect(Request.PathBase + "/admin/posts" + ReturnQuery());
        }
    }
}
