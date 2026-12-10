using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Database;

namespace SharpPress.Pages
{
    public class UsersModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly FeatherDatabase _database;
        private readonly Logger _logger;

        public UsersModel(IUserService userService, FeatherDatabase database, Logger logger)
        {
            _userService = userService;
            _database = database;
            _logger = logger;
        }

        [BindProperty(SupportsGet = true)]
        public string? SearchQuery { get; set; }

        public IReadOnlyList<User> Users { get; private set; } = Array.Empty<User>();
        public ListView List { get; private set; } = null!;
        public string CurrentUsername { get; private set; } = "";

        public const string Screen = "users";

        public static ListDefinition<User> Definition(SharpPress.Localization.ITranslator t)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<User>("username", t["core.admin.users.user"], user => user.Username.ToLowerInvariant(), Primary: true),
                    new ListColumn<User>("email", t["core.admin.users.email"], user => user.Email.ToLowerInvariant()),
                    new ListColumn<User>("role", t["core.admin.users.role"]),
                    new ListColumn<User>("status", t["core.admin.posts.status"]),
                    new ListColumn<User>("lastActive", t["core.admin.users.lastActive"], user => user.LastActive, DescendingFirst: true)
                },
                Statuses = new[]
                {
                    new ListStatus<User>("all", t["core.admin.list.all"], _ => true),
                    new ListStatus<User>("admin", t["core.admin.users.roles.Admin"], user => user.HasRole(UserRole.Admin)),
                    new ListStatus<User>("moderator", t["core.admin.users.roles.Moderator"], user => !user.HasRole(UserRole.Admin) && user.HasAnyRole(UserRole.Moderator)),
                    new ListStatus<User>("support", t["core.admin.users.roles.Support"], user => !user.HasRole(UserRole.Admin) && user.HasAnyRole(UserRole.Support)),
                    new ListStatus<User>("user", t["core.admin.users.roles.User"], user => user.Roles == UserRole.User),
                    new ListStatus<User>("banned", t["core.admin.users.roles.Banned"], user => user.Roles == UserRole.Banned)
                },
                Search = (user, text) => ListTable.Contains(user.Username, text) || ListTable.Contains(user.Email, text),
                DefaultOrderBy = "username"
            };

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            CurrentUsername = user.Username;
            var options = HttpContext.RequestServices.GetRequiredService<ScreenOptionsStore>().Get(user.Username, Screen);
            var result = ListTable.Apply(await _database.GetAll<User>(), ListQuery.From(Request.Query), Definition(T), Request.PathBase + "/admin/users", options);
            Users = result.Rows;
            List = result.View.With(new[] { new ListBulkAction("delete", T["core.admin.users.delete"], T["core.admin.users.confirmBulkDelete"]) }, T["core.admin.users.search"], T["core.admin.users.notFound"]);
            return Page();
        }

        public static bool CanBulkDelete(User target, User admin)
            => !target.HasRole(UserRole.Admin) && target.UUID != admin.UUID && !string.Equals(target.Username, admin.Username, StringComparison.OrdinalIgnoreCase);

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, string[]? ids)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var deleted = 0;
            var skipped = 0;
            if (bulkAction == "delete")
            {
                foreach (var uuid in (ids ?? Array.Empty<string>()).Distinct())
                {
                    var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
                    if (user == null)
                        continue;
                    if (!CanBulkDelete(user, admin))
                    {
                        skipped++;
                        continue;
                    }
                    await _database.Delete<User>(user.Id);
                    _userService.InvalidateUserCache(user.Username);
                    _logger.Log($"User '{user.Username}' (UUID: {user.UUID}) was deleted by {admin.Username}");
                    deleted++;
                }
            }
            if (deleted > 0)
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.users.bulkDeleted", deleted)));
            if (skipped > 0)
                TempData.Notify(AdminNotice.Warning(T.Plural("core.admin.users.bulkSkipped", skipped)));
            return RedirectToPage();
        }

        public async Task<IActionResult> OnGetViewUser(string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            return new JsonResult(new
            {
                id = user.Id,
                username = user.Username,
                email = user.Email,
                uuid = user.UUID,
                roles = user.Roles.ToString(),
                isActive = user.IsActive,
                isVerified = user.IsVerified,
                twoFactorEnabled = user.TwoFactorEnabled,
                lastActive = user.LastActive,
                lastLogin = user.LastLogin,
                failedLoginAttempts = user.FailedLoginAttempts,
                isLocked = user.LockedUntil.HasValue && user.LockedUntil > DateTime.UtcNow
            });
        }

        public async Task<IActionResult> OnPostBanUser([FromForm] string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            if (user.HasRole(UserRole.Admin))
                return new JsonResult(new { success = false, message = T["core.admin.users.cannotBanAdmin"] });

            user.Roles = UserRole.Banned;
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"User '{user.Username}' (UUID: {user.UUID}) was banned by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Get("core.admin.users.banned", new { name = user.Username }) });
        }

        public async Task<IActionResult> OnPostUnbanUser([FromForm] string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            user.Roles = UserRole.User;
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"User '{user.Username}' (UUID: {user.UUID}) was unbanned by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Get("core.admin.users.unbanned", new { name = user.Username }) });
        }

        public async Task<IActionResult> OnPostLockUser([FromForm] string uuid, [FromForm] int minutes = 60)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            user.LockedUntil = DateTime.UtcNow.AddMinutes(minutes);
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"User '{user.Username}' (UUID: {user.UUID}) was locked for {minutes} minutes by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Plural("core.admin.users.lockedFor", minutes, new { name = user.Username }) });
        }

        public async Task<IActionResult> OnPostUnlockUser([FromForm] string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            user.LockedUntil = null;
            user.FailedLoginAttempts = 0;
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"User '{user.Username}' (UUID: {user.UUID}) was unlocked by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Get("core.admin.users.unlocked", new { name = user.Username }) });
        }

        public async Task<IActionResult> OnPostChangeRole([FromForm] string uuid, [FromForm] UserRole newRole)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            var oldRole = user.Roles;
            user.Roles = newRole;
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"User '{user.Username}' (UUID: {user.UUID}) role changed from {oldRole} to {newRole} by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Get("core.admin.users.roleChanged", new { role = newRole }) });
        }

        public async Task<IActionResult> OnPostResetPassword([FromForm] string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            user.PasswordResetToken = Guid.NewGuid().ToString();
            user.PasswordResetTokenExpiry = DateTime.UtcNow.AddHours(24);
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"Password reset initiated for user '{user.Username}' (UUID: {user.UUID}) by {admin.Username}");

            return new JsonResult(new
            {
                success = true,
                message = $"{T.Get("core.admin.users.resetCreated", new { name = user.Username })} {Request.Scheme}://{Request.Host}{Request.PathBase}/reset-password?email={Uri.EscapeDataString(user.Email ?? string.Empty)}&token={user.PasswordResetToken}",
                resetToken = user.PasswordResetToken
            });
        }

        public async Task<IActionResult> OnPostDisable2FA([FromForm] string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            user.TwoFactorEnabled = false;
            user.TwoFactorSecret = "";
            user.UpdatedAt = DateTime.UtcNow;

            await _database.SaveData(user);
            _userService.InvalidateUserCache(user.Username);
            _logger.Log($"2FA disabled for user '{user.Username}' (UUID: {user.UUID}) by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Get("core.admin.users.twoFactorDisabled", new { name = user.Username }) });
        }

        public async Task<IActionResult> OnPostDeleteUser([FromForm] string uuid)
        {
            var admin = await _userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return Forbid();

            var user = await _database.GetByLinq<User>(u => u.UUID == uuid);
            if (user == null)
                return NotFound();

            if (user.HasRole(UserRole.Admin))
                return new JsonResult(new { success = false, message = T["core.admin.users.cannotDeleteAdmin"] });

            var username = user.Username;
            await _database.Delete<User>(user.Id);
            _userService.InvalidateUserCache(username);
            _logger.Log($"User '{username}' (UUID: {user.UUID}) was deleted by {admin.Username}");

            return new JsonResult(new { success = true, message = T.Get("core.admin.users.deleted", new { name = username }) });
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();
    }
}