using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace SharpPress.Services.Themes
{
    public sealed record ThemePreview(string ThemeId, IReadOnlyDictionary<string, string> Overrides, DateTime ExpiresAt);

    public class ThemePreviewStore
    {
        public const string QueryKey = "sp_preview";

        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
        private readonly ConcurrentDictionary<string, ThemePreview> _previews = new();

        public string Create(string themeId, IReadOnlyDictionary<string, string> overrides)
        {
            Prune();
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            _previews[token] = new ThemePreview(themeId, overrides, DateTime.UtcNow + Lifetime);
            return token;
        }

        public void Update(string token, string themeId, IReadOnlyDictionary<string, string> overrides)
        {
            if (_previews.ContainsKey(token))
                _previews[token] = new ThemePreview(themeId, overrides, DateTime.UtcNow + Lifetime);
        }

        public ThemePreview? Find(string? token)
        {
            if (string.IsNullOrEmpty(token) || !_previews.TryGetValue(token, out var preview))
                return null;

            if (preview.ExpiresAt < DateTime.UtcNow)
            {
                _previews.TryRemove(token, out _);
                return null;
            }

            return preview;
        }

        private void Prune()
        {
            var now = DateTime.UtcNow;
            foreach (var pair in _previews)
            {
                if (pair.Value.ExpiresAt < now)
                    _previews.TryRemove(pair.Key, out _);
            }
        }
    }
}
