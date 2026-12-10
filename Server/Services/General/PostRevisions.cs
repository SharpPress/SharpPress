using SharpPress.Models;
using SharpPress.Services.Database;

namespace SharpPress.Services.General
{
    public sealed class DatabasePostRevisionStore : IPostRevisionStore
    {
        private readonly FeatherDatabase _db;

        public DatabasePostRevisionStore(FeatherDatabase db)
        {
            _db = db;
        }

        public Task<List<PostRevision>> ForPostAsync(int postId) => _db.GetListByLinq<PostRevision>(revision => revision.PostId == postId);

        public Task<PostRevision?> GetAsync(int id) => _db.GetData<PostRevision>(id);

        public Task AddAsync(PostRevision revision) => _db.SaveData(revision);

        public Task DeleteAsync(int id) => _db.Delete<PostRevision>(id);

        public Task DeleteForPostAsync(int postId) => _db.DeleteByLinq<PostRevision>(revision => revision.PostId == postId);
    }

    public class PostRevisions
    {
        public const int Keep = 25;

        private readonly IPostRevisionStore _store;
        private readonly Func<DateTime> _now;

        public PostRevisions(IPostRevisionStore store, Func<DateTime>? now = null)
        {
            _store = store;
            _now = now ?? (() => DateTime.UtcNow);
        }

        public async Task<bool> RecordAsync(Post post, string username)
        {
            var newestFirst = (await _store.ForPostAsync(post.Id))
                .OrderByDescending(revision => revision.CreatedAt)
                .ThenByDescending(revision => revision.Id)
                .ToList();

            if (newestFirst.Count > 0)
            {
                var newest = newestFirst[0];
                if (newest.Title == post.Title && newest.Slug == post.Slug && newest.Excerpt == post.Excerpt && newest.Content == post.Content)
                    return false;
            }

            await _store.AddAsync(new PostRevision
            {
                PostId = post.Id,
                Title = post.Title,
                Slug = post.Slug,
                Excerpt = post.Excerpt,
                Content = post.Content,
                AuthorUsername = username,
                CreatedAt = _now()
            });

            foreach (var old in newestFirst.Skip(Keep - 1))
                await _store.DeleteAsync(old.Id);

            return true;
        }

        public async Task<List<PostRevision>> ListAsync(int postId)
            => (await _store.ForPostAsync(postId))
                .OrderByDescending(revision => revision.CreatedAt)
                .ThenByDescending(revision => revision.Id)
                .ToList();

        public async Task<PostRevision?> GetAsync(int postId, int revisionId)
        {
            var revision = await _store.GetAsync(revisionId);
            return revision is not null && revision.PostId == postId ? revision : null;
        }
    }
}
