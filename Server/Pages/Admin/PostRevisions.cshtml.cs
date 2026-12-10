using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Pages
{
    public sealed record RevisionVersion(int Id, string Title, string Content, DateTime When, string Author);

    public class PostRevisionsModel : PageModel
    {
        private readonly IPostService _postService;
        private readonly IUserService _userService;
        private readonly PostRevisions _revisions;

        public PostRevisionsModel(IPostService postService, IUserService userService, PostRevisions revisions)
        {
            _postService = postService;
            _userService = userService;
            _revisions = revisions;
        }

        public Post? Post { get; private set; }
        public IReadOnlyList<PostRevision> Revisions { get; private set; } = Array.Empty<PostRevision>();
        public RevisionVersion? Left { get; private set; }
        public RevisionVersion? Right { get; private set; }
        public IReadOnlyList<DiffLine> Lines { get; private set; } = Array.Empty<DiffLine>();
        public bool TitleChanged { get; private set; }
        public bool Identical { get; private set; }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnGetAsync(int id, int? left, int? right)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            Post = await _postService.GetPostByIdAsync(id);
            if (Post == null || Post.Status == PostStatus.Trash)
                return Redirect(Request.PathBase + "/admin/posts");

            Revisions = await _revisions.ListAsync(id);

            var leftId = left ?? DefaultLeft();
            var rightId = right ?? DefaultRight();
            if (leftId is null || rightId is null)
                return Page();

            Left = await ResolveAsync(leftId.Value);
            Right = await ResolveAsync(rightId.Value);
            if (Left == null || Right == null)
                return NotFound();

            TitleChanged = Left.Title != Right.Title;
            Lines = RevisionDiff.Compare(RevisionDiff.TextLines(Left.Content), RevisionDiff.TextLines(Right.Content));
            Identical = !TitleChanged && Lines.All(line => line.Kind == DiffKind.Same);
            return Page();
        }

        private int? DefaultLeft() => Revisions.Count switch
        {
            >= 2 => Revisions[1].Id,
            1 => Revisions[0].Id,
            _ => null
        };

        private int? DefaultRight() => Revisions.Count switch
        {
            >= 2 => Revisions[0].Id,
            1 => 0,
            _ => null
        };

        private async Task<RevisionVersion?> ResolveAsync(int revisionId)
        {
            if (revisionId == 0)
                return new RevisionVersion(0, Post!.Title, Post.Content, Post.UpdatedAt, Post.AuthorUsername);

            var revision = await _revisions.GetAsync(Post!.Id, revisionId);
            return revision == null ? null : new RevisionVersion(revision.Id, revision.Title, revision.Content, revision.CreatedAt, revision.AuthorUsername);
        }

        public async Task<IActionResult> OnPostRestoreAsync(int id, int revision)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var post = await _postService.GetPostByIdAsync(id);
            if (post == null || post.Status == PostStatus.Trash)
                return Redirect(Request.PathBase + "/admin/posts");

            var saved = await _revisions.GetAsync(id, revision);
            if (saved == null)
                return NotFound();

            post.Title = saved.Title;
            post.Excerpt = saved.Excerpt;
            post.Content = saved.Content;
            var wanted = PostService.GenerateSlug(string.IsNullOrWhiteSpace(saved.Slug) ? saved.Title : saved.Slug);
            var unique = wanted;
            for (var counter = 1; await _postService.GetPostBySlugAsync(unique) is { } other && other.Id != post.Id; counter++)
                unique = $"{wanted}-{counter}";
            post.Slug = unique;

            try
            {
                await _postService.UpdatePostAsync(post);
            }
            catch (EventCancelledException ex)
            {
                TempData.Notify(AdminNotice.Error(ex.Message));
                return Redirect(Request.PathBase + $"/admin/posts/{id}/revisions");
            }

            await _revisions.RecordAsync(post, user.Username);
            TempData.Notify(AdminNotice.Success(T["core.admin.revisions.restored"]));
            return Redirect(Request.PathBase + $"/admin/posts/{id}/edit");
        }
    }
}
