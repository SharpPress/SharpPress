using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Pages;
using SharpPress.Services;
using SharpPress.Services.Database;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class SetupTemplateTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private readonly string _root = Directory.CreateTempSubdirectory("sharppress-setup-templates-").FullName;

        public void Dispose() => Directory.Delete(_root, true);

        private sealed class StoreHandler : HttpMessageHandler
        {
            public string? Json { get; init; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(Json == null
                    ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json) });
        }

        private ConfigManager? _config;

        private SetupModel Create(string? json, int setupStep = 3, string? language = null)
        {
            var configPath = Path.Combine(_root, "config.json");
            var languageJson = language == null ? string.Empty : $", \"Language\": \"{language}\"";
            File.WriteAllText(configPath, $$"""{ "JwtSecret": "secret-value-that-is-long-enough", "SetupStep": {{setupStep}}{{languageJson}} }""");
            _config = new ConfigManager(configPath, Log, _ => null);
            var templates = new TemplateStore(new HttpClient(new StoreHandler { Json = json }), new ServiceCollection().BuildServiceProvider(), new System.Version(9, 0, 0), "https://store.test/templates.json");
            var database = (FeatherDatabase)RuntimeHelpers.GetUninitializedObject(typeof(FeatherDatabase));
            var services = PageHarness.Services();
            var model = new SetupModel(database, Fake<IAuthenticationService>.Create().Instance, _config, Log, templates, services.GetRequiredService<SharpPress.Services.Localization.TranslationRegistry>());
            return PageHarness.Prepare(model, services);
        }

        [Fact]
        public async Task TheFirstStepAsksForTheLanguageBeforeTheDatabase()
        {
            var page = Create(null, setupStep: 1);

            await page.OnGet();

            Assert.Equal(0, page.Step);
            Assert.Contains("en", page.Languages);
            Assert.Contains("fa", page.Languages);
            Assert.Equal("فارسی", SetupModel.NativeName("fa"));
            Assert.Equal("English", SetupModel.NativeName("en"));
        }

        [Fact]
        public async Task ChoosingALanguageSavesItAndMovesOnToTheDatabase()
        {
            var page = Create(null, setupStep: 1);

            Assert.IsType<RedirectResult>(await page.OnPostLanguageAsync("fa"));
            Assert.Equal("fa", _config!.Config.Language);

            await page.OnGet();
            Assert.Equal(1, page.Step);
        }

        [Fact]
        public async Task AnUnknownLanguageIsNotSaved()
        {
            var page = Create(null, setupStep: 1);

            Assert.IsType<RedirectResult>(await page.OnPostLanguageAsync("xx"));
            Assert.Null(_config!.Config.Language);
        }

        [Fact]
        public async Task AnExistingLanguageSkipsTheLanguageStep()
        {
            var page = Create(null, setupStep: 1, language: "en");

            await page.OnGet();

            Assert.Equal(1, page.Step);
            Assert.Empty(page.Languages);
        }

        [Fact]
        public async Task TheSiteStepListsTheTemplatesThisVersionCanApply()
        {
            var page = Create("""{ "templates": [ { "Id": "shop", "Name": "Shop", "Description": "Sells things" }, { "Id": "future", "Name": "Future", "MinVersion": "99.0" } ] }""");

            await page.OnGet();

            Assert.Equal(new[] { "shop" }, page.Templates.Select(template => template.Id));
            Assert.False(page.TemplatesUnavailable);
        }

        [Fact]
        public async Task AnUnreachableStoreLeavesOnlyStartEmpty()
        {
            var page = Create(null);

            await page.OnGet();

            Assert.Empty(page.Templates);
            Assert.True(page.TemplatesUnavailable);
        }

        [Fact]
        public void AnEmptyTemplateChoiceIsNotARequiredField()
        {
            var property = typeof(SetupModel.SiteInput).GetProperty(nameof(SetupModel.SiteInput.TemplateId))!;

            Assert.Equal(NullabilityState.Nullable, new NullabilityInfoContext().Create(property).WriteState);
        }

        [Fact]
        public async Task StartEmptyFinishesSetup()
        {
            var page = Create(null);
            page.Step3 = new SetupModel.SiteInput { SiteUrl = "https://example.com" };

            var result = Assert.IsType<RedirectResult>(await page.OnPostStep3Async());

            Assert.Equal("/Admin", result.Url);
            Assert.Equal(4, _config!.Config.SetupStep);
        }

        [Fact]
        public async Task AnUnavailableTemplateKeepsTheSiteStepOpen()
        {
            var page = Create("""{ "templates": [ { "Id": "shop", "Name": "Shop" } ] }""");
            page.Step3 = new SetupModel.SiteInput { SiteUrl = "https://example.com", TemplateId = "missing" };

            Assert.IsType<PageResult>(await page.OnPostStep3Async());

            Assert.Equal(3, page.Step);
            Assert.False(string.IsNullOrEmpty(page.ErrorMessage));
            Assert.Equal(new[] { "shop" }, page.Templates.Select(template => template.Id));
        }
    }
}
