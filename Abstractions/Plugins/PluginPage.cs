using Microsoft.AspNetCore.Http;

namespace SharpPress.Plugins
{
    public sealed record PageLink(string Label, string Url);

    public sealed class PluginPage
    {
        public string Title { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public IReadOnlyList<string> Templates { get; init; } = Array.Empty<string>();
        public IReadOnlyDictionary<string, object?> Data { get; init; } = new Dictionary<string, object?>();
        public int StatusCode { get; init; } = StatusCodes.Status200OK;
        public string? BodyClass { get; init; }
        public string Head { get; init; } = string.Empty;
        public string? Description { get; init; }
        public string? Robots { get; init; }
        public string? CanonicalPath { get; init; }
        public string? Image { get; init; }
        public string? OgType { get; init; }
        public IReadOnlyList<PageLink> Breadcrumbs { get; init; } = Array.Empty<PageLink>();
        public IReadOnlyList<object> StructuredData { get; init; } = Array.Empty<object>();
    }
}
