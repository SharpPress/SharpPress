using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using SharpPress.Localization;

namespace SharpPress.Services.Localization
{
    public sealed class TranslationEntry
    {
        public string? Text { get; init; }
        public IReadOnlyDictionary<string, string> Forms { get; init; } = new Dictionary<string, string>();
    }

    public class TranslationRegistry
    {
        public const string CoreOwner = "core";
        public const string DefaultCulture = "en";

        private readonly ConcurrentDictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<(string Owner, string Culture), IReadOnlyDictionary<string, TranslationEntry>> _cache = new();
        private readonly ConcurrentDictionary<(string Owner, string Culture), Dictionary<string, TranslationEntry>> _overrides = new();

        public TranslationRegistry() : this(Path.Combine(AppContext.BaseDirectory, "lang"))
        {
        }

        public TranslationRegistry(string coreDirectory)
        {
            _sources[CoreOwner] = coreDirectory;
        }

        public static string PluginOwner(string pluginName) => "plugin:" + pluginName;

        public ITranslator ForPlugin(string? pluginName)
            => string.IsNullOrEmpty(pluginName) ? For(CoreOwner) : For(PluginOwner(pluginName), CoreOwner);

        public IDisposable? RegisterPlugin(string pluginName, Assembly assembly, string directory)
            => ExtractTranslations(assembly, directory) is { } extracted ? Register(PluginOwner(pluginName), extracted) : null;

        public static string? ExtractTranslations(Assembly assembly, string target)
        {
            var found = false;
            foreach (var resource in assembly.GetManifestResourceNames())
            {
                var parts = resource.Split('.');
                if (parts.Length < 3 || !parts[^1].Equals("json", StringComparison.OrdinalIgnoreCase) || !parts[^3].Equals("lang", StringComparison.OrdinalIgnoreCase) || !IsValidCultureName(parts[^2]))
                    continue;

                using var stream = assembly.GetManifestResourceStream(resource)!;
                if (!found)
                {
                    if (Directory.Exists(target))
                        Directory.Delete(target, true);
                    Directory.CreateDirectory(target);
                    found = true;
                }

                using var file = File.Create(Path.Combine(target, parts[^2] + ".json"));
                stream.CopyTo(file);
            }

            return found ? target : null;
        }

        public event Action? Changed;

        public IReadOnlyDictionary<string, string> Sources => new Dictionary<string, string>(_sources);

        public IDisposable Register(string owner, string directory)
        {
            _sources[owner] = directory;
            Invalidate(owner);
            return new Registration(() =>
            {
                if (_sources.TryGetValue(owner, out var current) && current == directory)
                    _sources.TryRemove(owner, out _);
                Invalidate(owner);
            });
        }

        public void Unregister(string owner)
        {
            _sources.TryRemove(owner, out _);
            Invalidate(owner);
        }

        public void Invalidate(string? owner = null)
        {
            foreach (var key in _cache.Keys.Where(key => owner == null || string.Equals(key.Owner, owner, StringComparison.OrdinalIgnoreCase)))
                _cache.TryRemove(key, out _);
            Changed?.Invoke();
        }

        public void SetOverrides(string owner, string culture, IReadOnlyDictionary<string, string> values)
        {
            _overrides[(owner, culture.ToLowerInvariant())] = values.ToDictionary(pair => pair.Key, pair => new TranslationEntry { Text = pair.Value });
            Changed?.Invoke();
        }

        public IReadOnlyList<string> AvailableCultures(string owner = CoreOwner)
        {
            if (!_sources.TryGetValue(owner, out var directory) || !Directory.Exists(directory))
                return new[] { DefaultCulture };

            var cultures = Directory.EnumerateFiles(directory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => name != null && IsValidCultureName(name))
                .Select(name => name!)
                .ToList();
            if (!cultures.Contains(DefaultCulture, StringComparer.OrdinalIgnoreCase))
                cultures.Insert(0, DefaultCulture);
            return cultures.OrderBy(name => name == DefaultCulture ? 0 : 1).ThenBy(name => name).ToList();
        }

        public static bool IsValidCultureName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 20 || name.Any(c => !char.IsLetterOrDigit(c) && c != '-'))
                return false;

            try
            {
                return !string.IsNullOrEmpty(CultureInfo.GetCultureInfo(name, true).Name);
            }
            catch (CultureNotFoundException)
            {
                return false;
            }
        }

        public static IReadOnlyList<string> FallbackChain(string culture)
        {
            var chain = new List<string>();
            var current = culture;
            while (!string.IsNullOrEmpty(current))
            {
                chain.Add(current);
                var dash = current.LastIndexOf('-');
                current = dash > 0 ? current[..dash] : string.Empty;
            }

            if (!chain.Contains(DefaultCulture, StringComparer.OrdinalIgnoreCase))
                chain.Add(DefaultCulture);
            return chain;
        }

        public IReadOnlyDictionary<string, TranslationEntry> Catalog(string owner, string culture)
            => _cache.GetOrAdd((owner, culture.ToLowerInvariant()), key => Load(key.Owner, key.Culture));

        public TranslationEntry? Find(IReadOnlyList<string> owners, string key, string culture)
        {
            foreach (var name in FallbackChain(culture.ToLowerInvariant()))
            {
                foreach (var owner in owners)
                {
                    if (_overrides.TryGetValue((owner, name), out var overridden) && overridden.TryGetValue(key, out var custom))
                        return custom;
                    if (Catalog(owner, name).TryGetValue(key, out var entry))
                        return entry;
                }
            }

            return null;
        }

        public ITranslator For(params string[] owners)
            => new Translator(this, owners.Length == 0 ? new[] { CoreOwner } : owners.Contains(CoreOwner) ? owners : owners.Append(CoreOwner).ToArray());

        private IReadOnlyDictionary<string, TranslationEntry> Load(string owner, string culture)
        {
            var result = new Dictionary<string, TranslationEntry>(StringComparer.Ordinal);
            if (!_sources.TryGetValue(owner, out var directory))
                return result;

            var path = Path.Combine(directory, culture + ".json");
            if (!File.Exists(path))
            {
                var match = Directory.Exists(directory)
                    ? Directory.EnumerateFiles(directory, "*.json").FirstOrDefault(file => string.Equals(Path.GetFileNameWithoutExtension(file), culture, StringComparison.OrdinalIgnoreCase))
                    : null;
                if (match == null)
                    return result;
                path = match;
            }

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                Flatten(document.RootElement, string.Empty, result);
            }
            catch (JsonException)
            {
                return result;
            }
            catch (IOException)
            {
                return result;
            }

            return result;
        }

        private static readonly HashSet<string> PluralForms = new(StringComparer.Ordinal) { "zero", "one", "two", "few", "many", "other" };

        private static void Flatten(JsonElement element, string prefix, Dictionary<string, TranslationEntry> result)
        {
            foreach (var property in element.EnumerateObject())
            {
                var key = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
                switch (property.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        result[key] = new TranslationEntry { Text = property.Value.GetString() };
                        break;
                    case JsonValueKind.Object when property.Value.EnumerateObject().Any() && property.Value.EnumerateObject().All(item => PluralForms.Contains(item.Name) && item.Value.ValueKind == JsonValueKind.String):
                        result[key] = new TranslationEntry { Forms = property.Value.EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetString() ?? string.Empty) };
                        break;
                    case JsonValueKind.Object:
                        Flatten(property.Value, key, result);
                        break;
                }
            }
        }

        private sealed class Registration : IDisposable
        {
            private Action? _dispose;

            public Registration(Action dispose) => _dispose = dispose;

            public void Dispose()
            {
                _dispose?.Invoke();
                _dispose = null;
            }
        }
    }

    public sealed class Translator : ITranslator
    {
        private readonly TranslationRegistry _registry;
        private readonly IReadOnlyList<string> _owners;
        private readonly CultureInfo? _fixedCulture;

        public Translator(TranslationRegistry registry, IReadOnlyList<string> owners, CultureInfo? culture = null)
        {
            _registry = registry;
            _owners = owners;
            _fixedCulture = culture;
        }

        public CultureInfo Culture => _fixedCulture ?? CultureInfo.CurrentUICulture;

        public bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;

        public string this[string key] => Get(key);

        public string Number(IFormattable value, string? format = null) => CultureFormat.Number(value, Culture, format);

        public string Date(DateTime value, string format = "D") => CultureFormat.Date(value, Culture, format);

        public bool Has(string key) => _registry.Find(_owners, key, CultureName) != null;

        private string CultureName => string.IsNullOrEmpty(Culture.Name) ? TranslationRegistry.DefaultCulture : Culture.Name;

        public string Get(string key, object? args = null)
        {
            var entry = _registry.Find(_owners, key, CultureName);
            var text = entry?.Text ?? (entry?.Forms.TryGetValue("other", out var other) == true ? other : null) ?? key;
            return Format(text, args);
        }

        public string Plural(string key, long count, object? args = null)
        {
            var entry = _registry.Find(_owners, key, CultureName);
            string text;
            if (entry == null)
                text = key;
            else if (entry.Forms.Count == 0)
                text = entry.Text ?? key;
            else
            {
                var form = PluralRules.Category(CultureName, count);
                text = entry.Forms.TryGetValue(form, out var chosen) ? chosen : entry.Forms.TryGetValue("other", out var fallback) ? fallback : key;
            }

            var values = Arguments(args);
            values["count"] = count;
            return Format(text, values);
        }

        private string Format(string text, object? args)
        {
            if (args == null || text.IndexOf('{') < 0)
                return text;

            var values = args as IDictionary<string, object?> ?? Arguments(args);
            var builder = new StringBuilder(text.Length + 16);
            var i = 0;
            while (i < text.Length)
            {
                var open = text.IndexOf('{', i);
                var close = open < 0 ? -1 : text.IndexOf('}', open + 1);
                if (open < 0 || close < 0)
                {
                    builder.Append(text, i, text.Length - i);
                    break;
                }

                builder.Append(text, i, open - i);
                var name = text.Substring(open + 1, close - open - 1);
                if (values.TryGetValue(name, out var value))
                    builder.Append(CultureFormat.Value(value, Culture));
                else
                    builder.Append(text, open, close - open + 1);
                i = close + 1;
            }

            return builder.ToString();
        }

        private static Dictionary<string, object?> Arguments(object? args)
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            switch (args)
            {
                case null:
                    break;
                case IDictionary<string, object?> dictionary:
                    foreach (var pair in dictionary)
                        values[pair.Key] = pair.Value;
                    break;
                case IReadOnlyDictionary<string, string> strings:
                    foreach (var pair in strings)
                        values[pair.Key] = pair.Value;
                    break;
                default:
                    foreach (var property in args.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                        values[property.Name] = property.GetValue(args);
                    break;
            }

            return values;
        }
    }

    public static class PluralRules
    {
        public static string Category(string culture, long count)
        {
            var language = culture.Split('-')[0].ToLowerInvariant();
            var n = Math.Abs(count);
            return language switch
            {
                "fa" or "hi" or "bn" or "am" or "zu" => n <= 1 ? "one" : "other",
                "fr" or "pt" => n <= 1 ? "one" : "other",
                "ja" or "zh" or "ko" or "th" or "vi" or "id" or "ms" or "tr" => "other",
                "ar" => n == 0 ? "zero" : n == 1 ? "one" : n == 2 ? "two" : n % 100 is >= 3 and <= 10 ? "few" : n % 100 is >= 11 and <= 99 ? "many" : "other",
                "ru" or "uk" or "be" => n % 10 == 1 && n % 100 != 11 ? "one" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "few" : "many",
                "pl" => n == 1 ? "one" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "few" : "many",
                _ => n == 1 ? "one" : "other"
            };
        }
    }
}
