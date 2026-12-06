using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
    public class MediaModel : PageModel
    {
        private readonly IMediaService _mediaService;
        private readonly IUserService _userService;

        public MediaModel(IMediaService mediaService, IUserService userService)
        {
            _mediaService = mediaService;
            _userService = userService;
        }

        public List<MediaItem> MediaItems { get; set; } = new();

        [BindProperty]
        public string AltText { get; set; } = "";

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            MediaItems = await _mediaService.GetAllAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostUploadAsync()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var files = Request.Form.Files;
            if (files == null || files.Count == 0)
                return RedirectToPage();

            var uploaded = 0;
            foreach (var file in files)
            {
                if (file.Length == 0) continue;

                try
                {
                    using var stream = file.OpenReadStream();
                    await _mediaService.UploadAsync(stream, file.FileName, file.ContentType, User.Identity.Name);
                    uploaded++;
                }
                catch (EventCancelledException ex)
                {
                    TempData["FlashError"] = T.Get("core.admin.media.notUploaded", new { name = file.FileName, reason = ex.Message });
                }
            }

            if (uploaded > 0)
                TempData["Flash"] = T.Plural("core.admin.media.uploaded", uploaded);

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            await _mediaService.DeleteAsync(id);
            TempData["Flash"] = T["core.admin.media.deleted"];
            return RedirectToPage();
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnPostUpdateAltTextAsync(int id, string altText)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            await _mediaService.UpdateAltTextAsync(id, altText);
            return RedirectToPage();
        }
    }
}
