using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Services.Localization;
using Xunit;

namespace SharpPress.Tests
{
    public class FrontPipelineTests
    {
        [Fact]
        public async Task FilesLoadUnderALanguagePrefix()
        {
            var root = Directory.CreateTempSubdirectory("sharppress-files-");
            try
            {
                Directory.CreateDirectory(Path.Combine(root.FullName, "assets"));
                await File.WriteAllTextAsync(Path.Combine(root.FullName, "assets", "app.css"), "body{}");

                var config = new ServerConfig { SetupStep = 4 };
                config.SiteSettings.General = new GeneralSettings { DefaultLanguage = "en", EnabledLanguages = new List<string> { "en", "fa" } };
                var services = new ServiceCollection()
                    .AddLogging()
                    .AddSingleton(config)
                    .AddSingleton(new TranslationRegistry(root.FullName))
                    .AddSingleton(Fake<IWebHostEnvironment>.Create().Instance)
                    .BuildServiceProvider();

                var app = new ApplicationBuilder(services);
                app.UseLanguageAndFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(root.FullName) });
                app.Run(context => { context.Response.StatusCode = 404; return Task.CompletedTask; });
                var pipeline = app.Build();

                foreach (var path in new[] { "/fa/assets/app.css", "/assets/app.css" })
                {
                    var context = new DefaultHttpContext { RequestServices = services };
                    context.Request.Method = "GET";
                    context.Request.Path = path;
                    await pipeline(context);
                    Assert.Equal(200, context.Response.StatusCode);
                    Assert.Equal("text/css", context.Response.ContentType);
                }
            }
            finally
            {
                root.Delete(true);
            }
        }

        [Fact]
        public async Task FaviconRequestsRedirectToTheLogo()
        {
            var root = Directory.CreateTempSubdirectory("sharppress-favicon-");
            try
            {
                var config = new ServerConfig { SetupStep = 4 };
                config.SiteSettings.General = new GeneralSettings { DefaultLanguage = "en", EnabledLanguages = new List<string> { "en" } };
                var services = new ServiceCollection()
                    .AddLogging()
                    .AddSingleton(config)
                    .AddSingleton(new TranslationRegistry(root.FullName))
                    .AddSingleton(Fake<IWebHostEnvironment>.Create().Instance)
                    .BuildServiceProvider();

                var app = new ApplicationBuilder(services);
                app.UseLanguageAndFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(root.FullName) });
                app.Run(context => { context.Response.StatusCode = 404; return Task.CompletedTask; });
                var pipeline = app.Build();

                var context = new DefaultHttpContext { RequestServices = services };
                context.Request.Method = "GET";
                context.Request.Path = "/favicon.ico";
                await pipeline(context);
                Assert.Equal(301, context.Response.StatusCode);
                Assert.Equal("/assets/logo.svg", context.Response.Headers.Location.ToString());
            }
            finally
            {
                root.Delete(true);
            }
        }
    }
}
