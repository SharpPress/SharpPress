using System.Security.Cryptography;

namespace SharpPress.Services.Updates
{
    public sealed record UpdateStatus(string Step, int Percent, string? Error, string From, string? To);

    public class UpdateInstaller
    {
        private readonly UpdateChecker _checker;
        private readonly HttpClient _http;
        private readonly string _baseDir;
        private readonly Action _stop;
        private readonly Logger? _logger;
        private readonly object _gate = new();
        private UpdateStatus _status;
        private Task? _running;

        public UpdateInstaller(UpdateChecker checker, IHttpClientFactory factory, IHostApplicationLifetime lifetime, Logger logger)
            : this(checker, factory.CreateClient(nameof(UpdateInstaller)), AppContext.BaseDirectory, () =>
            {
                Environment.ExitCode = UpdateFiles.RestartExitCode;
                lifetime.StopApplication();
            }, logger)
        {
        }

        public UpdateInstaller(UpdateChecker checker, HttpClient http, string baseDir, Action stop, Logger? logger = null)
        {
            _checker = checker;
            _http = http;
            _baseDir = baseDir;
            _stop = stop;
            _logger = logger;
            _status = new UpdateStatus("idle", 0, null, checker.Current, null);
        }

        public static bool Supervised => Environment.GetEnvironmentVariable(Supervisor.ChildVariable) == "1";

        public static bool InContainer => File.Exists("/.dockerenv") || File.Exists("/run/.containerenv");

        public bool CanWrite => UpdateFiles.CanWrite(_baseDir);

        public UpdateStatus Status
        {
            get
            {
                lock (_gate)
                    return _status;
            }
        }

        public FailedUpdate? LastFailure => UpdateFiles.Read<FailedUpdate>(UpdateFiles.FailedPath(_baseDir));

        public bool TryStart(ReleaseInfo release, string user)
        {
            lock (_gate)
            {
                if (_running != null || !UpdateChecker.IsNewer(release.Version, _checker.Current))
                    return false;

                _status = new UpdateStatus("downloading", 0, null, _checker.Current, release.Version);
                _logger?.Log($"⬆️ {user} started the update from {_checker.Current} to {release.Version}.");
                _running = Task.Run(() => RunAsync(release));
                return true;
            }
        }

        public Task? Running
        {
            get
            {
                lock (_gate)
                    return _running;
            }
        }

        private void Set(string step, int percent, string? error = null)
        {
            lock (_gate)
                _status = _status with { Step = step, Percent = percent, Error = error };
        }

        private async Task RunAsync(ReleaseInfo release)
        {
            var folder = UpdateFiles.Folder(_baseDir);
            var zip = Path.Combine(folder, $"SharpPress-{release.Version}.zip");
            var staging = Path.Combine(folder, "staging");
            try
            {
                if (!UpdateFiles.CanWrite(_baseDir))
                {
                    Fail("notWritable");
                    return;
                }

                Directory.CreateDirectory(folder);
                if (!await DownloadAsync(release, zip))
                    return;

                Set("checking", 100);
                string hash;
                await using (var stream = File.OpenRead(zip))
                    hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                if (!string.Equals(hash, release.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    UpdateFiles.Delete(zip);
                    Fail("checksum");
                    return;
                }

                IReadOnlyList<string> files;
                try
                {
                    files = UpdateFiles.Extract(zip, staging);
                }
                catch (InvalidDataException)
                {
                    Fail("badPackage");
                    return;
                }

                if (!files.Contains("SharpPress.dll"))
                {
                    Fail("badPackage");
                    return;
                }

                Set("installing", 100);
                var backup = Path.Combine(folder, "backup", _checker.Current);
                var pending = UpdateFiles.Apply(staging, files, _baseDir, backup, _checker.Current, release.Version);
                UpdateFiles.Delete(UpdateFiles.FailedPath(_baseDir));
                UpdateFiles.Write(UpdateFiles.PendingPath(_baseDir), pending);
                UpdateFiles.Delete(zip);

                _logger?.Log($"⬆️ SharpPress {release.Version} installed, restarting.");
                Set(Supervised ? "restarting" : "restartByHand", 100);
                _stop();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
            {
                _logger?.LogError($"The update to {release.Version} failed: {ex.Message}");
                Fail("failed", ex.Message);
            }
            finally
            {
                lock (_gate)
                    _running = null;
            }
        }

        private async Task<bool> DownloadAsync(ReleaseInfo release, string zip)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, release.AssetUrl);
            request.Headers.UserAgent.ParseAdd("SharpPress");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            {
                Fail("download");
                return false;
            }

            var total = response.Content.Headers.ContentLength ?? release.Size;
            if (total > UpdateChecker.MaxPackageBytes)
            {
                Fail("tooLarge");
                return false;
            }

            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using var target = File.Create(zip);
            var buffer = new byte[81920];
            long read = 0;
            int count;
            while ((count = await source.ReadAsync(buffer, timeout.Token)) > 0)
            {
                read += count;
                if (read > UpdateChecker.MaxPackageBytes)
                {
                    Fail("tooLarge");
                    return false;
                }

                await target.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                if (total > 0)
                    Set("downloading", (int)Math.Min(99, read * 100 / total));
            }

            return true;
        }

        private void Fail(string reason, string? detail = null)
        {
            Set("failed", 0, detail == null ? reason : $"{reason}: {detail}");
        }

        public static void MarkStarted(string baseDir)
        {
            var pending = UpdateFiles.Read<PendingUpdate>(UpdateFiles.PendingPath(baseDir));
            if (pending == null)
                return;

            if (Supervised)
                UpdateFiles.Write(UpdateFiles.StartedPath(baseDir), new { pending.To });
            else
                UpdateFiles.Finish(baseDir);
        }
    }
}
