using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Updates;

namespace SharpPress.Pages
{
    public class UpdateModel : PageModel
    {
        private readonly IUserService _users;
        private readonly UpdateChecker _checker;
        private readonly UpdateInstaller _installer;

        public UpdateModel(IUserService users, UpdateChecker checker, UpdateInstaller installer)
        {
            _users = users;
            _checker = checker;
            _installer = installer;
        }

        public UpdateCheck Check { get; private set; } = new("checking", UpdateChecker.CurrentVersion(), null);
        public UpdateStatus Status => _installer.Status;
        public FailedUpdate? Failure => _installer.LastFailure;
        public bool CanWrite { get; private set; }
        public bool InContainer => UpdateInstaller.InContainer;
        public bool Supervised => UpdateInstaller.Supervised;

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Check = _checker.Known?.Latest != null ? _checker.Known : await _checker.RefreshAsync();
            CanWrite = _installer.CanWrite;
            return Page();
        }

        public async Task<IActionResult> OnGetCheckAsync()
        {
            if (!await IsAdminAsync())
                return Unauthorized();

            var check = _checker.Peek();
            var failure = _installer.LastFailure is { } last && DateTime.UtcNow - last.At < TimeSpan.FromDays(7) ? last : null;
            return new JsonResult(new
            {
                state = check.State,
                current = check.Current,
                latest = check.Latest?.Version,
                newer = check.Newer,
                url = check.Latest?.Url,
                failed = failure == null ? null : new { from = failure.From, to = failure.To },
                security = HttpContext.RequestServices.GetService<ForcedUpdates>()?.Notice(check.Current) is { } forced ? new { from = forced.From, to = forced.To, reason = forced.Reason } : null
            });
        }

        public async Task<IActionResult> OnGetStatusAsync()
        {
            if (!await IsAdminAsync())
                return Unauthorized();

            var status = _installer.Status;
            var failure = _installer.LastFailure;
            return new JsonResult(new
            {
                version = _checker.Current,
                step = status.Step,
                percent = status.Percent,
                error = status.Error,
                to = status.To,
                failed = failure == null ? null : new { from = failure.From, to = failure.To }
            });
        }

        public async Task<IActionResult> OnPostDismissAsync()
        {
            if (!await IsAdminAsync())
                return Unauthorized();

            UpdateFiles.Delete(ForcedUpdates.NoticePath(AppContext.BaseDirectory));
            return new JsonResult(new { dismissed = true });
        }

        public async Task<IActionResult> OnPostInstallAsync()
        {
            var user = await _users.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return Unauthorized();

            var check = _checker.Known?.Latest != null ? _checker.Known : await _checker.RefreshAsync();
            if (check.Latest == null || !check.Newer)
                return new JsonResult(new { started = false, error = "noUpdate" });
            if (!_installer.CanWrite)
                return new JsonResult(new { started = false, error = "notWritable" });

            var started = _installer.TryStart(check.Latest, user.Username);
            return new JsonResult(new { started, error = started ? null : "busy" });
        }
    }
}
