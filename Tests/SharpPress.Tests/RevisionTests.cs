using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Helpers;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    internal sealed class MemoryRevisionStore : IPostRevisionStore
    {
        private readonly List<PostRevision> _items = new();
        private int _last;

        public Task<List<PostRevision>> ForPostAsync(int postId) => Task.FromResult(_items.Where(item => item.PostId == postId).ToList());

        public Task<PostRevision?> GetAsync(int id) => Task.FromResult(_items.FirstOrDefault(item => item.Id == id));

        public Task AddAsync(PostRevision revision)
        {
            revision.Id = ++_last;
            _items.Add(revision);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(int id)
        {
            _items.RemoveAll(item => item.Id == id);
            return Task.CompletedTask;
        }

        public Task DeleteForPostAsync(int postId)
        {
            _items.RemoveAll(item => item.PostId == postId);
            return Task.CompletedTask;
        }

        public int Count => _items.Count;
    }

    public class RevisionTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        [Fact]
        public void RevisionDiffFindsAddedAndRemovedLines()
        {
            Assert.Equal(new[] { "a", "b" }, RevisionDiff.TextLines("<p>a</p><p>b</p>"));
            Assert.Equal(new[] { "one", "two", "x & y" }, RevisionDiff.TextLines("<h2>one</h2>two<br/>x &amp; y<br>"));
            Assert.Equal(new[] { "first", "second" }, RevisionDiff.TextLines("<li>first</li>\n<blockquote>second</blockquote>"));
            Assert.Empty(RevisionDiff.TextLines(null));

            var before = new[] { "a", "b", "c" };
            var after = new[] { "a", "x", "c", "d" };
            var diff = RevisionDiff.Compare(before, after);
            Assert.Equal(new[] { "a", "b", "x", "c", "d" }, diff.Select(line => line.Text));
            Assert.Equal(new[] { DiffKind.Same, DiffKind.Removed, DiffKind.Added, DiffKind.Same, DiffKind.Added }, diff.Select(line => line.Kind));

            var big = Enumerable.Range(0, 2100).Select(i => "line " + i).ToArray();
            var fallback = RevisionDiff.Compare(big, big.Concat(new[] { "new" }).ToArray());
            Assert.Equal(big.Length + big.Length + 1, fallback.Count);
            Assert.Equal(DiffKind.Removed, fallback[0].Kind);
            Assert.Equal(DiffKind.Added, fallback[^1].Kind);
        }

        [Fact]
        public async Task PostRevisionsKeepsTwentyFiveAndSkipsDuplicates()
        {
            var store = new MemoryRevisionStore();
            var clock = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            var revisions = new PostRevisions(store, () => clock);
            var post = new Post { Id = 3, Title = "Hello", Slug = "hello", Content = "<p>one</p>" };

            Assert.True(await revisions.RecordAsync(post, "admin"));
            Assert.False(await revisions.RecordAsync(post, "admin"));
            Assert.Equal(1, store.Count);

            for (var i = 0; i < PostRevisions.Keep + 5; i++)
            {
                clock = clock.AddMinutes(1);
                post.Content = $"<p>version {i}</p>";
                Assert.True(await revisions.RecordAsync(post, "admin"));
            }

            var kept = await revisions.ListAsync(3);
            Assert.Equal(PostRevisions.Keep, kept.Count);
            Assert.Equal("<p>version 29</p>", kept[0].Content);
            Assert.Equal(kept[0].Id, kept.Select(item => item.Id).Max());
            Assert.Null(await revisions.GetAsync(4, kept[0].Id));
            Assert.Equal(kept[0].Id, (await revisions.GetAsync(3, kept[0].Id))!.Id);
        }

        [Fact]
        public void OneFieldIsListedForEveryPostThatHasIt()
        {
            var values = PostMetaService.ByPost(new[]
            {
                new PostMeta { Id = 3, PostId = 1, MetaValue = "newest" },
                new PostMeta { Id = 1, PostId = 1, MetaValue = "older" },
                new PostMeta { Id = 2, PostId = 7, MetaValue = "other" }
            });

            Assert.Equal(2, values.Count);
            Assert.Equal("newest", values[1]);
            Assert.Equal("other", values[7]);
        }

        [Theory]
        [InlineData("", "secret text", "teaser")]
        [InlineData("hash", "", "")]
        public void ThePublicApiHidesProtectedPosts(string password, string content, string excerpt)
        {
            var post = new Post { Id = 4, Title = "Title", Content = "secret text", Excerpt = "teaser", Password = password };
            var json = System.Text.Json.JsonSerializer.SerializeToElement(Endpoints.PublicPost(post));
            var summary = System.Text.Json.JsonSerializer.SerializeToElement(Endpoints.PublicSummary(post));

            Assert.Equal(excerpt, summary.GetProperty("Excerpt").GetString());
            Assert.False(summary.TryGetProperty("Content", out _));
            Assert.Equal("Title", json.GetProperty("Title").GetString());
            Assert.Equal(content, json.GetProperty("Content").GetString());
            Assert.Equal(excerpt, json.GetProperty("Excerpt").GetString());
        }

        [Fact]
        public void PostPasswordsUnlockOnlyWithTheRightPassword()
        {
            var protection = new EphemeralDataProtectionProvider();
            var post = new Post { Id = 4, Password = "hash-one" };
            var cookie = PostPasswords.Seal(protection, post);

            Assert.Equal("sp_post_4", PostPasswords.CookieName(4));
            Assert.True(PostPasswords.IsUnlocked(protection, post, cookie));
            Assert.False(PostPasswords.IsUnlocked(protection, post, null));
            Assert.False(PostPasswords.IsUnlocked(protection, post, string.Empty));
            Assert.False(PostPasswords.IsUnlocked(protection, post, "tampered"));
            Assert.False(PostPasswords.IsUnlocked(protection, post, "%%%"));
            Assert.False(PostPasswords.IsUnlocked(protection, new Post { Id = 5, Password = "hash-one" }, cookie));

            post.Password = "hash-two";
            Assert.False(PostPasswords.IsUnlocked(protection, post, cookie));
            Assert.True(PostPasswords.IsUnlocked(protection, new Post { Id = 6 }, null));
        }

        [Fact]
        public void SitemapLeavesOutProtectedPosts()
        {
            var index = new PostIndex(
                new[]
                {
                    new Post { Id = 1, Slug = "open", Status = PostStatus.Published, Type = PostType.BlogPost },
                    new Post { Id = 2, Slug = "secret", Status = PostStatus.Published, Type = PostType.BlogPost, Password = "hash" }
                },
                Array.Empty<Category>(), Array.Empty<Tag>(), Array.Empty<PostCategory>(), Array.Empty<PostTag>());

            var sitemap = SitemapBuilder.Build("https://site.test", index, new[] { "/" }).ToString();

            Assert.Contains("https://site.test/blog/open", sitemap);
            Assert.DoesNotContain("secret", sitemap);
        }

        [Theory]
        [InlineData(PostStatus.Draft, true, true)]
        [InlineData(PostStatus.Scheduled, true, true)]
        [InlineData(PostStatus.Draft, false, false)]
        [InlineData(PostStatus.Trash, true, false)]
        [InlineData(PostStatus.Published, true, true)]
        public async Task PreviewResolvesUnpublishedOnlyForAdmins(PostStatus status, bool admin, bool resolved)
        {
            var post = new Post { Id = 8, Slug = "soon", Status = status, Type = PostType.BlogPost };
            var (posts, _) = Fake<IPostService>.Create(new() { ["GetPostBySlugAsync"] = _ => Task.FromResult<Post?>(post) });
            var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
            context.Request.Path = "/blog/soon";
            context.Request.QueryString = new QueryString("?preview=1");
            if (admin)
                context.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Admin") }, "test"));

            var middleware = new SlugRoutingMiddleware(_ => Task.CompletedTask);
            await middleware.InvokeAsync(context, posts, new PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log));

            Assert.Equal(resolved, context.Request.Path.Value == "/PostView");
            Assert.Equal(resolved, context.Items.ContainsKey("ResolvedPost"));
            Assert.Equal(resolved && status != PostStatus.Published, context.Items.ContainsKey(SlugRoutingMiddleware.PreviewKey));
        }
    }
}
