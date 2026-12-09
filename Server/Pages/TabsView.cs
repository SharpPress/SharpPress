namespace SharpPress.Pages
{
    public sealed record TabLink(string Href, string Text, bool Current, string? Panel = null);

    public sealed record TabsView(string Label, IReadOnlyList<TabLink> Links);
}
