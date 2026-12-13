using SharpPress.Plugins;
using SharpPress.Services;

namespace SharpPress.Helpers
{
    public sealed record NavEntry(string Name, string Icon, string? Url, IReadOnlyList<NavEntry> Children, int Order = 0);

    public static class AdminNav
    {
        private static readonly StringComparer Names = StringComparer.CurrentCultureIgnoreCase;

        public static NavEntry Link(string name, string icon, string url)
            => new(name, icon, url, Array.Empty<NavEntry>());

        public static IReadOnlyList<NavEntry> Links(IEnumerable<(string Name, string Icon, string Url)> items)
            => items.Select(item => Link(item.Name, item.Icon, item.Url)).ToList();

        public static IReadOnlyList<NavEntry> PluginEntries(
            IReadOnlyList<AdminMenuItem> items,
            IReadOnlyList<AdminMenuGroup> groups,
            Func<AdminMenuItem, string> itemLabel,
            Func<AdminMenuGroup, string> groupLabel)
        {
            var knownGroups = groups.ToDictionary(group => group.Key, StringComparer.Ordinal);
            var entries = new List<NavEntry>();
            var grouped = new Dictionary<string, List<NavEntry>>(StringComparer.Ordinal);

            foreach (var item in items.Where(item => string.IsNullOrEmpty(item.Group) || (item.Group != AdminMenuGroups.Settings && !knownGroups.ContainsKey(item.Group))))
                entries.Add(new NavEntry(itemLabel(item), item.IconSvg, item.Url, Array.Empty<NavEntry>(), item.Order));

            foreach (var item in items.Where(item => !string.IsNullOrEmpty(item.Group) && item.Group != AdminMenuGroups.Settings && knownGroups.ContainsKey(item.Group)))
            {
                if (!grouped.TryGetValue(item.Group!, out var children))
                {
                    children = new List<NavEntry>();
                    grouped[item.Group!] = children;
                }

                children.Add(new NavEntry(itemLabel(item), item.IconSvg, item.Url, Array.Empty<NavEntry>(), item.Order));
            }

            foreach (var (key, children) in grouped)
            {
                var group = knownGroups[key];
                var sorted = Sorted(children);
                entries.Add(new NavEntry(groupLabel(group), group.IconSvg, sorted[0].Url, sorted, group.Order));
            }

            return Sorted(entries);
        }

        public static IReadOnlyList<NavEntry> SettingsChildren(IReadOnlyList<AdminMenuItem> items, Func<AdminMenuItem, string> itemLabel)
            => Sorted(items
                .Where(item => item.Group == AdminMenuGroups.Settings)
                .Select(item => new NavEntry(itemLabel(item), item.IconSvg, item.Url, Array.Empty<NavEntry>(), item.Order))
                .ToList());

        private static IReadOnlyList<NavEntry> Sorted(IEnumerable<NavEntry> entries)
            => entries.OrderBy(entry => entry.Order).ThenBy(entry => entry.Name, Names).ToList();
    }
}
