using System.Net;
using System.Text.RegularExpressions;

namespace SharpPress.Services.General
{
    public enum DiffKind { Same, Added, Removed }

    public sealed record DiffLine(DiffKind Kind, string Text);

    public static class RevisionDiff
    {
        private const int MaxCells = 4_000_000;

        private static readonly Regex LineBreak = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex BlockEnd = new(@"</(?:p|h[1-6]|li|blockquote|div|pre)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AnyTag = new("<[^>]+>", RegexOptions.Compiled);

        public static IReadOnlyList<string> TextLines(string? html)
        {
            var text = LineBreak.Replace(html ?? string.Empty, "\n");
            text = BlockEnd.Replace(text, "\n");
            text = AnyTag.Replace(text, string.Empty);
            return WebUtility.HtmlDecode(text)
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
        }

        public static IReadOnlyList<DiffLine> Compare(IReadOnlyList<string> before, IReadOnlyList<string> after)
        {
            var result = new List<DiffLine>();
            if ((long)before.Count * after.Count > MaxCells)
            {
                result.AddRange(before.Select(line => new DiffLine(DiffKind.Removed, line)));
                result.AddRange(after.Select(line => new DiffLine(DiffKind.Added, line)));
                return result;
            }

            var n = before.Count;
            var m = after.Count;
            var table = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    table[i, j] = before[i] == after[j]
                        ? table[i + 1, j + 1] + 1
                        : Math.Max(table[i + 1, j], table[i, j + 1]);

            var a = 0;
            var b = 0;
            while (a < n && b < m)
            {
                if (before[a] == after[b])
                {
                    result.Add(new DiffLine(DiffKind.Same, before[a]));
                    a++;
                    b++;
                }
                else if (table[a + 1, b] >= table[a, b + 1])
                {
                    result.Add(new DiffLine(DiffKind.Removed, before[a]));
                    a++;
                }
                else
                {
                    result.Add(new DiffLine(DiffKind.Added, after[b]));
                    b++;
                }
            }

            while (a < n)
                result.Add(new DiffLine(DiffKind.Removed, before[a++]));
            while (b < m)
                result.Add(new DiffLine(DiffKind.Added, after[b++]));
            return result;
        }
    }
}
