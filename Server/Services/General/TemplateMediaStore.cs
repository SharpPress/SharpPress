using System.Text.Json;

namespace SharpPress.Services
{
    public sealed record TemplateMediaEntry(int Id, string Url);

    public sealed class TemplateMediaStore
    {
        private readonly string _path;
        private readonly object _gate = new();

        public TemplateMediaStore() : this(Path.Combine(AppContext.BaseDirectory, "data", "template-media.json"))
        {
        }

        public TemplateMediaStore(string path)
        {
            _path = path;
        }

        public IReadOnlyDictionary<string, TemplateMediaEntry> All()
        {
            lock (_gate)
                return Read();
        }

        public void Set(string name, TemplateMediaEntry entry)
        {
            lock (_gate)
            {
                var all = Read();
                all[name] = entry;
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
            }
        }

        private Dictionary<string, TemplateMediaEntry> Read()
        {
            var empty = new Dictionary<string, TemplateMediaEntry>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(_path))
                return empty;
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, TemplateMediaEntry>>(File.ReadAllText(_path)) is { } stored
                    ? new Dictionary<string, TemplateMediaEntry>(stored, StringComparer.OrdinalIgnoreCase)
                    : empty;
            }
            catch (JsonException)
            {
                return empty;
            }
        }
    }
}
