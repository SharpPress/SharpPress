using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Services.Database;

namespace SharpPress.Services.General
{
    public sealed class PostIndex
    {
        private readonly Dictionary<int, List<Category>> _categoriesByPost;
        private readonly Dictionary<int, List<Tag>> _tagsByPost;
        private readonly Dictionary<int, List<Post>> _postsByCategory;
        private readonly Dictionary<int, List<Post>> _postsByTag;
        private readonly List<Category> _categories;
        private readonly List<Tag> _tags;

        public IReadOnlyList<Post> Listed { get; }
        public IReadOnlyList<Post> Published { get; }

        public PostIndex(IEnumerable<Post> posts, IEnumerable<Category> categories, IEnumerable<Tag> tags, IEnumerable<PostCategory> postCategories, IEnumerable<PostTag> postTags)
        {
            Published = posts.Where(post => post.Status == PostStatus.Published)
                .OrderByDescending(post => post.PublishedAt ?? post.CreatedAt)
                .ThenByDescending(post => post.Id)
                .ToList();
            Listed = Published.Where(post => post.Type != PostType.Page).ToList();
            _categories = categories.ToList();
            _tags = tags.ToList();

            var categoryById = _categories.GroupBy(category => category.Id).ToDictionary(group => group.Key, group => group.First());
            var tagById = _tags.GroupBy(tag => tag.Id).ToDictionary(group => group.Key, group => group.First());
            var listedById = Listed.ToDictionary(post => post.Id);

            var categoryLinks = postCategories.Where(link => categoryById.ContainsKey(link.CategoryId)).ToList();
            var tagLinks = postTags.Where(link => tagById.ContainsKey(link.TagId)).ToList();

            _categoriesByPost = categoryLinks.GroupBy(link => link.PostId)
                .ToDictionary(group => group.Key, group => group.Select(link => categoryById[link.CategoryId]).Distinct().OrderBy(category => category.SortOrder).ThenBy(category => category.Name).ToList());
            _tagsByPost = tagLinks.GroupBy(link => link.PostId)
                .ToDictionary(group => group.Key, group => group.Select(link => tagById[link.TagId]).Distinct().OrderBy(tag => tag.Name).ToList());
            _postsByCategory = categoryLinks.Where(link => listedById.ContainsKey(link.PostId)).GroupBy(link => link.CategoryId)
                .ToDictionary(group => group.Key, group => Ordered(group.Select(link => listedById[link.PostId])));
            _postsByTag = tagLinks.Where(link => listedById.ContainsKey(link.PostId)).GroupBy(link => link.TagId)
                .ToDictionary(group => group.Key, group => Ordered(group.Select(link => listedById[link.PostId])));
        }

        private List<Post> Ordered(IEnumerable<Post> posts)
        {
            var set = posts.Distinct().ToHashSet();
            return Listed.Where(set.Contains).ToList();
        }

        public Category? Category(string slug) => _categories.FirstOrDefault(category => string.Equals(category.Slug, slug, StringComparison.OrdinalIgnoreCase));

        public Tag? Tag(string slug) => _tags.FirstOrDefault(tag => string.Equals(tag.Slug, slug, StringComparison.OrdinalIgnoreCase));

        public string? Author(string username) => Listed.Select(post => post.AuthorUsername).FirstOrDefault(name => string.Equals(name, username, StringComparison.OrdinalIgnoreCase));

        public IReadOnlyList<Post> InCategory(int categoryId) => _postsByCategory.TryGetValue(categoryId, out var posts) ? posts : Array.Empty<Post>();

        public IReadOnlyList<Post> WithTag(int tagId) => _postsByTag.TryGetValue(tagId, out var posts) ? posts : Array.Empty<Post>();

        public IReadOnlyList<Post> ByAuthor(string username) => Listed.Where(post => string.Equals(post.AuthorUsername, username, StringComparison.OrdinalIgnoreCase)).ToList();

        public IReadOnlyList<Post> Search(string? term)
        {
            var words = (term ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray();
            if (words.Length == 0)
                return Array.Empty<Post>();

            return Published
                .Select(post => (post, score: Score(post, words)))
                .Where(match => match.score > 0)
                .OrderByDescending(match => match.score)
                .Select(match => match.post)
                .ToList();
        }

        private static int Score(Post post, string[] words)
        {
            var score = 0;
            foreach (var word in words)
            {
                var inTitle = post.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase);
                var inExcerpt = (post.Excerpt ?? string.Empty).Contains(word, StringComparison.CurrentCultureIgnoreCase);
                var inContent = System.Text.RegularExpressions.Regex.Replace(post.Content ?? string.Empty, "<[^>]*>", " ").Contains(word, StringComparison.CurrentCultureIgnoreCase);
                if (!inTitle && !inExcerpt && !inContent)
                    return 0;
                score += (inTitle ? 5 : 0) + (inExcerpt ? 2 : 0) + (inContent ? 1 : 0);
            }

            return score;
        }

        public IReadOnlyList<Category> CategoriesOf(int postId) => _categoriesByPost.TryGetValue(postId, out var categories) ? categories : Array.Empty<Category>();

        public IReadOnlyList<Tag> TagsOf(int postId) => _tagsByPost.TryGetValue(postId, out var tags) ? tags : Array.Empty<Tag>();

        public IReadOnlyList<Post> Related(Post post, int count)
        {
            if (post.Type == PostType.Page)
                return Array.Empty<Post>();

            var tagIds = TagsOf(post.Id).Select(tag => tag.Id).ToHashSet();
            var categoryIds = CategoriesOf(post.Id).Select(category => category.Id).ToHashSet();

            return Listed.Where(other => other.Id != post.Id)
                .Select(other => (other, score: TagsOf(other.Id).Count(tag => tagIds.Contains(tag.Id)) * 2 + CategoriesOf(other.Id).Count(category => categoryIds.Contains(category.Id))))
                .Where(match => match.score > 0)
                .OrderByDescending(match => match.score)
                .Select(match => match.other)
                .Take(count)
                .ToList();
        }

        public (Post? Previous, Post? Next) Adjacent(Post post)
        {
            var index = Listed.ToList().FindIndex(other => other.Id == post.Id);
            if (index < 0)
                return (null, null);

            return (index + 1 < Listed.Count ? Listed[index + 1] : null, index > 0 ? Listed[index - 1] : null);
        }

        public IReadOnlyList<(Category Category, Post Latest)> CategoriesWithPosts()
            => _categories.Where(category => InCategory(category.Id).Count > 0).Select(category => (category, InCategory(category.Id)[0])).ToList();

        public IReadOnlyList<(Tag Tag, Post Latest)> TagsWithPosts()
            => _tags.Where(tag => WithTag(tag.Id).Count > 0).Select(tag => (tag, WithTag(tag.Id)[0])).ToList();

        public IReadOnlyList<(string Author, Post Latest)> Authors()
            => Listed.Where(post => !string.IsNullOrEmpty(post.AuthorUsername))
                .GroupBy(post => post.AuthorUsername, StringComparer.OrdinalIgnoreCase)
                .Select(group => (group.First().AuthorUsername, group.First()))
                .ToList();
    }

    public class PostQueries : IDisposable
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

        private readonly Func<Task<PostIndex>> _load;
        private readonly Func<DateTime> _clock;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly SemaphoreSlim _gate = new(1, 1);
        private PostIndex? _index;
        private DateTime _loadedAt;

        public PostQueries(FeatherDatabase db, IEventBus events)
            : this(async () => new PostIndex(
                await db.GetListByLinq<Post>(post => post.Status == PostStatus.Published),
                await db.GetAll<Category>(),
                await db.GetAll<Tag>(),
                await db.GetAll<PostCategory>(),
                await db.GetAll<PostTag>()), () => DateTime.UtcNow, events)
        {
        }

        public PostQueries(Func<Task<PostIndex>> load, Func<DateTime> clock, IEventBus? events = null)
        {
            _load = load;
            _clock = clock;
            if (events != null)
            {
                _subscriptions.Add(events.Subscribe<PostCreatedEvent>(_ => Invalidate()));
                _subscriptions.Add(events.Subscribe<PostUpdatedEvent>(_ => Invalidate()));
                _subscriptions.Add(events.Subscribe<PostDeletedEvent>(_ => Invalidate()));
                _subscriptions.Add(events.Subscribe<PostPublishedEvent>(_ => Invalidate()));
            }
        }

        public Task Invalidate()
        {
            _index = null;
            return Task.CompletedTask;
        }

        public async Task<PostIndex> IndexAsync()
        {
            var current = _index;
            if (current != null && _clock() - _loadedAt < Lifetime)
                return current;

            await _gate.WaitAsync();
            try
            {
                if (_index != null && _clock() - _loadedAt < Lifetime)
                    return _index;

                var loaded = await _load();
                _index = loaded;
                _loadedAt = _clock();
                return loaded;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
            _gate.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
