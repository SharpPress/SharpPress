using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Pages
{
    public class ScreenOptionsModel : PageModel
    {
        private readonly ScreenOptionsStore _store;
        private readonly IUserService _users;

        public ScreenOptionsModel(ScreenOptionsStore store, IUserService users)
        {
            _store = store;
            _users = users;
        }

        public static bool IsLocal(string? url)
            => !string.IsNullOrEmpty(url) && url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));

        public IActionResult OnGet() => Redirect(Request.PathBase + "/admin");

        public async Task<IActionResult> OnPostAsync(string screen, int perPage, string[]? columns, string[]? shown, string? returnUrl)
        {
            var user = await _users.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            if (!string.IsNullOrWhiteSpace(screen))
            {
                var visible = new HashSet<string>(shown ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                _store.Set(user.Username, screen, perPage <= 0 ? ListTable.DefaultPerPage : perPage, (columns ?? Array.Empty<string>()).Where(column => !visible.Contains(column)));
            }

            return IsLocal(returnUrl) ? LocalRedirect(returnUrl!) : Redirect(Request.PathBase + "/admin");
        }
    }
}
