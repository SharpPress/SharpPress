using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using SharpPress.Pages;
using Xunit;

namespace SharpPress.Tests
{
    public class ListTableTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sp-list-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }

        private sealed record Row(int Id, string Name, string Kind, int Size);

        private static readonly ListDefinition<Row> Definition = new()
        {
            Screen = "rows",
            Columns = new[]
            {
                new ListColumn<Row>("name", "Name", row => row.Name, Primary: true),
                new ListColumn<Row>("kind", "Kind"),
                new ListColumn<Row>("size", "Size", row => row.Size, DescendingFirst: true)
            },
            Statuses = new[]
            {
                new ListStatus<Row>("all", "All", _ => true),
                new ListStatus<Row>("big", "Big", row => row.Size >= 50),
                new ListStatus<Row>("empty", "Empty", row => row.Size == 0)
            },
            Search = (row, text) => ListTable.Contains(row.Name, text),
            DefaultOrderBy = "name"
        };

        private static readonly List<Row> Rows = Enumerable.Range(1, 45).Select(i => new Row(i, $"row {i:00}", i % 2 == 0 ? "even" : "odd", i * 2)).ToList();

        private static ListQuery Query(params (string Key, string Value)[] values)
            => ListQuery.From(new QueryCollection(values.ToDictionary(value => value.Key, value => new StringValues(value.Value))));

        [Fact]
        public void PagesHoldTwentyRowsAndClampTheRequestedPage()
        {
            var first = ListTable.Apply(Rows, Query(), Definition, "/admin/rows");
            Assert.Equal(20, first.Rows.Count);
            Assert.Equal(3, first.View.Pages);
            Assert.Equal(45, first.View.Total);
            Assert.Equal("row 01", first.Rows[0].Name);

            Assert.Equal(5, ListTable.Apply(Rows, Query(("paged", "3")), Definition, "/admin/rows").Rows.Count);
            Assert.Equal(3, ListTable.Apply(Rows, Query(("paged", "99")), Definition, "/admin/rows").View.Page);
            Assert.Equal(1, ListTable.Apply(Rows, Query(("paged", "0")), Definition, "/admin/rows").View.Page);
            Assert.Equal(1, ListTable.Apply(Rows, Query(("paged", "abc")), Definition, "/admin/rows").View.Page);
            Assert.Equal(1, ListTable.Apply(Array.Empty<Row>(), Query(), Definition, "/admin/rows").View.Pages);
        }

        [Fact]
        public void ScreenOptionsChangeThePageSizeAndHideColumnsButNotThePrimaryOne()
        {
            var view = ListTable.Apply(Rows, Query(), Definition, "/admin/rows", new ScreenOptions(10, new[] { "kind", "name" })).View;
            Assert.Equal(5, view.Pages);
            Assert.True(view.IsHidden("kind"));
            Assert.False(view.IsHidden("name"));
            Assert.Equal(2, view.Columns.Count(column => !column.Hidden));
            Assert.Equal(20, ListTable.Apply(Rows, Query(), Definition, "/admin/rows", new ScreenOptions(0, Array.Empty<string>())).Rows.Count + 19);
        }

        [Fact]
        public void SortingFlipsOnTheSecondClickAndStartsWhereTheColumnSays()
        {
            var view = ListTable.Apply(Rows, Query(), Definition, "/admin/rows").View;
            var name = view.Columns.Single(column => column.Key == "name");
            Assert.Equal("ascending", name.AriaSort);
            Assert.Contains("orderby=name", name.SortUrl);
            Assert.Contains("order=desc", name.SortUrl);
            var size = view.Columns.Single(column => column.Key == "size");
            Assert.Null(size.AriaSort);
            Assert.Contains("order=desc", size.SortUrl);
            Assert.Null(view.Columns.Single(column => column.Key == "kind").SortUrl);

            var bySize = ListTable.Apply(Rows, Query(("orderby", "size")), Definition, "/admin/rows");
            Assert.Equal(45, bySize.Rows[0].Id);
            Assert.Equal("descending", bySize.View.Columns.Single(column => column.Key == "size").AriaSort);
            Assert.Equal(1, ListTable.Apply(Rows, Query(("orderby", "size"), ("order", "asc")), Definition, "/admin/rows").Rows[0].Id);
            Assert.Equal("row 01", ListTable.Apply(Rows, Query(("orderby", "nope")), Definition, "/admin/rows").Rows[0].Name);
        }

        [Fact]
        public void StatusLinksCountEverythingAndHideEmptyOnes()
        {
            var view = ListTable.Apply(Rows, Query(("status", "big"), ("s", "row 4")), Definition, "/admin/rows").View;
            Assert.Equal(new[] { "all", "big" }, view.Statuses.Select(status => status.Key));
            Assert.Equal(45, view.Statuses[0].Count);
            Assert.Equal(21, view.Statuses[1].Count);
            Assert.True(view.Statuses[1].Current);
            Assert.Equal(6, view.Total);
            Assert.DoesNotContain("status=", view.Statuses[0].Url);
            Assert.Contains("s=row%204", view.Statuses[0].Url);
        }

        [Fact]
        public void UrlsKeepFiltersAndDropTheirOwnPage()
        {
            var view = ListTable.Apply(Rows, Query(("s", "row"), ("kind", "even"), ("paged", "2")), Definition, "/admin/rows").View;
            Assert.Equal("kind", view.Query.Filters.Keys.Single());
            Assert.Equal("/admin/rows?s=row&paged=3&kind=even", view.PageUrl(3));
            Assert.Equal("/admin/rows?s=row&kind=even", view.PageUrl(1));
            Assert.DoesNotContain("paged", view.Columns.Single(column => column.Key == "name").SortUrl);
        }

        [Fact]
        public void ScreenOptionsAreSavedPerUserAndScreen()
        {
            var path = Path.Combine(_root, "screen.json");
            var store = new ScreenOptionsStore(path);
            Assert.Same(ScreenOptions.Default, store.Get("ann", "posts"));
            Assert.Same(ScreenOptions.Default, store.Get(null, "posts"));
            store.Set("Ann", "posts", 5000, new[] { "author", " ", "author", "date" });
            var again = new ScreenOptionsStore(path);
            var saved = again.Get("ann", "POSTS");
            Assert.Equal(ListTable.MaxPerPage, saved.PerPage);
            Assert.Equal(new[] { "author", "date" }, saved.Hidden);
            Assert.Same(ScreenOptions.Default, again.Get("bob", "posts"));
            Assert.Same(ScreenOptions.Default, again.Get("ann", "users"));
            File.WriteAllText(path, "{ broken");
            Assert.Same(ScreenOptions.Default, new ScreenOptionsStore(path).Get("ann", "posts"));
        }
    }
}
