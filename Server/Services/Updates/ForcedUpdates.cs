namespace SharpPress.Services.Updates
{
    public sealed class ForcedUpdate
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public DateTime At { get; set; }
        public DateTime? SeenAt { get; set; }
    }

    public sealed class ForcedUpdates
    {
        public const string User = "security-update";
        public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(1);
        public static readonly TimeSpan NoticeFor = TimeSpan.FromDays(7);
        public static readonly TimeSpan NoticeAfterSeen = TimeSpan.FromMinutes(5);

        private readonly Func<Task<UpdateCheck>> _refresh;
        private readonly Func<ReleaseInfo, bool> _start;
        private readonly Func<bool> _canInstall;
        private readonly Func<FailedUpdate?> _failure;
        private readonly string _baseDir;
        private readonly Func<DateTime> _clock;
        private readonly Logger? _logger;

        public ForcedUpdates(UpdateChecker checker, UpdateInstaller installer, Logger logger)
            : this(checker.RefreshAsync, release => installer.TryStart(release, User), () => installer.CanWrite && UpdateInstaller.Supervised,
                () => installer.LastFailure, AppContext.BaseDirectory, () => DateTime.UtcNow, logger)
        {
        }

        public ForcedUpdates(Func<Task<UpdateCheck>> refresh, Func<ReleaseInfo, bool> start, Func<bool> canInstall, Func<FailedUpdate?> failure, string baseDir, Func<DateTime> clock, Logger? logger = null)
        {
            _refresh = refresh;
            _start = start;
            _canInstall = canInstall;
            _failure = failure;
            _baseDir = baseDir;
            _clock = clock;
            _logger = logger;
        }

        public static string NoticePath(string baseDir) => Path.Combine(UpdateFiles.Folder(baseDir), "forced.json");

        public ForcedUpdate? Notice(string current)
        {
            if (UpdateFiles.Read<ForcedUpdate>(NoticePath(_baseDir)) is not { } notice || notice.To != current || _clock() - notice.At >= NoticeFor)
                return null;

            if (notice.SeenAt is not { } seen)
            {
                notice.SeenAt = _clock();
                UpdateFiles.Write(NoticePath(_baseDir), notice);
                return notice;
            }

            return _clock() - seen < NoticeAfterSeen ? notice : null;
        }

        public async Task<string> RunAsync()
        {
            var check = await _refresh();
            var release = check.Latest;
            if (release == null || !release.Forced || !check.Newer)
                return "none";

            if (_failure() is { } failed && failed.To == release.Version)
            {
                _logger?.LogWarning($"Security update {release.Version} was rolled back before, so it is not installed again automatically.");
                return "failedBefore";
            }

            if (!_canInstall())
            {
                _logger?.LogWarning($"Security update {release.Version} is available but cannot be installed automatically here. Install it from /admin/update. Reason: {release.Reason}");
                return "cannotInstall";
            }

            UpdateFiles.Write(NoticePath(_baseDir), new ForcedUpdate { From = check.Current, To = release.Version, Reason = release.Reason, At = _clock() });
            if (!_start(release))
                return "busy";

            _logger?.Log($"🛡️ Installing security update {release.Version} automatically. Reason: {release.Reason}");
            return "started";
        }
    }
}
