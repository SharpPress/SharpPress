using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;

namespace SharpPress.Services.General
{
    public sealed record SystemSnapshot
    {
        public string Environment { get; init; } = "Server";
        public bool IsContainer { get; init; }
        public double CpuPercent { get; init; }
        public double? CpuLimit { get; init; }
        public double MemoryUsedMB { get; init; }
        public double? MemoryLimitMB { get; init; }
        public double DiskUsedGB { get; init; }
        public double DiskTotalGB { get; init; }
        public double DiskFreeGB { get; init; }
        public bool DiskIsSiteFolder { get; init; }
        public double NetReceivedMB { get; init; }
        public double NetSentMB { get; init; }
        public TimeSpan Uptime { get; init; }
    }

    public class SystemStats
    {
        private const double UnlimitedThreshold = 1L << 60;

        private readonly string _root;
        private readonly Func<DateTime> _clock;
        private readonly object _gate = new();
        private (double Usage, DateTime At)? _lastCpu;

        public SystemStats() : this("/", () => DateTime.UtcNow)
        {
        }

        public SystemStats(string root, Func<DateTime> clock)
        {
            _root = root;
            _clock = clock;
        }

        private string P(string relative) => Path.Combine(_root, relative);

        private string? Read(string relative)
        {
            try
            {
                var path = P(relative);
                return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        public string? ContainerRuntime()
        {
            if (File.Exists(P(".dockerenv")))
                return "Docker";
            if (File.Exists(P("run/.containerenv")))
                return "Podman";
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("KUBERNETES_SERVICE_HOST")) && _root == "/")
                return "Kubernetes";

            var cgroup = Read("proc/1/cgroup") ?? string.Empty;
            if (cgroup.Contains("kubepods"))
                return "Kubernetes";
            if (cgroup.Contains("docker"))
                return "Docker";
            if (cgroup.Contains("containerd") || cgroup.Contains("libpod") || cgroup.Contains("lxc"))
                return "Container";

            if (_root == "/" && string.Equals(System.Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
                return "Container";

            return null;
        }

        public bool IsCgroupV2 => File.Exists(P("sys/fs/cgroup/cgroup.controllers"));

        public double? CpuLimit()
        {
            if (IsCgroupV2)
            {
                var parts = (Read("sys/fs/cgroup/cpu.max") ?? "max").Split(' ');
                if (parts[0] != "max" && parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var quota) && double.TryParse(parts[1], CultureInfo.InvariantCulture, out var period) && period > 0)
                    return Math.Round(quota / period, 2);
                return null;
            }

            if (double.TryParse(Read("sys/fs/cgroup/cpu/cpu.cfs_quota_us"), CultureInfo.InvariantCulture, out var v1Quota) && v1Quota > 0
                && double.TryParse(Read("sys/fs/cgroup/cpu/cpu.cfs_period_us"), CultureInfo.InvariantCulture, out var v1Period) && v1Period > 0)
                return Math.Round(v1Quota / v1Period, 2);

            return null;
        }

        public double? CpuUsageSeconds()
        {
            if (IsCgroupV2)
            {
                var line = (Read("sys/fs/cgroup/cpu.stat") ?? string.Empty).Split('\n').FirstOrDefault(item => item.StartsWith("usage_usec "));
                return line != null && double.TryParse(line[11..], CultureInfo.InvariantCulture, out var usec) ? usec / 1_000_000 : null;
            }

            var nanos = Read("sys/fs/cgroup/cpuacct/cpuacct.usage") ?? Read("sys/fs/cgroup/cpu,cpuacct/cpuacct.usage");
            return double.TryParse(nanos, CultureInfo.InvariantCulture, out var ns) ? ns / 1_000_000_000 : null;
        }

        public (double UsedMB, double? LimitMB)? ContainerMemory()
        {
            string? current, limit, stat;
            string inactiveKey;
            if (IsCgroupV2)
            {
                current = Read("sys/fs/cgroup/memory.current");
                limit = Read("sys/fs/cgroup/memory.max");
                stat = Read("sys/fs/cgroup/memory.stat");
                inactiveKey = "inactive_file ";
            }
            else
            {
                current = Read("sys/fs/cgroup/memory/memory.usage_in_bytes");
                limit = Read("sys/fs/cgroup/memory/memory.limit_in_bytes");
                stat = Read("sys/fs/cgroup/memory/memory.stat");
                inactiveKey = "total_inactive_file ";
            }

            if (!double.TryParse(current, CultureInfo.InvariantCulture, out var used))
                return null;

            var inactiveLine = (stat ?? string.Empty).Split('\n').FirstOrDefault(line => line.StartsWith(inactiveKey));
            if (inactiveLine != null && double.TryParse(inactiveLine[inactiveKey.Length..], CultureInfo.InvariantCulture, out var inactive) && inactive < used)
                used -= inactive;

            double? limitMb = double.TryParse(limit, CultureInfo.InvariantCulture, out var bytes) && bytes < UnlimitedThreshold ? bytes / 1024 / 1024 : null;
            return (used / 1024 / 1024, limitMb);
        }

        public double? HostMemoryTotalMB()
        {
            var line = (Read("proc/meminfo") ?? string.Empty).Split('\n').FirstOrDefault(item => item.StartsWith("MemTotal:"));
            var digits = line == null ? string.Empty : new string(line.Where(char.IsDigit).ToArray());
            return double.TryParse(digits, CultureInfo.InvariantCulture, out var kb) ? kb / 1024 : null;
        }

        public double CpuPercent(double usageSeconds, double cores)
        {
            lock (_gate)
            {
                var now = _clock();
                var previous = _lastCpu;
                _lastCpu = (usageSeconds, now);
                if (previous == null)
                    return 0;

                var elapsed = (now - previous.Value.At).TotalSeconds;
                if (elapsed <= 0 || cores <= 0)
                    return 0;

                return Math.Round(Math.Clamp((usageSeconds - previous.Value.Usage) / (elapsed * cores) * 100, 0, 100), 1);
            }
        }

        public SystemSnapshot Snapshot()
        {
            var process = Process.GetCurrentProcess();
            var runtime = ContainerRuntime();
            var cpuLimit = runtime != null ? CpuLimit() : null;
            var cores = cpuLimit ?? System.Environment.ProcessorCount;
            var memory = runtime != null ? ContainerMemory() : null;
            double ReadCpu()
            {
                process.Refresh();
                return (runtime != null ? CpuUsageSeconds() : null) ?? process.TotalProcessorTime.TotalSeconds;
            }

            bool firstSample;
            lock (_gate)
                firstSample = _lastCpu == null;
            if (firstSample)
            {
                CpuPercent(ReadCpu(), cores);
                Thread.Sleep(250);
            }

            var cpuSeconds = ReadCpu();
            var (received, sent) = Network();
            var (diskUsed, diskTotal, diskFree) = runtime != null ? ContainerDisk() : Disk(Path.GetPathRoot(AppContext.BaseDirectory));
            if (runtime != null)
                diskUsed = SiteFolderGB();

            return new SystemSnapshot
            {
                Environment = runtime == null ? "Server" : $"{runtime} container{(IsCgroupV2 ? " (cgroup v2)" : " (cgroup v1)")}",
                IsContainer = runtime != null,
                CpuPercent = CpuPercent(cpuSeconds, cores),
                CpuLimit = cpuLimit,
                MemoryUsedMB = memory?.UsedMB ?? process.WorkingSet64 / 1024.0 / 1024.0,
                MemoryLimitMB = memory != null ? memory.Value.LimitMB ?? HostMemoryTotalMB() : HostMemoryTotalMB(),
                DiskUsedGB = diskUsed,
                DiskTotalGB = diskTotal,
                DiskFreeGB = diskFree,
                DiskIsSiteFolder = runtime != null,
                NetReceivedMB = received,
                NetSentMB = sent,
                Uptime = DateTime.Now - process.StartTime
            };
        }

        private static (double Received, double Sent) Network()
        {
            long received = 0;
            long sent = 0;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel))
                {
                    var stats = nic.GetIPv4Statistics();
                    received += stats.BytesReceived;
                    sent += stats.BytesSent;
                }
            }
            catch (NetworkInformationException)
            {
                return (0, 0);
            }
            catch (PlatformNotSupportedException)
            {
                return (0, 0);
            }

            return (received / 1024.0 / 1024.0, sent / 1024.0 / 1024.0);
        }

        private static readonly TimeSpan SiteFolderFreshFor = TimeSpan.FromMinutes(10);
        private (double GB, DateTime At)? _siteFolder;
        private Task? _measuring;

        public double SiteFolderGB()
        {
            lock (_gate)
            {
                if ((_siteFolder == null || _clock() - _siteFolder.Value.At > SiteFolderFreshFor) && _measuring == null)
                    _measuring = Task.Run(() =>
                    {
                        var gb = FolderBytes(SiteFolder) / 1024.0 / 1024.0 / 1024.0;
                        lock (_gate)
                        {
                            _siteFolder = (gb, _clock());
                            _measuring = null;
                        }
                    });
                return _siteFolder?.GB ?? -1;
            }
        }

        public string SiteFolder { get; init; } = AppContext.BaseDirectory;

        public Task? Measuring
        {
            get
            {
                lock (_gate)
                    return _measuring;
            }
        }

        public static long FolderBytes(string folder)
        {
            long total = 0;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            try
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
                    total += file.Length;
                return total;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return total;
            }
        }

        public (string MountPoint, string FileSystem)? SiteMount()
        {
            var info = Read("proc/self/mountinfo");
            if (info == null)
                return null;

            var folder = SiteFolder.Replace('\\', '/').TrimEnd('/') + "/";
            (string MountPoint, string FileSystem)? best = null;
            foreach (var line in info.Split('\n'))
            {
                var halves = line.Split(" - ", 2);
                var fields = halves[0].Split(' ');
                if (halves.Length < 2 || fields.Length < 5)
                    continue;

                var mountPoint = fields[4].Replace("\\040", " ");
                var prefix = mountPoint.TrimEnd('/') + "/";
                if (!folder.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                if (best == null || mountPoint.Length >= best.Value.MountPoint.Length)
                    best = (mountPoint, halves[1].Split(' ')[0]);
            }
            return best;
        }

        private (double Used, double Total, double Free) ContainerDisk()
        {
            var mount = SiteMount();
            if (mount == null || mount.Value.FileSystem == "overlay")
                return (0, 0, 0);
            return Disk(mount.Value.MountPoint);
        }

        private static (double Used, double Total, double Free) Disk(string? root)
        {
            try
            {
                if (string.IsNullOrEmpty(root))
                    return (0, 0, 0);

                var drive = new DriveInfo(root);
                const double gb = 1024.0 * 1024.0 * 1024.0;
                return ((drive.TotalSize - drive.AvailableFreeSpace) / gb, drive.TotalSize / gb, drive.AvailableFreeSpace / gb);
            }
            catch (IOException)
            {
                return (0, 0, 0);
            }
            catch (UnauthorizedAccessException)
            {
                return (0, 0, 0);
            }
        }
    }
}
