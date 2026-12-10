using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Services;

namespace SharpPress.Pages
{
    public class ForgotPasswordModel : PageModel
    {
        [BindProperty]
        public string Login { get; set; } = string.Empty;

        public bool Sent { get; private set; }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnPostAsync()
        {
            var services = HttpContext.RequestServices;
            var user = await services.GetRequiredService<IUserService>().StartPasswordResetAsync(Login);
            if (user != null)
            {
                var link = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/reset-password?email={Uri.EscapeDataString(user.Email)}&token={user.PasswordResetToken}";
                var body = T.Get("core.auth.resetEmailBody", new { name = user.Username, link });
                try
                {
                    await services.GetRequiredService<IEmailService>().SendAsync(user.Email, T["core.auth.resetEmailSubject"], body);
                }
                catch (Exception ex)
                {
                    services.GetRequiredService<Logger>().LogError($"Password reset email for '{user.Username}' could not be sent: {ex.Message}");
                }
            }

            Sent = true;
            return Page();
        }
    }
}
