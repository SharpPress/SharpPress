using System.Text.RegularExpressions;
using SharpPress.Helpers;

namespace SharpPress.Tests
{
    public class UiTests
    {
        private static string Root()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "SharpPress.sln")))
                directory = directory.Parent;

            return directory?.FullName ?? throw new InvalidOperationException("SharpPress.sln was not found.");
        }

        private static IEnumerable<string> Pages()
            => new[] { Path.Combine("Server", "Pages"), Path.Combine("Samples", "SamplePlugin", "Pages") }
                .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Root(), folder), "*.cshtml", SearchOption.AllDirectories));

        private static string Asset(string name)
            => File.ReadAllText(Path.Combine(Root(), "Server", "wwwroot", "assets", name));

        [Fact]
        public void PagesHaveNoOwnStyleBlocks()
        {
            Assert.DoesNotContain(Pages(), page => File.ReadAllText(page).Contains("<style"));
        }

        [Fact]
        public void PagesLoadNothingFromOtherHosts()
        {
            var external = new Regex("<(script|link|img)[^>]+(src|href)=\"(https?:)?//", RegexOptions.IgnoreCase);

            Assert.DoesNotContain(Pages(), page => external.IsMatch(File.ReadAllText(page)));
            Assert.DoesNotMatch("url\\(|@import|https?://", Asset("app.css"));
        }

        [Fact]
        public void StylesheetHasNoGradientsBlurOrGlow()
        {
            Assert.DoesNotMatch("gradient|blur\\(|backdrop-filter|box-shadow:\\s*0 0|text-shadow", Asset("app.css"));
        }

        [Fact]
        public void StylesheetUsesLogicalSidesSoRtlIsOneDirectionChange()
        {
            Assert.DoesNotMatch("\\b(margin|padding|border|inset)-(left|right)\\b|\\btext-align:\\s*(left|right)\\b|\\bfloat:\\s*(left|right)\\b|(^|[\\s;{])(left|right):", Asset("app.css"));
        }

        [Fact]
        public void StatusPagesUseTheSharedStylesheetAndEncodeTheAddress()
        {
            var t = new SharpPress.Services.Localization.TranslationRegistry().For();
            var pages = new[] { StatusPages.Banned(t, "a@b.co"), StatusPages.Maintenance(t, "a@b.co"), StatusPages.NotFound(t), StatusPages.TooLarge(t), StatusPages.Timeout(t), StatusPages.ServerError(t), StatusPages.WebSocketOnly(t) };

            Assert.All(pages, page => Assert.Contains("/assets/app.css", page));
            Assert.All(pages, page => Assert.DoesNotContain("core.status", page));
            Assert.DoesNotContain("\"><script>", StatusPages.Banned(t, "\"><script>"));
        }

        [Fact]
        public void TheWebSocketAddressShowsTheSharedStatusPage()
        {
            var t = new SharpPress.Services.Localization.TranslationRegistry().For();
            var logs = Directory.CreateTempSubdirectory().FullName;
            using var logger = new SharpPress.Services.Logger(logs);
            var server = new SharpPress.Servers.WebSocketServer(new SharpPress.Models.ServerSettings { httpPort = 5999 }, logger, t);

            var page = System.Text.Encoding.UTF8.GetString(server.RejectionPage());

            Assert.Contains("/assets/app.css", page);
            Assert.DoesNotContain("<style", page);
        }

        [Fact]
        public async Task ScriptErrorsShowTheSharedStatusPage()
        {
            var t = new SharpPress.Services.Localization.TranslationRegistry().For();
            var collection = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<SharpPress.Localization.ITranslator>(collection, t);
            var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(collection);
            var run = typeof(SharpPress.Endpoints).GetMethod("ExecutePhpFile", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var php = typeof(SharpPress.Endpoints).GetField("_phpExecutablePath", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

            async Task<(int Status, string Body)> Run(long? length)
            {
                var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
                context.Request.ContentLength = length;
                context.Response.Body = new MemoryStream();
                await (Task<bool>)run.Invoke(null, new object[] { context, Path.Combine(Path.GetTempPath(), "missing.php") })!;
                context.Response.Body.Position = 0;
                return (context.Response.StatusCode, await new StreamReader(context.Response.Body).ReadToEndAsync());
            }

            var tooLarge = await Run(long.MaxValue);
            Assert.Equal(413, tooLarge.Status);
            Assert.Contains("/assets/app.css", tooLarge.Body);

            var previous = php.GetValue(null);
            php.SetValue(null, Path.Combine(Path.GetTempPath(), "no-such-php-" + Guid.NewGuid().ToString("N")));
            try
            {
                var failed = await Run(null);
                Assert.Equal(500, failed.Status);
                Assert.Contains("/assets/app.css", failed.Body);

                php.SetValue(null, OperatingSystem.IsWindows() ? "where" : "ls");
                var scriptError = await Run(null);
                Assert.Equal(500, scriptError.Status);
                Assert.Contains("/assets/app.css", scriptError.Body);
            }
            finally
            {
                php.SetValue(null, previous);
            }
        }
    }
}
