using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace SharpPress.Pages
{
    public sealed record ListQuery(string Status, string Search, string OrderBy, string Order, int Page, IReadOnlyDictionary<string, string> Filters)
    {
        public static readonly string[] Reserved = { "status", "s", "orderby", "order", "paged", "handler", "bulk-edit" };

        public static ListQuery From(IQueryCollection query)
        {
            var filters = query.Keys
                .Where(key => !Reserved.Contains(key, StringComparer.OrdinalIgnoreCase) && !key.StartsWith("__"))
                .ToDictionary(key => key, key => query[key].ToString(), StringComparer.OrdinalIgnoreCase);
            return new ListQuery(
                query["status"].ToString().Trim(),
                query["s"].ToString().Trim(),
                query["orderby"].ToString().Trim(),
                query["order"].ToString().Trim().ToLowerInvariant(),
                ParsePage(query["paged"].ToString()),
                filters);
        }

        public static int ParsePage(string? value)
            => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var page) && page > 0 ? page : 1;

        public string Filter(string key) => Filters.TryGetValue(key, out var value) ? value : "";

        public string Url(string path, IDictionary<string, string?> changes)
        {
            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = Status,
                ["s"] = Search,
                ["orderby"] = OrderBy,
                ["order"] = Order,
                ["paged"] = Page > 1 ? Page.ToString(CultureInfo.InvariantCulture) : null
            };
            foreach (var (key, value) in Filters)
                values[key] = value;
            foreach (var (key, value) in changes)
                values[key] = value;
            var pairs = values.Where(pair => !string.IsNullOrEmpty(pair.Value)).Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value!)}").ToList();
            return pairs.Count == 0 ? path : path + "?" + string.Join("&", pairs);
        }
    }

    public sealed record ListColumn<T>(string Key, string Label, Func<T, IComparable?>? Sort = null, bool DescendingFirst = false, bool Primary = false);

    public sealed record ListStatus<T>(string Key, string Label, Func<T, bool> Includes, bool AlwaysShown = false);

    public sealed class ListDefinition<T>
    {
        public required string Screen { get; init; }
        public required IReadOnlyList<ListColumn<T>> Columns { get; init; }
        public IReadOnlyList<ListStatus<T>> Statuses { get; init; } = Array.Empty<ListStatus<T>>();
        public Func<T, string, bool>? Search { get; init; }
        public string DefaultOrderBy { get; init; } = "";
        public string DefaultOrder { get; init; } = "asc";
    }

    public sealed record ListColumnView(string Key, string Label, bool Sortable, bool Primary, bool Hidden, string? SortUrl, string? AriaSort);

    public sealed record ListStatusView(string Key, string Label, int Count, bool Current, string Url);

    public sealed record ListBulkAction(string Key, string Label, string? Confirm = null);

    public sealed class ListView
    {
        public required string Path { get; init; }
        public required string Screen { get; init; }
        public required ListQuery Query { get; init; }
        public required IReadOnlyList<ListColumnView> Columns { get; init; }
        public required IReadOnlyList<ListStatusView> Statuses { get; init; }
        public int Total { get; init; }
        public int Page { get; init; }
        public int Pages { get; init; }
        public int PerPage { get; init; }
        public string OrderBy { get; init; } = "";
        public string Order { get; init; } = "asc";
        public bool Searchable { get; init; }
        public bool AnyItems { get; init; }
        public IReadOnlyList<ListBulkAction> BulkActions { get; init; } = Array.Empty<ListBulkAction>();
        public string SearchLabel { get; init; } = "";
        public string Empty { get; init; } = "";

        public bool IsHidden(string column) => Columns.Any(item => item.Key == column && item.Hidden);

        public string PageUrl(int page) => Query.Url(Path, new Dictionary<string, string?> { ["paged"] = page > 1 ? page.ToString(CultureInfo.InvariantCulture) : null });

        public int VisibleColumns => Columns.Count(column => !column.Hidden) + (BulkActions.Count > 0 ? 1 : 0);
    }

    public sealed record ListResult<T>(IReadOnlyList<T> Rows, ListView View);

    public static class ListTable
    {
        public const int DefaultPerPage = 20;
        public const int MaxPerPage = 999;

        public static ListResult<T> Apply<T>(IEnumerable<T> items, ListQuery query, ListDefinition<T> definition, string path, ScreenOptions? options = null)
        {
            var all = items.ToList();
            var perPage = Math.Clamp(options?.PerPage ?? DefaultPerPage, 1, MaxPerPage);
            var hidden = options?.Hidden ?? Array.Empty<string>();

            var status = definition.Statuses.FirstOrDefault(item => item.Key.Equals(query.Status, StringComparison.OrdinalIgnoreCase)) ?? definition.Statuses.FirstOrDefault();
            var statusKey = status?.Key ?? "";
            IEnumerable<T> found = status == null ? all : all.Where(status.Includes);
            if (query.Search.Length > 0 && definition.Search != null)
                found = found.Where(item => definition.Search(item, query.Search));

            var orderBy = definition.Columns.FirstOrDefault(column => column.Sort != null && column.Key.Equals(query.OrderBy, StringComparison.OrdinalIgnoreCase))
                ?? definition.Columns.FirstOrDefault(column => column.Sort != null && column.Key == definition.DefaultOrderBy);
            var order = query.Order is "asc" or "desc"
                ? query.Order
                : orderBy == null ? "asc" : orderBy.Key == definition.DefaultOrderBy && query.OrderBy.Length == 0 ? definition.DefaultOrder : orderBy.DescendingFirst ? "desc" : "asc";
            if (orderBy != null)
                found = order == "desc" ? found.OrderByDescending(orderBy.Sort!, Comparer<IComparable?>.Default) : found.OrderBy(orderBy.Sort!, Comparer<IComparable?>.Default);

            var list = found.ToList();
            var pages = Math.Max(1, (int)Math.Ceiling(list.Count / (double)perPage));
            var page = Math.Min(query.Page, pages);
            var rows = list.Skip((page - 1) * perPage).Take(perPage).ToList();

            var current = query with { Status = statusKey == definition.Statuses.FirstOrDefault()?.Key ? "" : statusKey, Page = page };
            var columns = definition.Columns.Select(column =>
            {
                var sorted = orderBy?.Key == column.Key;
                string? url = null;
                if (column.Sort != null)
                {
                    var next = sorted ? (order == "asc" ? "desc" : "asc") : column.DescendingFirst ? "desc" : "asc";
                    url = current.Url(path, new Dictionary<string, string?> { ["orderby"] = column.Key, ["order"] = next, ["paged"] = null });
                }
                return new ListColumnView(column.Key, column.Label, column.Sort != null, column.Primary, !column.Primary && hidden.Contains(column.Key, StringComparer.OrdinalIgnoreCase), url,
                    sorted ? (order == "asc" ? "ascending" : "descending") : null);
            }).ToList();

            var statuses = definition.Statuses
                .Select((item, index) => (Item: item, Index: index, Count: all.Count(item.Includes)))
                .Where(entry => entry.Index == 0 || entry.Count > 0 || entry.Item.AlwaysShown || entry.Item.Key == statusKey)
                .Select(entry => new ListStatusView(entry.Item.Key, entry.Item.Label, entry.Count, entry.Item.Key == statusKey,
                    current.Url(path, new Dictionary<string, string?> { ["status"] = entry.Index == 0 ? null : entry.Item.Key, ["paged"] = null })))
                .ToList();

            return new ListResult<T>(rows, new ListView
            {
                Path = path,
                Screen = definition.Screen,
                Query = current,
                Columns = columns,
                Statuses = statuses,
                Total = list.Count,
                Page = page,
                Pages = pages,
                PerPage = perPage,
                OrderBy = orderBy?.Key ?? "",
                Order = order,
                Searchable = definition.Search != null,
                AnyItems = all.Count > 0
            });
        }

        public static ListView With(this ListView view, IReadOnlyList<ListBulkAction>? bulk = null, string? searchLabel = null, string? empty = null)
            => new()
            {
                Path = view.Path,
                Screen = view.Screen,
                Query = view.Query,
                Columns = view.Columns,
                Statuses = view.Statuses,
                Total = view.Total,
                Page = view.Page,
                Pages = view.Pages,
                PerPage = view.PerPage,
                OrderBy = view.OrderBy,
                Order = view.Order,
                Searchable = view.Searchable,
                AnyItems = view.AnyItems,
                BulkActions = bulk ?? view.BulkActions,
                SearchLabel = searchLabel ?? view.SearchLabel,
                Empty = empty ?? view.Empty
            };

        public static bool Contains(string? value, string search)
            => !string.IsNullOrEmpty(value) && value.Contains(search, StringComparison.OrdinalIgnoreCase);
    }
}

namespace SharpPress.Pages
{
    public sealed record ListNavView(ListView View, string Which, string FormId);
}

namespace SharpPress.Pages
{
    public sealed record ScreenOptions(int PerPage, IReadOnlyList<string> Hidden)
    {
        public static readonly ScreenOptions Default = new(ListTable.DefaultPerPage, Array.Empty<string>());
    }

    public interface IScreenOptionsStore
    {
        ScreenOptions Get(string? user, string screen);
        ScreenOptions Set(string user, string screen, int perPage, IEnumerable<string> hidden);
    }
}
