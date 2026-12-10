using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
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
            Categories = await HttpContext.RequestServices.GetRequiredService<ITaxonomyService>().GetAllCategoriesAsync();

            if (Enum.TryParse<PostType>(query.Filter("type"), true, out var type))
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
                    new ListBulkAction("publish", T["core.admin.list.publish"]),
                    new ListBulkAction("draft", T["core.admin.list.toDraft"]),
                    new ListBulkAction("trash", T["core.admin.posts.moveToTrash"])
                }, T["core.admin.posts.search"], query.Search.Length > 0 || query.Filters.Count > 0 ? T["core.admin.posts.notFound"] : T["core.admin.posts.empty"]);

            var categories = new Dictionary<int, List<Category>>();
            foreach (var post in Posts)
                categories[post.Id] = await _postService.GetPostCategoriesAsync(post.Id);
            CategoriesOf = categories;
            return Page();
        }

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, int[]? ids)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var chosen = (ids ?? Array.Empty<int>()).Distinct().ToList();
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
            return Uri.TryCreate(referer, UriKind.Absolute, out var uri) && uri.AbsolutePath.EndsWith("/admin/posts", StringComparison.OrdinalIgnoreCase) ? uri.Query : "";
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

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
