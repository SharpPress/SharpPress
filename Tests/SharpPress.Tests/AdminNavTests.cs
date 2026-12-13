using SharpPress.Helpers;
using SharpPress.Plugins;
using SharpPress.Services;
using Xunit;

namespace SharpPress.Tests
{
    public class AdminNavTests
    {
        private static AdminMenuItem Item(string name, string url, int order = 0, string? group = null) => new()
        {
            ResponsiblePlugin = "p",
            Name = name,
            IconSvg = "<svg></svg>",
            Url = url,
            Order = order,
            Group = group
        };

        private static AdminMenuGroup Group(string key, string name, int order = 0) => new()
        {
            ResponsiblePlugin = "p",
            Key = key,
            Name = name,
            IconSvg = "<svg></svg>",
            Order = order
        };

        private static string Label(AdminMenuItem item) => item.Name;

        private static string GroupLabel(AdminMenuGroup group) => group.Name;

        [Fact]
        public void UngroupedItemsStayAtTheTopLevelInOrder()
        {
            var items = new[] { Item("Second", "/b", 2), Item("First", "/a", 1) };

            var entries = AdminNav.PluginEntries(items, Array.Empty<AdminMenuGroup>(), Label, GroupLabel);

            Assert.Equal(new[] { "First", "Second" }, entries.Select(entry => entry.Name));
            Assert.All(entries, entry => Assert.Empty(entry.Children));
        }

        [Fact]
        public void ItemsWithTheSameGroupShareOneParentEntry()
        {
            var groups = new[] { Group("shop", "Shop", 5) };
            var items = new[]
            {
                Item("Orders", "/admin/shop/orders", 2, "shop"),
                Item("Products", "/admin/shop/products", 1, "shop"),
                Item("Tools", "/admin/tools")
            };

            var entries = AdminNav.PluginEntries(items, groups, Label, GroupLabel);

            var parent = Assert.Single(entries, entry => entry.Children.Count > 0);
            Assert.Equal("Shop", parent.Name);
            Assert.Equal("/admin/shop/products", parent.Url);
            Assert.Equal(new[] { "Products", "Orders" }, parent.Children.Select(child => child.Name));
            Assert.Contains(entries, entry => entry.Name == "Tools" && entry.Url == "/admin/tools");
        }

        [Fact]
        public void AGroupWithoutRegisteredParentFallsBackToTopLevel()
        {
            var items = new[] { Item("Lost", "/admin/lost", 1, "missing") };

            var entries = AdminNav.PluginEntries(items, Array.Empty<AdminMenuGroup>(), Label, GroupLabel);

            Assert.Equal("Lost", Assert.Single(entries).Name);
        }

        [Fact]
        public void PluginSettingsAreNotTopLevelEntries()
        {
            var items = new[]
            {
                Item("Ads settings", "/admin/plugin-settings/Ads", 90, AdminMenuGroups.Settings),
                Item("Plain", "/admin/plain", 1)
            };

            var entries = AdminNav.PluginEntries(items, Array.Empty<AdminMenuGroup>(), Label, GroupLabel);

            Assert.Equal(new[] { "Plain" }, entries.Select(entry => entry.Name));
        }

        [Fact]
        public void SettingsChildrenCollectTheSettingsItemsInOrder()
        {
            var items = new[]
            {
                Item("Ads", "/admin/plugin-settings/Ads", 90, AdminMenuGroups.Settings),
                Item("Blog", "/admin/plugin-settings/Blog", 10, AdminMenuGroups.Settings),
                Item("Other", "/admin/other", 1)
            };

            var children = AdminNav.SettingsChildren(items, Label);

            Assert.Equal(new[] { "Blog", "Ads" }, children.Select(child => child.Name));
        }

        [Fact]
        public void LinksBuildLeafEntries()
        {
            var entries = AdminNav.Links(new[] { ("Posts", "<svg/>", "/admin/posts") });

            var entry = Assert.Single(entries);
            Assert.Equal("/admin/posts", entry.Url);
            Assert.Empty(entry.Children);
        }

        [Fact]
        public void TheMenuServiceKeepsOneGroupPerKeyAndCanRemoveIt()
        {
            var menu = new AdminMenuService();
            var first = Group("tools", "First", 1);
            var second = Group("tools", "Second", 2);

            menu.RegisterGroup(first);
            menu.RegisterGroup(second);

            var stored = Assert.Single(menu.GetGroups());
            Assert.Equal("First", stored.Name);

            menu.UnRegisterGroup(first);
            Assert.Empty(menu.GetGroups());
        }

        [Fact]
        public void AGroupLinksToItsFirstPage()
        {
            var groups = new[] { Group("tools", "Tools", 1) };
            var items = new[]
            {
                Item("Second", "/admin/second", 2, "tools"),
                Item("First", "/admin/first", 1, "tools")
            };

            var parent = Assert.Single(AdminNav.PluginEntries(items, groups, Label, GroupLabel));

            Assert.Equal("/admin/first", parent.Url);
            Assert.Equal(new[] { "First", "Second" }, parent.Children.Select(child => child.Name));
        }
    }
}
