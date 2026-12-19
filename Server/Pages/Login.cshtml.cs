using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Database;
using System.ComponentModel.DataAnnotations;

namespace SharpPress.Pages
{
    public class LoginModel : PageModel
    {
        [BindProperty]
        public InputModel Input { get; set; }

        private readonly Logger _logger;
        private readonly FeatherDatabase _database;
        private readonly IAuthenticationService _authService;

        public string? SuccessMessage { get; set; }
        public string? ErrorMessage { get; set; }
        public bool ShowTwoFactor { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? ReturnUrl { get; set; }

        public bool HasReturn => ScreenOptionsModel.IsLocal(ReturnUrl) && (Url == null || Url.IsLocalUrl(ReturnUrl));

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public LoginModel(FeatherDatabase database, IAuthenticationService authService, Logger logger)
        {
            _database = database;
            _authService = authService;
            _logger = logger;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            var isLoggedIn = await _database.GetByColumn<User>("Username", User.Identity?.Name);
            if (isLoggedIn != null)
                return HasReturn ? LocalRedirect(ReturnUrl!) : Redirect("/");

            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!ModelState.IsValid)
                return Page();

            try
            {
                var login = Input.Login.Trim();
                var user = login.Contains('@')
                    ? await _database.GetByColumn<User>("Email", login)
                    : await _database.GetByColumn<User>("Username", login);
                var lockKey = user?.Email ?? login;

                if (await _authService.IsAccountLocked(lockKey))
                {
                    ErrorMessage = T["core.auth.tooManyAttempts"];
                    return Page();
                }

                if (user == null || !_authService.VerifyPassword(Input.Password, user.Password))
                {
                    _authService.RecordFailedLoginAttempt(lockKey);
                    ErrorMessage = T["core.auth.wrongLogin"];
                    return Page();
                }

                if (user.LockedUntil.HasValue && user.LockedUntil > DateTime.UtcNow)
                {
                    ErrorMessage = T["core.auth.lockedByAdmin"];
                    return Page();
                }

                if (user.TwoFactorEnabled)
                {
                    if (string.IsNullOrWhiteSpace(Input.TwoFactorCode))
                    {
                        ShowTwoFactor = true;
                        return Page();
                    }

                    if (!_authService.VerifyTotpCode(user.TwoFactorSecret, Input.TwoFactorCode))
                    {
                        _authService.RecordFailedLoginAttempt(lockKey);
                        ShowTwoFactor = true;
                        ErrorMessage = T["core.auth.badCode"];
                        return Page();
                    }
                }

                _authService.ResetFailedLoginAttempts(lockKey);

                user.LastLogin = DateTime.UtcNow;
                if (_authService.NeedsRehash(user.Password))
                    user.Password = _authService.HashPassword(Input.Password);

                await _database.SaveData(user);

                string token = _authService.GenerateJwtToken(user);
                Response.Cookies.Append("X-Access-Token", token, _authService.CreateAuthCookieOptions());

                if (HasReturn)
                    return LocalRedirect(ReturnUrl!);

                return Redirect(user.HasRole(UserRole.Admin) ? "/admin" : "/");
            }
            catch (Exception ex)
            {
                ErrorMessage = T["core.errors.server"];
                _logger.LogError($"OnPostLogin Error: {ex.Message}");
                return Page();
            }
        }

        public class InputModel
        {
            [Required(ErrorMessage = "core.auth.loginRequired")]
            [StringLength(254)]
            public string Login { get; set; } = "";

            [Required(ErrorMessage = "core.auth.passwordRequired")]
            [DataType(DataType.Password)]
            public string Password { get; set; } = "";

            public string TwoFactorCode { get; set; } = "";

            public bool RememberMe { get; set; }
        }
    }
}