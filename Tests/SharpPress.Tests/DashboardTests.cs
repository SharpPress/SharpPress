using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Updates;

namespace SharpPress.Tests
{
    public class DashboardTests
    {
        private static UpdateCheck Release(string version)
            => new("ready", "2.18.8", new ReleaseInfo(version, "https://github.com/SharpPress/SharpPress/releases/tag/v" + version, "https://github.com/SharpPress/SharpPress/releases/download/v" + version + "/SharpPress.zip", new string('A', 64), 1024, null));

        [Fact]
        public void GlanceCountsByStatusAndType()
        {
            var posts = new List<Post>
            {
                new() { Id = 1, Status = PostStatus.Published, Type = PostType.BlogPost },
                new() { Id = 2, Status = PostStatus.Published, Type = PostType.Page },
                new() { Id = 3, Status = PostStatus.Draft, Type = PostType.Page },
                new() { Id = 4, Status = PostStatus.Scheduled, Type = PostType.BlogPost },
                new() { Id = 5, Status = PostStatus.Trash, Type = PostType.BlogPost },
                new() { Id = 6, Status = PostStatus.Archived, Type = PostType.Article }
            };

            Assert.Equal(new Glance(1, 1, 1, 1, 3, 4, 5, 6, 7, true), DashboardData.Count(posts, 3, 4, 5, 6, 7, true));
        }

        [Fact]
        public void ActivityOrdersUpcomingAndRecent()
        {
            var posts = new List<Post>
            {
                new() { Id = 1, Status = PostStatus.Scheduled, ScheduledAt = new DateTime(2026, 7, 3) },
                new() { Id = 2, Status = PostStatus.Scheduled, ScheduledAt = new DateTime(2026, 7, 1) },
                new() { Id = 3, Status = PostStatus.Published, PublishedAt = new DateTime(2026, 5, 1) },
                new() { Id = 4, Status = PostStatus.Published, PublishedAt = new DateTime(2026, 6, 1) },
                new() { Id = 5, Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 6, 2) }
            };

            var (upcoming, recent) = DashboardData.Activity(posts);
            Assert.Equal(new[] { 2, 1 }, upcoming.Select(post => post.Id));
            Assert.Equal(new[] { 4, 3 }, recent.Select(post => post.Id));

            var (firstUpcoming, firstRecent) = DashboardData.Activity(posts, 1);
            Assert.Equal(new[] { 2 }, firstUpcoming.Select(post => post.Id));
            Assert.Equal(new[] { 4 }, firstRecent.Select(post => post.Id));
        }

        [Fact]
        public void RecentDraftsAreTheThreeLatestDrafts()
        {
            var posts = new List<Post>
            {
                new() { Id = 1, Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 1, 1) },
                new() { Id = 2, Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 3, 1) },
                new() { Id = 3, Status = PostStatus.Published, UpdatedAt = new DateTime(2026, 4, 1) },
                new() { Id = 4, Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 2, 1) },
                new() { Id = 5, Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 5, 1) },
                new() { Id = 6, Status = PostStatus.Draft, UpdatedAt = new DateTime(2025, 5, 1) }
            };

            Assert.Equal(new[] { 5, 2, 4 }, DashboardData.RecentDrafts(posts).Select(post => post.Id));
        }

        [Fact]
        public async Task QuickDraftCreatesDraftAndRejectsEmpty()
        {
            var created = new List<Post>();
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["CreatePostAsync"] = args =>
                {
                    var post = (Post)args[0]!;
                    post.Id = 9;
                    created.Add(post);
                    return Task.FromResult(post);
                },
                ["GenerateUniqueSlugAsync"] = args => Task.FromResult("slug-" + (string)args[0]!)
            });

            Assert.Null(await QuickDraft.SaveAsync(posts, "ana", " ", "  \n ", "Untitled"));
            Assert.Empty(created);

            var saved = await QuickDraft.SaveAsync(posts, "ana", null, "Hi <script>x</script>\r\n\r\nSecond & line", "Untitled");
            Assert.NotNull(saved);
            Assert.Equal(9, saved.Id);
            var draft = Assert.Single(created);
            Assert.Equal("Untitled", draft.Title);
            Assert.Equal("slug-Untitled", draft.Slug);
            Assert.Equal(PostStatus.Draft, draft.Status);
            Assert.Equal(PostType.BlogPost, draft.Type);
            Assert.Equal("ana", draft.AuthorUsername);
            Assert.DoesNotContain("<script>", draft.Content);
            Assert.Contains("&lt;script&gt;", draft.Content);
            Assert.Contains("Second &amp; line", draft.Content);
            Assert.Equal(2, draft.Content.Split("</p><p>").Length);

            await QuickDraft.SaveAsync(posts, "ana", "  Plans  ", "x", "Untitled");
            Assert.Equal("Plans", created[1].Title);

            await QuickDraft.SaveAsync(posts, "ana", new string('t', 300), null, "Untitled");
            Assert.Equal(QuickDraft.TitleLength, created[2].Title.Length);
            Assert.Equal(string.Empty, created[2].Content);
        }

        [Fact]
        public async Task UpdatesFragmentShowsEachSource()
        {
            var (offlineCore, _) = Fake<IDashboardUpdateSources>.Create(new()
            {
                ["CoreAsync"] = _ => Task.FromException<UpdateCheck>(new HttpRequestException("offline")),
                ["PluginUpdatesAsync"] = _ => Task.FromResult(2),
                ["ThemeUpdatesAsync"] = _ => Task.FromResult(1)
            });
            var mixed = await DashboardData.CheckAsync(offlineCore, CancellationToken.None);
            Assert.Equal(UpdateState.Failed, mixed.Core.State);
            Assert.Equal(UpdateState.Available, mixed.Plugins.State);
            Assert.Equal(2, mixed.Plugins.Count);
            Assert.Equal(UpdateState.Available, mixed.Themes.State);
            Assert.Equal(1, mixed.Themes.Count);
            Assert.False(mixed.AllCurrent);

            var (newerCore, _) = Fake<IDashboardUpdateSources>.Create(new()
            {
                ["CoreAsync"] = _ => Task.FromResult(Release("2.19.8")),
                ["PluginUpdatesAsync"] = _ => Task.FromException<int>(new TaskCanceledException())
            });
            var newer = await DashboardData.CheckAsync(newerCore, CancellationToken.None);
            Assert.Equal(UpdateState.Available, newer.Core.State);
            Assert.Equal("2.19.8", newer.Core.Version);
            Assert.Equal(UpdateState.Failed, newer.Plugins.State);

            var (brokenPlugins, _) = Fake<IDashboardUpdateSources>.Create(new()
            {
                ["CoreAsync"] = _ => Task.FromResult(new UpdateCheck("failed", "2.18.8", null)),
                ["PluginUpdatesAsync"] = _ => Task.FromException<int>(new JsonException("bad manifest")),
                ["ThemeUpdatesAsync"] = _ => Task.FromException<int>(new HttpRequestException("store offline"))
            });
            var broken = await DashboardData.CheckAsync(brokenPlugins, CancellationToken.None);
            Assert.Equal(UpdateState.Failed, broken.Core.State);
            Assert.Equal(UpdateState.Failed, broken.Plugins.State);
            Assert.Equal(UpdateState.Failed, broken.Themes.State);

            var (current, _) = Fake<IDashboardUpdateSources>.Create(new()
            {
                ["CoreAsync"] = _ => Task.FromResult(Release("2.18.8")),
                ["PluginUpdatesAsync"] = _ => Task.FromResult(0)
            });
            var upToDate = await DashboardData.CheckAsync(current, CancellationToken.None);
            Assert.Equal(UpdateState.Current, upToDate.Core.State);
            Assert.Equal(UpdateState.Current, upToDate.Plugins.State);
            Assert.True(upToDate.AllCurrent);
        }

        [Fact]
        public async Task LoadFillsTheGlanceActivityAndDrafts()
        {
            var posts = new List<Post>
            {
                new() { Id = 1, Status = PostStatus.Published, PublishedAt = new DateTime(2026, 6, 1) },
                new() { Id = 2, Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 6, 2) }
            };
            var (postService, _) = Fake<IPostService>.Create(new()
            {
                ["GetAllPostsAsync"] = _ => Task.FromResult(posts)
            });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create(new()
            {
                ["GetAllCategoriesAsync"] = _ => Task.FromResult(new List<Category> { new() { Id = 1, Name = "News" } }),
                ["GetAllTagsAsync"] = _ => Task.FromResult(new List<Tag>())
            });
            var (media, _) = Fake<IMediaService>.Create(new()
            {
                ["GetAllAsync"] = _ => Task.FromResult(new List<MediaItem> { new() { Id = 1 } })
            });
            var services = PageHarness.Services(registrations =>
            {
                registrations.AddSingleton(postService);
                registrations.AddSingleton(taxonomy);
                registrations.AddSingleton(media);
            });

            var snapshot = await DashboardData.LoadAsync(services, 3, 2);
            Assert.Equal(new Glance(1, 0, 1, 0, 1, 0, 1, 3, 2, false), snapshot.Glance);
            Assert.Equal(new[] { 1 }, snapshot.Recent.Select(post => post.Id));
            Assert.Empty(snapshot.Upcoming);
            Assert.Equal(new[] { 2 }, snapshot.Drafts.Select(post => post.Id));
        }
    }
}
