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
        public ListView List { get; private set; } = null!;

        public const string Screen = "media";

        public static ListDefinition<MediaItem> Definition(SharpPress.Localization.ITranslator t)
            => new()
            {
                Screen = Screen,
                Columns = new[] { new ListColumn<MediaItem>("date", t["core.admin.list.date"], item => item.CreatedAt, DescendingFirst: true, Primary: true) },
                Statuses = new[]
                {
                    new ListStatus<MediaItem>("all", t["core.admin.media.all"], _ => true),
                    new ListStatus<MediaItem>("image", t["core.admin.media.images"], item => item.MediaType == "image"),
                    new ListStatus<MediaItem>("video", t["core.admin.media.videos"], item => item.MediaType == "video"),
                    new ListStatus<MediaItem>("audio", t["core.admin.media.audio"], item => item.MediaType == "audio"),
                    new ListStatus<MediaItem>("document", t["core.admin.media.documents"], item => item.MediaType is "document" or "other")
                },
                Search = (item, text) => ListTable.Contains(item.FileName, text) || ListTable.Contains(item.AltText, text),
                DefaultOrderBy = "date",
                DefaultOrder = "desc"
            };

        [BindProperty]
        public string AltText { get; set; } = "";

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var stored = HttpContext.RequestServices.GetRequiredService<ScreenOptionsStore>().Get(user.Username, Screen);
            var options = stored == ScreenOptions.Default ? stored with { PerPage = MediaPicker.PageSize } : stored;
            var result = ListTable.Apply(await _mediaService.GetAllAsync(), ListQuery.From(Request.Query), Definition(T), Request.PathBase + "/admin/media", options);
            MediaItems = result.Rows.ToList();
            List = result.View.With(searchLabel: T["core.admin.media.search"], empty: T["core.admin.media.notFound"]);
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

        public async Task<IActionResult> OnGetPickerAsync(string? type, string? q, int page = 1, int? selected = null)
        {
            if (!await IsAdminAsync())
                return Unauthorized();

            return PickerResult(MediaPicker.Build(await _mediaService.GetAllAsync(), type, q, page, selected));
        }

        public async Task<IActionResult> OnPostPickerUploadAsync(string? type)
        {
            if (!await IsAdminAsync())
                return Unauthorized();

            var kind = MediaPicker.Normalize(type);
            var notices = new List<AdminNotice>();
            int? selected = null;
            foreach (var file in Request.Form.Files.Where(file => file.Length > 0))
            {
                try
                {
                    using var stream = file.OpenReadStream();
                    var item = await _mediaService.UploadAsync(stream, file.FileName, file.ContentType, User.Identity?.Name ?? "");
                    if (MediaPicker.Matches(item, kind))
                    {
                        selected = item.Id;
                        continue;
                    }

                    await _mediaService.DeleteAsync(item.Id);
                    notices.Add(AdminNotice.Error(T.Get("core.admin.mediaPicker.wrongType", new { name = file.FileName })));
                }
                catch (EventCancelledException ex)
                {
                    notices.Add(AdminNotice.Error(T.Get("core.admin.media.notUploaded", new { name = file.FileName, reason = ex.Message })));
                }
            }

            return PickerResult(MediaPicker.Build(await _mediaService.GetAllAsync(), kind, null, 1, selected, notices));
        }

        private PartialViewResult PickerResult(MediaPickerView view)
            => new()
            {
                ViewName = "_MediaPicker",
                ViewData = new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary<MediaPickerView>(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(), ModelState) { Model = view }
            };

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnPostUpdateAltTextAsync(int id, string altText)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            await _mediaService.UpdateAltTextAsync(id, altText ?? "");
            return Request.Headers["X-Media-Picker"] == "true" ? new NoContentResult() : RedirectToPage();
        }
    }
}
