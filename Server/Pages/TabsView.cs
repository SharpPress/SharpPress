namespace SharpPress.Pages
{
    public sealed record TabLink(string Href, string Text, bool Current);

    public sealed record TabsView(string Label, IReadOnlyList<TabLink> Links);
}
