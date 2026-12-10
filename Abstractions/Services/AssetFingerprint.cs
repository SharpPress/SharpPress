using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace SharpPress.Services
{
    public static class AssetFingerprint
    {
        private sealed record Known(DateTime Written, long Length, string Hash);

        private static readonly ConcurrentDictionary<string, Known> Files = new(StringComparer.OrdinalIgnoreCase);

        public static string Of(ReadOnlySpan<byte> content)
            => Convert.ToHexString(SHA256.HashData(content))[..8].ToLowerInvariant();

        public static string? OfFile(string path)
        {
            if (!File.Exists(path))
                return null;

            var info = new FileInfo(path);
            if (Files.TryGetValue(path, out var known) && known.Written == info.LastWriteTimeUtc && known.Length == info.Length)
                return known.Hash;

            var hash = Of(File.ReadAllBytes(path));
            Files[path] = new Known(info.LastWriteTimeUtc, info.Length, hash);
            return hash;
        }
    }
}
