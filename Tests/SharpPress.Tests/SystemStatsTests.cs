using SharpPress.Services.General;

namespace SharpPress.Tests
{
    public class SystemStatsTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory().FullName;

        public void Dispose() => Directory.Delete(_root, true);

        private void Write(string relative, string content)
        {
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        [Fact]
        public void PlainHostIsNotAContainer()
        {
            Write("proc/1/cgroup", "0::/init.scope\n");
            var stats = new SystemStats(_root, () => DateTime.UtcNow);

            Assert.Null(stats.ContainerRuntime());
        }

        [Theory]
        [InlineData(".dockerenv", "", "Docker")]
        [InlineData("run/.containerenv", "", "Podman")]
        [InlineData("proc/1/cgroup", "12:memory:/kubepods/burstable/pod1", "Kubernetes")]
        [InlineData("proc/1/cgroup", "12:memory:/docker/abc", "Docker")]
        [InlineData("proc/1/cgroup", "0::/system.slice/containerd.service", "Container")]
        public void ContainerRuntimeIsDetected(string file, string content, string expected)
        {
            Write(file, content);

            Assert.Equal(expected, new SystemStats(_root, () => DateTime.UtcNow).ContainerRuntime());
        }

        [Fact]
        public void CgroupV2LimitsAndUsageAreRead()
        {
            Write("sys/fs/cgroup/cgroup.controllers", "cpu memory");
            Write("sys/fs/cgroup/cpu.max", "150000 100000");
            Write("sys/fs/cgroup/cpu.stat", "usage_usec 2500000\nuser_usec 1\n");
            Write("sys/fs/cgroup/memory.current", (300L * 1024 * 1024).ToString());
            Write("sys/fs/cgroup/memory.max", (512L * 1024 * 1024).ToString());
            Write("sys/fs/cgroup/memory.stat", $"anon 1\ninactive_file {100L * 1024 * 1024}\n");
            var stats = new SystemStats(_root, () => DateTime.UtcNow);

            Assert.True(stats.IsCgroupV2);
            Assert.Equal(1.5, stats.CpuLimit());
            Assert.Equal(2.5, stats.CpuUsageSeconds());
            var memory = stats.ContainerMemory()!.Value;
            Assert.Equal(200, memory.UsedMB, 3);
            Assert.Equal(512, memory.LimitMB!.Value, 3);
        }

        [Fact]
        public void ContainerShowsTheDiskHoldingTheSite()
        {
            Write(".dockerenv", "");
            var root = Path.GetPathRoot(_root)!.Replace('\\', '/');
            Write("proc/self/mountinfo", $"1 0 0:1 / {root} rw - ext4 /dev/sda1 rw\n");
            var stats = new SystemStats(_root, () => DateTime.UtcNow) { SiteFolder = _root };

            var snapshot = stats.Snapshot();

            Assert.True(snapshot.IsContainer);
            Assert.True(snapshot.DiskTotalGB > 0);
            Assert.InRange(snapshot.DiskFreeGB, 0, snapshot.DiskTotalGB);
            Assert.InRange(snapshot.DiskUsedGB, 0, snapshot.DiskTotalGB);
            Assert.NotNull(snapshot.SiteGB);
        }

        [Fact]
        public void ContainerWithoutMountInfoShowsNoDiskTotals()
        {
            Write(".dockerenv", "");
            var stats = new SystemStats(_root, () => DateTime.UtcNow) { SiteFolder = _root };

            var snapshot = stats.Snapshot();

            Assert.True(snapshot.IsContainer);
            Assert.Equal(0, snapshot.DiskTotalGB);
            Assert.Equal(0, snapshot.DiskFreeGB);
            Assert.NotNull(snapshot.SiteGB);
        }

        [Fact]
        public void SiteMountIsTheDeepestMountHoldingTheSiteFolder()
        {
            Write("proc/self/mountinfo",
                "1 0 0:1 / / rw - overlay overlay rw,lowerdir=/a\n" +
                "2 1 8:1 / /app/data rw - ext4 /dev/sda1 rw\n" +
                "3 1 8:2 / /my\\040site rw - xfs /dev/sdb1 rw\n" +
                "bad line\n");

            Assert.Equal(("/", "overlay"), new SystemStats(_root, () => DateTime.UtcNow) { SiteFolder = "/app/" }.SiteMount());
            Assert.Equal(("/app/data", "ext4"), new SystemStats(_root, () => DateTime.UtcNow) { SiteFolder = "/app/data/site" }.SiteMount());
            Assert.Equal(("/my site", "xfs"), new SystemStats(_root, () => DateTime.UtcNow) { SiteFolder = "/my site" }.SiteMount());
            Assert.Null(new SystemStats(Path.Combine(_root, "none"), () => DateTime.UtcNow).SiteMount());
        }

        [Fact]
        public void CgroupV2WithoutLimitsReportsNone()
        {
            Write("sys/fs/cgroup/cgroup.controllers", "cpu memory");
            Write("sys/fs/cgroup/cpu.max", "max 100000");
            Write("sys/fs/cgroup/memory.current", "1048576");
            Write("sys/fs/cgroup/memory.max", "max");
            Write("proc/meminfo", "MemTotal:        8192000 kB\nMemFree: 1 kB\n");
            var stats = new SystemStats(_root, () => DateTime.UtcNow);

            Assert.Null(stats.CpuLimit());
            Assert.Null(stats.ContainerMemory()!.Value.LimitMB);
            Assert.Equal(8000, stats.HostMemoryTotalMB()!.Value, 3);
        }

        [Fact]
        public void CgroupV1LimitsAndUsageAreRead()
        {
            Write("sys/fs/cgroup/cpu/cpu.cfs_quota_us", "200000");
            Write("sys/fs/cgroup/cpu/cpu.cfs_period_us", "100000");
            Write("sys/fs/cgroup/cpuacct/cpuacct.usage", "3000000000");
            Write("sys/fs/cgroup/memory/memory.usage_in_bytes", (64L * 1024 * 1024).ToString());
            Write("sys/fs/cgroup/memory/memory.limit_in_bytes", "9223372036854771712");
            var stats = new SystemStats(_root, () => DateTime.UtcNow);

            Assert.False(stats.IsCgroupV2);
            Assert.Equal(2, stats.CpuLimit());
            Assert.Equal(3, stats.CpuUsageSeconds());
            Assert.Equal(64, stats.ContainerMemory()!.Value.UsedMB, 3);
            Assert.Null(stats.ContainerMemory()!.Value.LimitMB);
        }

        [Fact]
        public void CpuPercentUsesTheDifferenceBetweenSamples()
        {
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var stats = new SystemStats(_root, () => now);

            Assert.Equal(0, stats.CpuPercent(10, 2));
            now = now.AddSeconds(4);
            Assert.Equal(25, stats.CpuPercent(12, 2));
            now = now.AddSeconds(1);
            Assert.Equal(100, stats.CpuPercent(20, 2));
        }

        [Fact]
        public void SnapshotWorksOnThisMachine()
        {
            var snapshot = new SystemStats(_root, () => DateTime.UtcNow).Snapshot();

            Assert.False(snapshot.IsContainer);
            Assert.Equal("Server", snapshot.Environment);
            Assert.True(snapshot.MemoryUsedMB > 0);
            Assert.True(snapshot.DiskTotalGB > 0);
            Assert.InRange(snapshot.DiskFreeGB, 0, snapshot.DiskTotalGB);
            Assert.InRange(snapshot.DiskUsedGB, 0, snapshot.DiskTotalGB);
            var drive = new DriveInfo(Path.GetPathRoot(AppContext.BaseDirectory)!);
            Assert.Equal((drive.TotalSize - drive.TotalFreeSpace) / 1073741824.0, snapshot.DiskUsedGB, 0.01);
        }
    }
}
