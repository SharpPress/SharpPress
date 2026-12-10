using SharpPress.Models;

namespace SharpPress.Services.General
{
    public class PostTrash
    {
        public const string StatusKey = "_sp_trash_meta_status";
        public const string TimeKey = "_sp_trash_meta_time";
        public const string Suffix = "__trashed";
        public static readonly TimeSpan Days = TimeSpan.FromDays(30);

        private readonly IPostService _posts;
        private readonly IPostMetaService _meta;
        private readonly Func<DateTime> _now;

        public PostTrash(IPostService posts, IPostMetaService meta) : this(posts, meta, () => DateTime.UtcNow)
        {
        }

        public PostTrash(IPostService posts, IPostMetaService meta, Func<DateTime> now)
        {
            _posts = posts;
            _meta = meta;
            _now = now;
        }

        public static string TrashedSlug(string slug)
            => slug.EndsWith(Suffix, StringComparison.Ordinal) ? slug : slug + Suffix;

        public static string UntrashedSlug(string slug)
        {
            var plain = slug.EndsWith(Suffix, StringComparison.Ordinal) ? slug[..^Suffix.Length] : slug;
            return plain.Length == 0 ? "untitled" : plain;
        }

        public static PostStatus RestoredStatus(string? stored)
            => int.TryParse(stored, out var old) && Enum.IsDefined(typeof(PostStatus), old) && old != (int)PostStatus.Trash
                ? (PostStatus)old
                : PostStatus.Draft;

        public static DateTime TrashedAt(string? stored, DateTime fallback)
            => DateTime.TryParse(stored, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed) ? parsed : fallback;

        public async Task<bool> TrashAsync(int id)
        {
            var post = await _posts.GetPostByIdAsync(id);
            if (post == null || post.Status == PostStatus.Trash)
                return false;

            await _meta.SetAsync(id, StatusKey, ((int)post.Status).ToString());
            await _meta.SetAsync(id, TimeKey, _now().ToString("O"));
            post.Status = PostStatus.Trash;
            post.Slug = TrashedSlug(post.Slug);
            await _posts.UpdatePostAsync(post);
            return true;
        }

        public async Task<bool> RestoreAsync(int id)
        {
            var post = await _posts.GetPostByIdAsync(id);
            if (post == null || post.Status != PostStatus.Trash)
                return false;

            post.Status = RestoredStatus(await _meta.GetAsync(id, StatusKey));
            var wanted = UntrashedSlug(post.Slug);
            var slug = wanted;
            for (var counter = 1; await _posts.GetPostBySlugAsync(slug) is { } other && other.Id != id; counter++)
                slug = $"{wanted}-{counter}";
            post.Slug = slug;

            await _meta.SetAsync(id, StatusKey, null);
            await _meta.SetAsync(id, TimeKey, null);
            await _posts.UpdatePostAsync(post);
            return true;
        }

        public async Task<int> EmptyAsync(bool expiredOnly = false)
        {
            var removed = 0;
            foreach (var post in await _posts.GetPostsByStatusAsync(PostStatus.Trash))
            {
                if (expiredOnly && TrashedAt(await _meta.GetAsync(post.Id, TimeKey), post.UpdatedAt) > _now() - Days)
                    continue;
                await _posts.DeletePostAsync(post.Id);
                removed++;
            }
            return removed;
        }
    }
}
