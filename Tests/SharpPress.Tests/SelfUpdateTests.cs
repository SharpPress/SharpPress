using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Services.General;
using SharpPress.Services.Updates;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class SelfUpdateTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("sharppress-update-").FullName;

        public void Dispose() => Directory.Delete(_root, true);

        private sealed class Web : HttpMessageHandler
        {
            public readonly Dictionary<string, Func<HttpResponseMessage>> Routes = new();
            public int Calls;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref Calls);
                var response = Routes.TryGetValue(request.RequestUri!.ToString(), out var route) ? route() : new HttpResponseMessage(HttpStatusCode.NotFound);
                response.RequestMessage = request;
                return Task.FromResult(response);
            }
        }

        private static string Release(string tag, string sha, long size = 100, string name = "SharpPress.zip", string? digest = null, bool prerelease = false)
            => JsonSerializer.Serialize(new
            {
                tag_name = tag,
                html_url = $"https://github.com/SharpPress/SharpPress/releases/tag/{tag}",
                prerelease,
                published_at = "2026-12-09T10:00:00Z",
                assets = new[] { new { name, size, digest = digest ?? "sha256:" + sha.ToLowerInvariant(), browser_download_url = $"https://github.com/SharpPress/SharpPress/releases/download/{tag}/{name}" } }
            });

        private static byte[] Package(params (string Path, string Text)[] files)
        {
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                foreach (var (path, text) in files)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                    writer.Write(text);
                }
            return memory.ToArray();
        }

        private string Write(string relative, string text)
        {
            var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        private string Text(string relative) => File.ReadAllText(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));

        [Fact]
        public void ReleasesAreReadOnlyWhenTheyAreSafe()
        {
            var sha = new string('a', 64);
            var release = UpdateChecker.Parse(Release("v2.12.0", sha, 1234))!;
            Assert.Equal("2.12.0", release.Version);
            Assert.Equal(sha.ToUpperInvariant(), release.Sha256);
            Assert.Equal(1234, release.Size);
            Assert.Equal("https://github.com/SharpPress/SharpPress/releases/download/v2.12.0/SharpPress.zip", release.AssetUrl);

            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha, prerelease: true)));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha, name: "Other.zip")));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha, digest: "md5:abc")));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", "xyz")));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha, 0)));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha, UpdateChecker.MaxPackageBytes + 1)));
            Assert.Null(UpdateChecker.Parse(Release("latest", sha)));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha).Replace("https://github.com/SharpPress/SharpPress/releases/download", "https://evil.test/download")));
            Assert.Null(UpdateChecker.Parse(Release("v2.12.0", sha).Replace("releases/tag", "x").Replace("https://github.com/SharpPress/SharpPress/releases/x", "https://evil.test/x")));
            Assert.Null(UpdateChecker.Parse("""{"draft": true}"""));
            Assert.Null(UpdateChecker.Parse("""{"tag_name": "v2.12.0", "html_url": "https://github.com/SharpPress/SharpPress/releases/tag/v2.12.0"}"""));
            Assert.Null(UpdateChecker.Parse("[]"));
        }

        [Theory]
        [InlineData("2.11.4", "2.11.3", true)]
        [InlineData("v3.0.0", "2.11.3", true)]
        [InlineData("2.11.3", "2.11.3", false)]
        [InlineData("2.10.9", "2.11.3", false)]
        [InlineData("2.11", "2.11.3", false)]
        [InlineData("soon", "2.11.3", false)]
        [InlineData("1.2.3.4", "1.0.0", false)]
        public void VersionsCompareByNumber(string offered, string current, bool newer)
            => Assert.Equal(newer, UpdateChecker.IsNewer(offered, current));

        [Theory]
        [InlineData("https://github.com/SharpPress/SharpPress/releases/tag/v2.13.6", "v2.13.6")]
        [InlineData("https://github.com/SharpPress/SharpPress/releases/tag/2.13.6?x=1", "2.13.6")]
        [InlineData("https://github.com/SharpPress/SharpPress/releases/tag/v2.13.6-beta", null)]
        [InlineData("https://github.com/SharpPress/SharpPress/releases/tag/..%2Fx", null)]
        [InlineData("https://github.com/SharpPress/SharpPress/releases", null)]
        [InlineData("https://evil.test/SharpPress/SharpPress/releases/tag/v9.9.9", null)]
        public void TagsComeOnlyFromTheReleasePage(string landed, string? tag)
            => Assert.Equal(tag, UpdateChecker.TagFrom(new Uri(landed)));

        [Fact]
        public void ChecksumFilesAreReadInSha256sumFormat()
        {
            var sha = new string('c', 64);
            Assert.Equal(sha.ToUpperInvariant(), UpdateChecker.ChecksumFrom($"{sha}  SharpPress.zip\n"));
            Assert.Equal(sha.ToUpperInvariant(), UpdateChecker.ChecksumFrom(sha));
            Assert.Null(UpdateChecker.ChecksumFrom("abc  SharpPress.zip"));
            Assert.Null(UpdateChecker.ChecksumFrom(new string('z', 64)));
            Assert.Null(UpdateChecker.ChecksumFrom(""));
        }

        [Fact]
        public async Task TheReleasePageAndChecksumFileAreUsedBeforeTheApi()
        {
            var web = new Web();
            var sha = new string('d', 64);
            web.Routes[UpdateChecker.LatestPage] = () =>
            {
                var moved = new HttpResponseMessage(HttpStatusCode.Found);
                moved.Headers.Location = new Uri("/SharpPress/SharpPress/releases/tag/v2.14.0", UriKind.Relative);
                return moved;
            };
            web.Routes["https://github.com/SharpPress/SharpPress/releases/download/v2.14.0/SharpPress.zip.sha256"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{sha}  SharpPress.zip\n") };
            web.Routes[UpdateChecker.LatestUrl] = () => throw new InvalidOperationException("the API must not be called");

            var check = await new UpdateChecker(new HttpClient(web), () => DateTime.UtcNow, "2.13.6").RefreshAsync();
            Assert.Equal("ready", check.State);
            Assert.True(check.Newer);
            Assert.Equal("2.14.0", check.Latest!.Version);
            Assert.Equal(sha.ToUpperInvariant(), check.Latest.Sha256);
            Assert.Equal("https://github.com/SharpPress/SharpPress/releases/download/v2.14.0/SharpPress.zip", check.Latest.AssetUrl);
            Assert.Equal("https://github.com/SharpPress/SharpPress/releases/tag/v2.14.0", check.Latest.Url);
            Assert.False(check.Latest.Forced);

            web.Routes["https://github.com/SharpPress/SharpPress/releases/download/v2.14.0/force-update.txt"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Fixes a sign-in\r\nbypass.\u0007\n") };
            check = await new UpdateChecker(new HttpClient(web), () => DateTime.UtcNow, "2.13.6").RefreshAsync();
            Assert.True(check.Latest!.Forced);
            Assert.Equal("Fixes a sign-in bypass.", check.Latest.Reason);
            Assert.Equal(UpdateChecker.MaxReason, UpdateChecker.ReasonFrom(new string('a', 500)).Length);
        }

        private static UpdateCheck Offer(string current, string version, bool forced)
            => new("ready", current, new ReleaseInfo(version, "u", "a", new string('a', 64), 0, null, forced, "Fixes a bug."));

        [Fact]
        public async Task ForcedReleasesInstallWithoutAClickOnlyWhenSafe()
        {
            var started = new List<string>();
            var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
            var check = Offer("3.22.17", "3.22.18", true);
            var canInstall = true;
            FailedUpdate? failure = null;
            var busy = false;
            var forced = new ForcedUpdates(() => Task.FromResult(check), release => { if (busy) return false; started.Add(release.Version); return true; }, () => canInstall, () => failure, _root, () => now);

            check = Offer("3.22.17", "3.22.18", false);
            Assert.Equal("none", await forced.RunAsync());
            check = Offer("3.22.18", "3.22.18", true);
            Assert.Equal("none", await forced.RunAsync());
            check = new UpdateCheck("failed", "3.22.17", null);
            Assert.Equal("none", await forced.RunAsync());

            check = Offer("3.22.17", "3.22.18", true);
            failure = new FailedUpdate { From = "3.22.17", To = "3.22.18" };
            Assert.Equal("failedBefore", await forced.RunAsync());
            failure = null;
            canInstall = false;
            Assert.Equal("cannotInstall", await forced.RunAsync());
            canInstall = true;
            busy = true;
            Assert.Equal("busy", await forced.RunAsync());
            busy = false;
            Assert.Equal("started", await forced.RunAsync());
            Assert.Equal("3.22.18", Assert.Single(started));

            var notice = forced.Notice("3.22.18")!;
            Assert.Equal(("3.22.17", "Fixes a bug."), (notice.From, notice.Reason));
            Assert.Null(forced.Notice("3.22.17"));
            now = now.AddMinutes(4);
            Assert.NotNull(forced.Notice("3.22.18"));
            now = now.AddMinutes(2);
            Assert.Null(forced.Notice("3.22.18"));
        }

        [Fact]
        public async Task ReleasesWithoutAChecksumFileFallBackToTheApi()
        {
            var web = new Web();
            web.Routes[UpdateChecker.LatestPage] = () =>
            {
                var moved = new HttpResponseMessage(HttpStatusCode.Found);
                moved.Headers.Location = new Uri("https://github.com/SharpPress/SharpPress/releases/tag/v2.14.0");
                return moved;
            };
            web.Routes[UpdateChecker.LatestUrl] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release("v2.14.0", new string('e', 64))) };

            var check = await new UpdateChecker(new HttpClient(web), () => DateTime.UtcNow, "2.13.6").RefreshAsync();
            Assert.Equal("ready", check.State);
            Assert.Equal(new string('E', 64), check.Latest!.Sha256);
        }

        [Fact]
        public async Task TheCheckNeverWaitsAndKeepsTheLastGoodAnswer()
        {
            var web = new Web();
            var now = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
            web.Routes[UpdateChecker.LatestUrl] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release("v2.12.0", new string('b', 64))) };
            var checker = new UpdateChecker(new HttpClient(web), () => now, "2.11.4");

            Assert.Null(checker.Known);
            Assert.Equal("checking", checker.Peek().State);
            var ready = await checker.RefreshAsync();
            Assert.True(ready.Newer);
            Assert.Equal("ready", checker.Peek().State);
            var calls = web.Calls;
            checker.Peek();
            Assert.Equal(calls, web.Calls);

            web.Routes[UpdateChecker.LatestUrl] = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
            now = now.AddHours(7);
            var kept = await checker.RefreshAsync();
            Assert.Equal("2.12.0", kept.Latest!.Version);

            var offline = new UpdateChecker(new HttpClient(web), () => now, "2.11.4");
            var failed = await offline.RefreshAsync();
            Assert.Equal("failed", failed.State);
            Assert.False(failed.Newer);
            web.Routes[UpdateChecker.LatestUrl] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{ broken") };
            Assert.Equal("failed", (await new UpdateChecker(new HttpClient(web), () => now, "2.11.4").RefreshAsync()).State);
        }

        [Theory]
        [InlineData("SharpPress.dll", "SharpPress.dll")]
        [InlineData("lang\\en.json", "lang/en.json")]
        [InlineData("../evil.dll", null)]
        [InlineData("/etc/passwd", null)]
        [InlineData("C:/x.dll", null)]
        [InlineData("a//b", null)]
        [InlineData("a/./b", null)]
        [InlineData("dir/", null)]
        [InlineData("", null)]
        public void PackagePathsMustStayInside(string entry, string? expected)
            => Assert.Equal(expected, UpdateFiles.SafeRelative(entry));

        [Theory]
        [InlineData("config.json", true)]
        [InlineData("plugins/DigiShop/DigiShop.dll", true)]
        [InlineData("media/a.png", true)]
        [InlineData("data/update/pending.json", true)]
        [InlineData("public_html/index.html", true)]
        [InlineData("logs/latest.log", true)]
        [InlineData("modules/x.dll", true)]
        [InlineData("themes/forest/theme.json", true)]
        [InlineData("themes/default/theme.json", false)]
        [InlineData("SharpPress.dll", false)]
        [InlineData("lang/fa.json", false)]
        [InlineData("wwwroot/assets/app.css", false)]
        public void UserDataIsNeverReplaced(string relative, bool kept)
            => Assert.Equal(kept, UpdateFiles.IsKept(relative));

        [Fact]
        public void ApplyBacksUpAndRestorePutsEverythingBack()
        {
            Write("SharpPress.dll", "old dll");
            Write("lang/en.json", "old lang");
            Write("config.json", "secret");
            Write("plugins/Shop/Shop.dll", "plugin");
            Write("untouched.txt", "stays");
            var zip = Path.Combine(_root, "package.zip");
            File.WriteAllBytes(zip, Package(("SharpPress.dll", "new dll"), ("lang/en.json", "new lang"), ("wwwroot/new.css", "added"), ("config.json", "theirs"), ("plugins/Shop/Shop.dll", "theirs")));
            var staging = Path.Combine(_root, "data", "update", "staging");
            var files = UpdateFiles.Extract(zip, staging);
            Assert.Equal(new[] { "SharpPress.dll", "lang/en.json", "wwwroot/new.css" }, files);

            var backup = Path.Combine(_root, "data", "update", "backup", "1.0.0");
            var pending = UpdateFiles.Apply(staging, files, _root, backup, "1.0.0", "1.1.0");
            Assert.Equal("new dll", Text("SharpPress.dll"));
            Assert.Equal("new lang", Text("lang/en.json"));
            Assert.Equal("added", Text("wwwroot/new.css"));
            Assert.Equal("secret", Text("config.json"));
            Assert.Equal("plugin", Text("plugins/Shop/Shop.dll"));
            Assert.Equal("stays", Text("untouched.txt"));
            Assert.Equal(new[] { "SharpPress.dll", "lang/en.json" }, pending.Replaced);
            Assert.Equal(new[] { "wwwroot/new.css" }, pending.Added);

            UpdateFiles.Write(UpdateFiles.PendingPath(_root), pending);
            UpdateFiles.RollBack(_root, new DateTime(2026, 12, 9));
            Assert.Equal("old dll", Text("SharpPress.dll"));
            Assert.Equal("old lang", Text("lang/en.json"));
            Assert.False(File.Exists(Path.Combine(_root, "wwwroot", "new.css")));
            Assert.False(File.Exists(UpdateFiles.PendingPath(_root)));
            var failed = UpdateFiles.Read<FailedUpdate>(UpdateFiles.FailedPath(_root))!;
            Assert.Equal(("1.0.0", "1.1.0"), (failed.From, failed.To));
            UpdateFiles.RollBack(_root, DateTime.UtcNow);
        }

        [Fact]
        public void BadPackagesAndFinishingCleanUp()
        {
            var zip = Path.Combine(_root, "bad.zip");
            File.WriteAllBytes(zip, Package(("../evil.dll", "x")));
            Assert.Throws<InvalidDataException>(() => UpdateFiles.Extract(zip, Path.Combine(_root, "staging")));

            var folder = UpdateFiles.Folder(_root);
            Directory.CreateDirectory(Path.Combine(folder, "backup", "1.0.0"));
            Directory.CreateDirectory(Path.Combine(folder, "backup", "0.9.0"));
            Directory.CreateDirectory(Path.Combine(folder, "staging"));
            File.WriteAllText(Path.Combine(folder, "SharpPress-1.1.0.zip"), "zip");
            UpdateFiles.Write(UpdateFiles.PendingPath(_root), new PendingUpdate { From = "1.0.0", To = "1.1.0", Backup = Path.Combine(folder, "backup", "1.0.0") });
            File.WriteAllText(UpdateFiles.StartedPath(_root), "{}");
            UpdateFiles.Finish(_root);
            Assert.False(File.Exists(UpdateFiles.PendingPath(_root)));
            Assert.False(File.Exists(UpdateFiles.StartedPath(_root)));
            Assert.False(Directory.Exists(Path.Combine(folder, "staging")));
            Assert.False(Directory.Exists(Path.Combine(folder, "backup", "0.9.0")));
            Assert.True(Directory.Exists(Path.Combine(folder, "backup", "1.0.0")));
            Assert.Empty(Directory.GetFiles(folder, "*.zip"));

            File.WriteAllText(UpdateFiles.PendingPath(_root), "{ broken");
            Assert.Null(UpdateFiles.Read<PendingUpdate>(UpdateFiles.PendingPath(_root)));
            Assert.True(UpdateFiles.CanWrite(_root));
            Assert.False(UpdateFiles.CanWrite(Path.Combine(_root, "missing", "folder")));
            UpdateFiles.Delete(Path.Combine(_root, "missing.json"));
        }

        private (UpdateInstaller Installer, UpdateChecker Checker, Web Web, Func<int> Stops) Installer(byte[] package, string? sha = null)
        {
            var web = new Web();
            var hash = sha ?? Convert.ToHexString(SHA256.HashData(package));
            web.Routes[UpdateChecker.LatestUrl] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release("v1.1.0", hash, package.Length)) };
            web.Routes["https://github.com/SharpPress/SharpPress/releases/download/v1.1.0/SharpPress.zip"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };
            var checker = new UpdateChecker(new HttpClient(web), () => DateTime.UtcNow, "1.0.0");
            var stops = 0;
            var installer = new UpdateInstaller(checker, new HttpClient(web), _root, () => stops++);
            return (installer, checker, web, () => stops);
        }

        [Fact]
        public async Task TheInstallerDownloadsChecksInstallsAndAsksForARestart()
        {
            Write("SharpPress.dll", "old");
            Write("config.json", "secret");
            var (installer, checker, _, stops) = Installer(Package(("SharpPress.dll", "new"), ("config.json", "theirs")));
            var release = (await checker.RefreshAsync()).Latest!;
            Assert.Equal("idle", installer.Status.Step);
            Assert.True(installer.CanWrite);

            Assert.True(installer.TryStart(release, "admin"));
            Assert.False(installer.TryStart(release, "admin"));
            await (installer.Running ?? Task.CompletedTask);
            Assert.Equal("restartByHand", installer.Status.Step);
            Assert.Equal(1, stops());
            Assert.Equal("new", Text("SharpPress.dll"));
            Assert.Equal("secret", Text("config.json"));
            Assert.Equal("old", File.ReadAllText(Path.Combine(UpdateFiles.Folder(_root), "backup", "1.0.0", "SharpPress.dll")));
            Assert.Equal("1.1.0", UpdateFiles.Read<PendingUpdate>(UpdateFiles.PendingPath(_root))!.To);

            UpdateInstaller.MarkStarted(_root);
            Assert.False(File.Exists(UpdateFiles.PendingPath(_root)));
            UpdateInstaller.MarkStarted(_root);
        }

        [Fact]
        public async Task BadDownloadsChangeNothing()
        {
            Write("SharpPress.dll", "old");
            var (wrong, wrongChecker, _, wrongStops) = Installer(Package(("SharpPress.dll", "new")), new string('c', 64));
            wrong.TryStart((await wrongChecker.RefreshAsync()).Latest!, "admin");
            await (wrong.Running ?? Task.CompletedTask);
            Assert.Equal("checksum", wrong.Status.Error);
            Assert.Equal(0, wrongStops());
            Assert.Equal("old", Text("SharpPress.dll"));

            var (noDll, noDllChecker, _, _) = Installer(Package(("readme.txt", "hi")));
            noDll.TryStart((await noDllChecker.RefreshAsync()).Latest!, "admin");
            await (noDll.Running ?? Task.CompletedTask);
            Assert.Equal("badPackage", noDll.Status.Error);

            var (evil, evilChecker, _, _) = Installer(Package(("../evil.dll", "x")));
            evil.TryStart((await evilChecker.RefreshAsync()).Latest!, "admin");
            await (evil.Running ?? Task.CompletedTask);
            Assert.Equal("badPackage", evil.Status.Error);

            var (missing, missingChecker, missingWeb, _) = Installer(Package(("SharpPress.dll", "new")));
            var release = (await missingChecker.RefreshAsync()).Latest!;
            missingWeb.Routes.Clear();
            missing.TryStart(release, "admin");
            await (missing.Running ?? Task.CompletedTask);
            Assert.Equal("download", missing.Status.Error);

            var (old, oldChecker, _, _) = Installer(Package(("SharpPress.dll", "new")));
            Assert.False(old.TryStart(new ReleaseInfo("0.9.0", "", "", "", 1, null), "admin"));
            Assert.Equal("old", Text("SharpPress.dll"));
        }

        [Fact]
        public void TheSupervisorRestartsRollsBackAndStops()
        {
            Assert.Equal(Supervisor.Decision.Exit, Supervisor.Decide(0, false, false, false, 0));
            Assert.Equal(Supervisor.Decision.Exit, Supervisor.Decide(1, false, false, false, 0));
            Assert.Equal(Supervisor.Decision.Restart, Supervisor.Decide(UpdateFiles.RestartExitCode, false, false, false, 0));
            Assert.Equal(Supervisor.Decision.Exit, Supervisor.Decide(UpdateFiles.RestartExitCode, true, false, false, 0));
            Assert.Equal(Supervisor.Decision.Restart, Supervisor.Decide(1, false, true, false, 0));
            Assert.Equal(Supervisor.Decision.RollBack, Supervisor.Decide(1, false, true, false, 1));
            Assert.Equal(Supervisor.Decision.Exit, Supervisor.Decide(1, true, true, false, 1));
            Assert.Equal(Supervisor.Decision.Exit, Supervisor.Decide(0, false, true, true, 0));

            var viaDotnet = Supervisor.ChildStart("/usr/bin/dotnet", "/app/SharpPress.dll", new[] { "12001" });
            Assert.Equal(new[] { "/app/SharpPress.dll", "12001" }, viaDotnet.ArgumentList);
            Assert.Equal("1", viaDotnet.Environment[Supervisor.ChildVariable]);
            var viaHost = Supervisor.ChildStart("C:\\app\\SharpPress.exe", "C:\\app\\SharpPress.dll", Array.Empty<string>());
            Assert.Empty(viaHost.ArgumentList);
        }

        [Fact]
        public void ContainersShowTheSiteFolderSize()
        {
            Write("a.bin", new string('x', 1000));
            Write("sub/b.bin", new string('y', 500));
            Assert.Equal(1500, SystemStats.FolderBytes(_root));
            Assert.Equal(0, SystemStats.FolderBytes(Path.Combine(_root, "missing")));

            var stats = new SystemStats(_root, () => DateTime.UtcNow) { SiteFolder = _root };
            Assert.Equal(-1, stats.SiteFolderGB());
            Assert.True(SpinWait.SpinUntil(() => stats.Measuring == null, TimeSpan.FromSeconds(10)));
            Assert.True(stats.SiteFolderGB() > 0);
        }

        [Fact]
        public async Task TheUpdatePageAndItsApiAreForAdminsOnly()
        {
            Write("SharpPress.dll", "old");
            var (installer, checker, _, _) = Installer(Package(("SharpPress.dll", "new")));
            var services = PageHarness.Services();

            var guest = PageHarness.Prepare(new SharpPress.Pages.UpdateModel(PageHarness.Users(false), checker, installer), services);
            Assert.IsType<RedirectToPageResult>(await guest.OnGetAsync());
            Assert.IsType<UnauthorizedResult>(await guest.OnGetCheckAsync());
            Assert.IsType<UnauthorizedResult>(await guest.OnGetStatusAsync());
            Assert.IsType<UnauthorizedResult>(await guest.OnPostInstallAsync());
            Assert.IsType<UnauthorizedResult>(await guest.OnPostDismissAsync());

            var admin = PageHarness.Prepare(new SharpPress.Pages.UpdateModel(PageHarness.Users(true), checker, installer), services);
            Assert.IsType<PageResult>(await admin.OnGetAsync());
            Assert.True(admin.Check.Newer);
            Assert.True(admin.CanWrite);
            Assert.False(admin.Supervised);
            Assert.Null(admin.Failure);
            Assert.Equal("idle", admin.Status.Step);
            _ = admin.InContainer;

            var check = JsonSerializer.Serialize(((JsonResult)await admin.OnGetCheckAsync()).Value);
            Assert.Contains("\"newer\":true", check);
            Assert.Contains("\"latest\":\"1.1.0\"", check);

            var noticeFile = ForcedUpdates.NoticePath(AppContext.BaseDirectory);
            UpdateFiles.Write(noticeFile, new ForcedUpdate { From = "1.0.0", To = "1.1.0", At = DateTime.UtcNow });
            Assert.IsType<JsonResult>(await admin.OnPostDismissAsync());
            Assert.False(File.Exists(noticeFile));

            var install = JsonSerializer.Serialize(((JsonResult)await admin.OnPostInstallAsync()).Value);
            Assert.Contains("\"started\":true", install);
            await (installer.Running ?? Task.CompletedTask);
            var status = JsonSerializer.Serialize(((JsonResult)await admin.OnGetStatusAsync()).Value);
            Assert.Contains("\"step\":\"restartByHand\"", status);

            var upToDate = new UpdateChecker(new HttpClient(new Web()), () => DateTime.UtcNow, "1.0.0");
            var none = PageHarness.Prepare(new SharpPress.Pages.UpdateModel(PageHarness.Users(true), upToDate, new UpdateInstaller(upToDate, new HttpClient(), _root, () => { })), services);
            Assert.Contains("noUpdate", JsonSerializer.Serialize(((JsonResult)await none.OnPostInstallAsync()).Value));
        }
    }
}
