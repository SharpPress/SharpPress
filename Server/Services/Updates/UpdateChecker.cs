using System.Text.Json;

namespace SharpPress.Services.Updates
{
    public sealed record ReleaseInfo(string Version, string Url, string AssetUrl, string Sha256, long Size, DateTimeOffset? PublishedAt, bool Forced = false, string Reason = "");

    public sealed record UpdateCheck(string State, string Current, ReleaseInfo? Latest)
    {
        public bool Newer => Latest != null && UpdateChecker.IsNewer(Latest.Version, Current);
    }

    public class UpdateChecker
    {
        public const string LatestUrl = "https://api.github.com/repos/SharpPress/SharpPress/releases/latest";
        public const string ReleasePrefix = "https://github.com/SharpPress/SharpPress/releases/";
        public const string AssetName = "SharpPress.zip";
        public const string ChecksumName = AssetName + ".sha256";
        public const string ForceName = "force-update.txt";
        public const int MaxReason = 300;
        public const string LatestPage = ReleasePrefix + "latest";
        public const long MaxPackageBytes = 200L * 1024 * 1024;

        private static readonly TimeSpan FreshFor = TimeSpan.FromHours(6);
        private static readonly TimeSpan FailedFor = TimeSpan.FromMinutes(30);

        private readonly HttpClient _http;
        private readonly Func<DateTime> _clock;
        private readonly Logger? _logger;
        private readonly object _gate = new();
        private UpdateCheck? _last;
        private DateTime _lastAt;
        private Task? _running;

        public UpdateChecker(IHttpClientFactory factory, Logger logger) : this(factory.CreateClient(nameof(UpdateChecker)), () => DateTime.UtcNow, CurrentVersion(), logger)
        {
        }

        public UpdateChecker(HttpClient http, Func<DateTime> clock, string current, Logger? logger = null)
        {
            _http = http;
            _clock = clock;
            Current = current;
            _logger = logger;
        }

        public string Current { get; }

        public static string CurrentVersion() => $"{AppVersion.Version.Major}.{AppVersion.Version.Minor}.{AppVersion.Version.Patch}";

        public UpdateCheck? Known
        {
            get
            {
                lock (_gate)
                    return _last;
            }
        }

        public UpdateCheck Peek()
        {
            lock (_gate)
            {
                var stale = _last == null || _clock() - _lastAt > (_last.State == "failed" ? FailedFor : FreshFor);
                if (stale && _running == null)
                    _running = Task.Run(RefreshAsync);
                return _last ?? new UpdateCheck("checking", Current, null);
            }
        }

        public async Task<UpdateCheck> RefreshAsync()
        {
            UpdateCheck result;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var release = await FromReleasePageAsync(timeout.Token) ?? await FromApiAsync(timeout.Token);
                result = release == null ? new UpdateCheck("failed", Current, null) : new UpdateCheck("ready", Current, release);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
            {
                _logger?.LogWarning($"Could not check for SharpPress updates: {ex.Message}");
                result = new UpdateCheck("failed", Current, null);
            }

            lock (_gate)
            {
                if (result.State == "ready" || _last?.Latest == null)
                    _last = result;
                _lastAt = _clock();
                _running = null;
                return _last!;
            }
        }

        private async Task<ReleaseInfo?> FromReleasePageAsync(CancellationToken token)
        {
            string? tag;
            using (var request = new HttpRequestMessage(HttpMethod.Get, LatestPage))
            {
                request.Headers.UserAgent.ParseAdd("SharpPress");
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                var landed = (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location
                    ? new Uri(new Uri(LatestPage), location)
                    : response.IsSuccessStatusCode ? response.RequestMessage?.RequestUri : null;
                tag = TagFrom(landed);
            }

            if (tag == null)
                return null;

            using var checksum = new HttpRequestMessage(HttpMethod.Get, $"{ReleasePrefix}download/{tag}/{ChecksumName}");
            checksum.Headers.UserAgent.ParseAdd("SharpPress");
            using var answer = await _http.SendAsync(checksum, token);
            if (!answer.IsSuccessStatusCode)
                return null;

            var sha = ChecksumFrom(await answer.Content.ReadAsStringAsync(token));
            if (sha == null)
                return null;

            using var force = new HttpRequestMessage(HttpMethod.Get, $"{ReleasePrefix}download/{tag}/{ForceName}");
            force.Headers.UserAgent.ParseAdd("SharpPress");
            using var forced = await _http.SendAsync(force, token);
            var reason = forced.IsSuccessStatusCode ? ReasonFrom(await forced.Content.ReadAsStringAsync(token)) : null;
            return new ReleaseInfo(Normalize(tag)!, $"{ReleasePrefix}tag/{tag}", $"{ReleasePrefix}download/{tag}/{AssetName}", sha, 0, null, reason != null, reason ?? string.Empty);
        }

        public static string ReasonFrom(string text)
        {
            var line = string.Join(' ', text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim())).Trim();
            var clean = new string(line.Where(c => !char.IsControl(c)).ToArray());
            return clean.Length > MaxReason ? clean[..MaxReason] : clean;
        }

        private async Task<ReleaseInfo?> FromApiAsync(CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
            request.Headers.UserAgent.ParseAdd("SharpPress");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await _http.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync(token));
        }

        public static string? TagFrom(Uri? landed)
        {
            var address = landed?.GetLeftPart(UriPartial.Path) ?? string.Empty;
            if (!address.StartsWith(ReleasePrefix + "tag/", StringComparison.Ordinal))
                return null;

            var tag = Uri.UnescapeDataString(address[(ReleasePrefix.Length + 4)..]);
            return tag.Length > 0 && tag.All(c => char.IsAsciiDigit(c) || c is '.' or 'v' or 'V') && Normalize(tag) != null ? tag : null;
        }

        public static string? ChecksumFrom(string text)
        {
            var sha = text.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant() ?? string.Empty;
            return sha.Length == 64 && sha.All(Uri.IsHexDigit) ? sha : null;
        }

        public static ReleaseInfo? Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                return null;
            if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
                return null;

            var version = Normalize(Text(root, "tag_name"));
            var url = Text(root, "html_url");
            if (version == null || !url.StartsWith(ReleasePrefix, StringComparison.Ordinal))
                return null;

            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var asset in assets.EnumerateArray())
            {
                if (Text(asset, "name") != AssetName)
                    continue;

                var download = Text(asset, "browser_download_url");
                var digest = Text(asset, "digest");
                var size = asset.TryGetProperty("size", out var sizeValue) && sizeValue.TryGetInt64(out var bytes) ? bytes : 0;
                if (!download.StartsWith(ReleasePrefix + "download/", StringComparison.Ordinal) || !digest.StartsWith("sha256:", StringComparison.Ordinal))
                    return null;

                var sha = digest["sha256:".Length..].ToUpperInvariant();
                if (sha.Length != 64 || !sha.All(Uri.IsHexDigit) || size <= 0 || size > MaxPackageBytes)
                    return null;

                DateTimeOffset? published = DateTimeOffset.TryParse(Text(root, "published_at"), out var at) ? at : null;
                return new ReleaseInfo(version, url, download, sha, size, published);
            }

            return null;
        }

        public static string? Normalize(string? version)
        {
            var text = (version ?? string.Empty).Trim().TrimStart('v', 'V');
            return System.Version.TryParse(text, out var parsed) && parsed.Build >= 0 && parsed.Revision < 0 ? parsed.ToString(3) : null;
        }

        public static bool IsNewer(string? offered, string? current)
            => System.Version.TryParse(Normalize(offered), out var next) && System.Version.TryParse(Normalize(current), out var now) && next > now;

        private static string Text(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }
}
