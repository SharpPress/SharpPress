using SharpPress.Models;

namespace SharpPress.Pages
{
    public sealed record MediaFieldView(string Id, string Name, string? Value, string Type = "image", string? Default = null, string? AltField = null);

    public sealed class MediaPickerView
    {
        public string Type { get; init; } = MediaPicker.Image;
        public string Query { get; init; } = "";
        public int Page { get; init; } = 1;
        public IReadOnlyList<MediaItem> Items { get; init; } = Array.Empty<MediaItem>();
        public bool HasMore { get; init; }
        public int? Selected { get; init; }
        public bool LibraryEmpty { get; init; }
        public IReadOnlyList<AdminNotice> Notices { get; init; } = Array.Empty<AdminNotice>();
    }

    public static class MediaPicker
    {
        public const string Image = "image";
        public const string Video = "video";
        public const string Audio = "audio";
        public const string File = "file";
        public const int PageSize = 40;

        public static string Normalize(string? type)
            => type?.Trim().ToLowerInvariant() switch
            {
                Video => Video,
                Audio => Audio,
                File => File,
                _ => Image
            };

        public static bool Matches(MediaItem item, string type)
            => Normalize(type) == File || string.Equals(item.MediaType, Normalize(type), StringComparison.OrdinalIgnoreCase);

        public static string UrlOf(MediaItem item) => "/media/" + item.FilePath;

        public static string PreviewOf(MediaItem item)
            => string.IsNullOrEmpty(item.ThumbnailPath) ? UrlOf(item) : "/media/thumbnails/" + item.ThumbnailPath;

        public static MediaPickerView Build(IEnumerable<MediaItem> all, string? type, string? query, int page, int? selected = null, IReadOnlyList<AdminNotice>? notices = null)
        {
            var kind = Normalize(type);
            var search = query?.Trim() ?? "";
            var ofType = all.Where(item => Matches(item, kind)).ToList();
            var found = ofType
                .Where(item => search.Length == 0
                    || item.FileName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || item.AltText.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => item.CreatedAt)
                .ThenByDescending(item => item.Id)
                .ToList();
            var pages = Math.Max(1, page);
            var shown = found.Take(pages * PageSize).ToList();
            if (selected is { } id && shown.All(item => item.Id != id) && found.FirstOrDefault(item => item.Id == id) is { } chosen)
                shown.Insert(0, chosen);

            return new MediaPickerView
            {
                Type = kind,
                Query = search,
                Page = pages,
                Items = shown,
                HasMore = found.Count > pages * PageSize,
                Selected = selected,
                LibraryEmpty = ofType.Count == 0,
                Notices = notices ?? Array.Empty<AdminNotice>()
            };
        }

        public static string Accept(string type)
            => Normalize(type) switch
            {
                Image => "image/*",
                Video => "video/*",
                Audio => "audio/*",
                _ => ""
            };
    }
}
