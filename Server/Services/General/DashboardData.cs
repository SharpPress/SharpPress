using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Services.Updates;

namespace SharpPress.Services.General
{
    public sealed record Glance(int Posts, int Pages, int Drafts, int Scheduled, int Categories, int Tags, int Media, long Users, int Plugins, bool SearchEnginesDiscouraged);

    public enum UpdateState
    {
        Current,
        Available,
        Failed
    }

    public sealed record UpdateLine(UpdateState State, string? Version, int Count);

    public sealed record DashboardUpdates(UpdateLine Core, UpdateLine Plugins, UpdateLine Themes)
    {
        public bool AllCurrent => Core.State == UpdateState.Current && Plugins.State == UpdateState.Current && Themes.State == UpdateState.Current;
    }

    public interface IDashboardUpdateSources
    {
        Task<UpdateCheck> CoreAsync(CancellationToken cancellationToken);
        Task<int> PluginUpdatesAsync(CancellationToken cancellationToken);
        Task<int> ThemeUpdatesAsync(CancellationToken cancellationToken);
    }

    public sealed record DashboardSnapshot(Glance Glance, IReadOnlyList<Post> Upcoming, IReadOnlyList<Post> Recent, IReadOnlyList<Post> Drafts);

    public static class DashboardData
    {
        public static async Task<DashboardSnapshot> LoadAsync(IServiceProvider services, long users, int plugins)
        {
            var all = await services.GetRequiredService<IPostService>().GetAllPostsAsync();
            var taxonomy = services.GetRequiredService<ITaxonomyService>();
            var categories = await taxonomy.GetAllCategoriesAsync();
            var tags = await taxonomy.GetAllTagsAsync();
            var media = await services.GetRequiredService<IMediaService>().GetAllAsync();
            var discouraged = services.GetService<ConfigManager>()?.Config.SiteSettings?.General?.DiscourageSearchEngines == true;
            var (upcoming, recent) = Activity(all);
            return new DashboardSnapshot(Count(all, categories.Count, tags.Count, media.Count, users, plugins, discouraged), upcoming, recent, RecentDrafts(all));
        }

        public static Glance Count(IEnumerable<Post> posts, int categories, int tags, int media, long users, int plugins, bool discouraged)
        {
            var all = posts.ToList();
            return new Glance(
                all.Count(post => post.Status == PostStatus.Published && post.Type != PostType.Page),
                all.Count(post => post.Status == PostStatus.Published && post.Type == PostType.Page),
                all.Count(post => post.Status == PostStatus.Draft),
                all.Count(post => post.Status == PostStatus.Scheduled),
                categories,
                tags,
                media,
                users,
                plugins,
                discouraged);
        }

        public static (IReadOnlyList<Post> Upcoming, IReadOnlyList<Post> Recent) Activity(IEnumerable<Post> posts, int take = 5)
        {
            var all = posts.ToList();
            var upcoming = all
                .Where(post => post.Status == PostStatus.Scheduled)
                .OrderBy(post => post.ScheduledAt ?? post.UpdatedAt)
                .Take(take)
                .ToList();
            var recent = all
                .Where(post => post.Status == PostStatus.Published)
                .OrderByDescending(post => post.PublishedAt ?? post.UpdatedAt)
                .Take(take)
                .ToList();
            return (upcoming, recent);
        }

        public static IReadOnlyList<Post> RecentDrafts(IEnumerable<Post> posts, int take = 3)
            => posts
                .Where(post => post.Status == PostStatus.Draft)
                .OrderByDescending(post => post.UpdatedAt)
                .Take(take)
                .ToList();

        public static string HtmlFromText(string text)
        {
            var lines = text
                .Replace("\r\n", "\n")
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .Select(line => HtmlEncoder.Default.Encode(line))
                .ToList();
            return lines.Count == 0 ? string.Empty : "<p>" + string.Join("</p><p>", lines) + "</p>";
        }

        public static async Task<DashboardUpdates> CheckAsync(IDashboardUpdateSources sources, CancellationToken cancellationToken)
        {
            var core = await LineAsync(async () =>
            {
                var check = await sources.CoreAsync(cancellationToken);
                if (check.Latest is not { } latest)
                    return new UpdateLine(UpdateState.Failed, null, 0);
                return check.Newer
                    ? new UpdateLine(UpdateState.Available, latest.Version, 0)
                    : new UpdateLine(UpdateState.Current, null, 0);
            });

            var plugins = await LineAsync(async () =>
            {
                var count = await sources.PluginUpdatesAsync(cancellationToken);
                return count > 0
                    ? new UpdateLine(UpdateState.Available, null, count)
                    : new UpdateLine(UpdateState.Current, null, 0);
            });

            var themes = await LineAsync(async () =>
            {
                var count = await sources.ThemeUpdatesAsync(cancellationToken);
                return count > 0
                    ? new UpdateLine(UpdateState.Available, null, count)
                    : new UpdateLine(UpdateState.Current, null, 0);
            });

            return new DashboardUpdates(core, plugins, themes);
        }

        private static async Task<UpdateLine> LineAsync(Func<Task<UpdateLine>> read)
        {
            try
            {
                return await read();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new UpdateLine(UpdateState.Failed, null, 0);
            }
        }
    }

    public static class QuickDraft
    {
        public const int TitleLength = 255;

        public static async Task<Post?> SaveAsync(IPostService posts, string username, string? title, string? content, string untitled)
        {
            var heading = (title ?? string.Empty).Trim();
            var text = (content ?? string.Empty).Trim();
            if (heading.Length == 0 && text.Length == 0)
                return null;

            if (heading.Length == 0)
                heading = untitled;
            if (heading.Length > TitleLength)
                heading = heading[..TitleLength];

            return await posts.CreatePostAsync(new Post
            {
                Title = heading,
                Slug = await posts.GenerateUniqueSlugAsync(heading),
                Content = DashboardData.HtmlFromText(text),
                Status = PostStatus.Draft,
                Type = PostType.BlogPost,
                AuthorUsername = username
            });
        }
    }
}
