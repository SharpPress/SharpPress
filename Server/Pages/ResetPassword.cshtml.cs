using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Pages
{
    public class ResetPasswordModel : PageModel
    {
        private readonly IUserService _users;

        public ResetPasswordModel(IUserService users)
        {
            _users = users;
        }

        [BindProperty(SupportsGet = true)]
        public string? Email { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Token { get; set; }

        [BindProperty]
        public string NewPassword { get; set; } = string.Empty;

        [BindProperty]
        public string ConfirmPassword { get; set; } = string.Empty;

        public bool Done { get; private set; }

        public string? ErrorMessage { get; private set; }

        public bool HasLink => !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(Token);

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public void OnGet()
        {
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!HasLink)
                return Page();

            if (NewPassword.Length < 8)
            {
                ErrorMessage = T["core.auth.passwordShort"];
                return Page();
            }

            if (NewPassword != ConfirmPassword)
            {
                ErrorMessage = T["core.auth.passwordMismatch"];
                return Page();
            }

            var (success, _) = await _users.ConfirmPasswordResetAsync(new ChangePasswordRequest
            {
                Email = Email!,
                Token = Token!,
                NewPassword = NewPassword
            });

            if (success)
                Done = true;
            else
                ErrorMessage = T["core.auth.resetInvalid"];
            return Page();
        }
    }
}
