using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Database;
using SharpPress.Services.General;
using SharpPress.Services.Updates;

namespace SharpPress.Pages
{
    public sealed class ServerUpdateSources : IDashboardUpdateSources
    {
        private readonly UpdateChecker _checker;
        private readonly PluginStore _store;
        private readonly SharpPress.Services.Themes.ThemeStore _themes;

        public ServerUpdateSources(UpdateChecker checker, PluginStore store, SharpPress.Services.Themes.ThemeStore themes)
        {
            _checker = checker;
            _store = store;
            _themes = themes;
        }

        public async Task<UpdateCheck> CoreAsync(CancellationToken cancellationToken)
        {
            if (_checker.Known is { Latest: not null } known)
                return known;
            return await _checker.RefreshAsync();
        }

        public async Task<int> PluginUpdatesAsync(CancellationToken cancellationToken)
            => (await _store.CheckUpdatesAsync(cancellationToken)).Count;

        public async Task<int> ThemeUpdatesAsync(CancellationToken cancellationToken)
            => (await _themes.UpdatesAsync(cancellationToken)).Count;
    }

    public class AdminModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly PluginManager _pluginManager;
        private readonly FeatherDatabase _database;
        private readonly SystemStats _stats;

        public AdminModel(IUserService userService, PluginManager pluginManager, FeatherDatabase database, SystemStats stats)
        {
            _userService = userService;
            _pluginManager = pluginManager;
            _database = database;
            _stats = stats;
        }

        public SystemSnapshot Snapshot { get; private set; } = new();
        public long Users { get; private set; }
        public int ActivePlugins { get; private set; }
        public Glance Glance { get; private set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, false);
        public IReadOnlyList<Post> Upcoming { get; private set; } = Array.Empty<Post>();
        public IReadOnlyList<Post> Recent { get; private set; } = Array.Empty<Post>();
        public IReadOnlyList<Post> Drafts { get; private set; } = Array.Empty<Post>();

        public string Uptime => $"{Snapshot.Uptime.Days:D2}:{Snapshot.Uptime.Hours:D2}:{Snapshot.Uptime.Minutes:D2}:{Snapshot.Uptime.Seconds:D2}";

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            Snapshot = _stats.Snapshot();
            Users = await _database.Count<User>();
            ActivePlugins = _pluginManager.GetLoadedPlugins().Count;
            var snapshot = await DashboardData.LoadAsync(HttpContext.RequestServices, Users, ActivePlugins);
            Glance = snapshot.Glance;
            Upcoming = snapshot.Upcoming;
            Recent = snapshot.Recent;
            Drafts = snapshot.Drafts;
            return Page();
        }

        public async Task<IActionResult> OnPostQuickDraftAsync(string? title, string? content)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var post = await QuickDraft.SaveAsync(HttpContext.RequestServices.GetRequiredService<IPostService>(), user.Username, title, content, T["core.admin.posts.untitled"]);
            if (post == null)
                TempData.Notify(AdminNotice.Error(T["core.admin.dashboard.draftEmpty"]));
            else
                TempData.Notify(AdminNotice.Success(T["core.admin.dashboard.draftSaved"]).With(new NoticeAction(T["core.admin.common.edit"], Request.PathBase + $"/admin/posts/{post.Id}/edit")));
            return Redirect(Request.PathBase + "/admin");
        }

        public async Task<IActionResult> OnGetUpdatesAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return Forbid();

            var sources = new ServerUpdateSources(HttpContext.RequestServices.GetRequiredService<UpdateChecker>(), HttpContext.RequestServices.GetRequiredService<PluginStore>(), HttpContext.RequestServices.GetRequiredService<SharpPress.Services.Themes.ThemeStore>());
            var updates = await DashboardData.CheckAsync(sources, HttpContext.RequestAborted);
            return new PartialViewResult
            {
                ViewName = "_DashboardUpdates",
                ViewData = new ViewDataDictionary<DashboardUpdates>(new EmptyModelMetadataProvider(), ModelState) { Model = updates }
            };
        }
    }
}
