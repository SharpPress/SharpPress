using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Database;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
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

        public string Uptime => $"{Snapshot.Uptime.Days:D2}:{Snapshot.Uptime.Hours:D2}:{Snapshot.Uptime.Minutes:D2}:{Snapshot.Uptime.Seconds:D2}";

        public string Cpu => Snapshot.CpuLimit is { } limit
            ? $"{Snapshot.CpuPercent.ToString("F1", CultureInfo.InvariantCulture)}% of {limit.ToString("0.##", CultureInfo.InvariantCulture)} CPU"
            : $"{Snapshot.CpuPercent.ToString("F1", CultureInfo.InvariantCulture)}%";

        public string Memory => Snapshot.MemoryLimitMB is { } limit
            ? $"{Snapshot.MemoryUsedMB:F0} of {limit:F0} MB{(Snapshot.IsContainer ? "" : " (this app)")}"
            : $"{Snapshot.MemoryUsedMB:F0} MB";

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            Snapshot = _stats.Snapshot();
            Users = await _database.Count<User>();
            ActivePlugins = _pluginManager.GetLoadedPlugins().Count;
            return Page();
        }
    }
}
