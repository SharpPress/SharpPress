using MailKit.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Pages;
using SharpPress.Services;
using SharpPress.Services.Localization;
using static SharpPress.Tests.PageHarness;

namespace SharpPress.Tests
{
    public class EmailSettingsTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));
        private readonly string _root = Directory.CreateTempSubdirectory().FullName;
        private ConfigManager? _config;

        public void Dispose() => Directory.Delete(_root, true);

        [Theory]
        [InlineData("ssl", false, "ssl")]
        [InlineData(" STARTTLS ", false, "starttls")]
        [InlineData("none", true, "none")]
        [InlineData("", true, "starttls")]
        [InlineData("odd", false, "none")]
        public void SecurityComesFromTheSettingOrTheOldSwitch(string security, bool useSsl, string expected)
            => Assert.Equal(expected, EmailService.Security(new ServerConfig { email_security = security, email_useSsl = useSsl }));

        [Fact]
        public void SocketOptionsMatchTheSecurityMode()
        {
            Assert.Equal(SecureSocketOptions.SslOnConnect, EmailService.SocketOptions("ssl"));
            Assert.Equal(SecureSocketOptions.StartTls, EmailService.SocketOptions("starttls"));
            Assert.Equal(SecureSocketOptions.None, EmailService.SocketOptions("none"));
        }

        [Fact]
        public void MessagesUseTheFromAddressAndName()
        {
            var config = new ServerConfig { email_host = "smtp.site.test", email_username = "login@site.test", email_from = "shop@site.test", email_fromName = "Site Shop" };
            using var message = EmailService.BuildMessage(config, "buyer@site.test", "Hi", "<p>Hi</p>", true);

            Assert.Equal("\"Site Shop\" <shop@site.test>", message.From.ToString());
            Assert.Equal("buyer@site.test", message.To.ToString());
            Assert.Contains("<p>Hi</p>", message.HtmlBody);

            config.email_from = "";
            config.email_fromName = "";
            using var plain = EmailService.BuildMessage(config, "buyer@site.test", "Hi", "Hi", false);
            Assert.Equal("login@site.test", plain.From.ToString());
            Assert.Equal("Hi", plain.TextBody);
        }

        [Fact]
        public void OnlyAFilledInServerCountsAsSetUp()
        {
            Assert.False(EmailService.IsConfigured(new ServerConfig()));
            Assert.False(EmailService.IsConfigured(new ServerConfig { email_host = "", email_username = "a@b.test" }));
            Assert.True(EmailService.IsConfigured(new ServerConfig { email_host = "smtp.b.test", email_username = "", email_from = "a@b.test" }));
        }

        [Fact]
        public async Task SendingWithoutASetUpServerFailsClearly()
        {
            var service = new EmailService(new ServerConfig { email_host = "" });

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SendAsync("a@b.test", "s", "b"));
        }

        [Theory]
        [InlineData("smtp.site.test", 587, "", null)]
        [InlineData("smtp site", 587, "", "core.admin.email.badHost")]
        [InlineData("http://smtp", 587, "", "core.admin.email.badHost")]
        [InlineData("smtp.site.test", 0, "", "core.admin.email.badPort")]
        [InlineData("smtp.site.test", 70000, "", "core.admin.email.badPort")]
        [InlineData("smtp.site.test", 465, "not an address", "core.admin.email.badFrom")]
        public void EmailFieldsAreChecked(string host, int port, string from, string? expected)
            => Assert.Equal(expected, SettingsModel.EmailError(new SettingsModel.SettingsInput { EmailHost = host, EmailPort = port, EmailFrom = from }));

        [Fact]
        public void AnEmptyPasswordKeepsTheSavedOne()
        {
            var config = new ServerConfig { email_password = "secret" };
            SettingsModel.ApplyEmail(config, new SettingsModel.SettingsInput { EmailHost = " smtp.site.test ", EmailPort = 465, EmailUsername = "me@site.test", EmailSecurity = "SSL", EmailFrom = " a@site.test ", EmailFromName = " Site " });

            Assert.Equal("smtp.site.test", config.email_host);
            Assert.Equal(465, config.email_port);
            Assert.Equal("secret", config.email_password);
            Assert.Equal("ssl", config.email_security);
            Assert.True(config.email_useSsl);
            Assert.Equal("a@site.test", config.email_from);
            Assert.Equal("Site", config.email_fromName);

            SettingsModel.ApplyEmail(config, new SettingsModel.SettingsInput { EmailHost = "smtp.site.test", EmailUsername = "me@site.test", EmailPassword = "new", EmailSecurity = "odd" });
            Assert.Equal("new", config.email_password);
            Assert.Equal("starttls", config.email_security);

            SettingsModel.ApplyEmail(config, new SettingsModel.SettingsInput { EmailHost = "smtp.site.test", EmailUsername = "", EmailSecurity = "none" });
            Assert.Equal("", config.email_password);
            Assert.False(config.email_useSsl);
        }

        private (SettingsModel Page, ConfigManager Config, List<(string To, string Subject)> Sent) Page(Func<Task>? send = null)
        {
            var path = Path.Combine(_root, "config.json");
            if (_config == null)
            {
                File.WriteAllText(path, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
                _config = new ConfigManager(path, Log, _ => null);
                _config.Config.SiteSettings.General ??= new GeneralSettings();
            }
            var config = _config;
            var sent = new List<(string, string)>();
            var (email, _) = Fake<IEmailService>.Create(new()
            {
                ["SendAsync"] = args =>
                {
                    sent.Add(((string)args[0]!, (string)args[1]!));
                    return send?.Invoke() ?? Task.CompletedTask;
                }
            });
            var services = PageHarness.Services(collection =>
            {
                collection.AddMvcCore();
                collection.AddSingleton(email);
                collection.AddSingleton(Fake<IPostService>.Create().Instance);
            });
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(true) });
            var page = Prepare(new SettingsModel(config, Users(true), bus, services.GetRequiredService<TranslationRegistry>()), services);
            return (page, config, sent);
        }

        [Fact]
        public async Task TheEmailTabSavesAndShowsTheSettings()
        {
            var (page, config, _) = Page();
            page.Input = new SettingsModel.SettingsInput { SiteName = "Site", SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30, EmailHost = "smtp.site.test", EmailPort = 465, EmailUsername = "me@site.test", EmailPassword = "pw", EmailSecurity = "ssl" };
            var redirect = Assert.IsType<RedirectToPageResult>(await page.OnPost("email"));

            Assert.Equal("email", redirect.RouteValues!["tab"]);
            Assert.Equal("smtp.site.test", config.Config.email_host);
            Assert.Equal("pw", config.Config.email_password);

            (page, _, _) = Page();
            await page.OnGet("email");
            Assert.Equal("email", page.ActiveTab);
            Assert.Equal("", page.Input.EmailPassword);
            Assert.True(page.HasEmailPassword);
            Assert.Equal("ssl", page.Input.EmailSecurity);

            (page, config, _) = Page();
            page.Input = new SettingsModel.SettingsInput { SiteName = "Site", SiteUrl = "site.test", DefaultLanguage = "en", EmailHost = "smtp.site.test", EmailPort = 0 };
            await page.OnPost("email");
            Assert.Equal("The port must be between 1 and 65535.", page.TempData["ErrorMessage"]);
            Assert.Equal(465, config.Config.email_port);
        }

        [Fact]
        public async Task TheTestEmailGoesToTheAdminAndReportsTheResult()
        {
            var (page, config, sent) = Page();
            await page.OnPostTestEmail();
            Assert.Equal("Your account has no email address to send the test to.", page.TempData["ErrorMessage"]);

            config.Config.SiteSettings.General.AdminEmail = "owner@site.test";
            await config.SaveConfig();
            (page, config, sent) = Page();
            await page.OnPostTestEmail();
            Assert.Equal("Fill in the mail server and username or from address, then save.", page.TempData["ErrorMessage"]);
            Assert.Empty(sent);

            config.Config.email_host = "smtp.site.test";
            config.Config.email_username = "me@site.test";
            await config.SaveConfig();
            (page, _, sent) = Page();
            var result = Assert.IsType<RedirectToPageResult>(await page.OnPostTestEmail());
            Assert.Equal("email", result.RouteValues!["tab"]);
            Assert.Equal("A test email was sent to owner@site.test.", page.TempData["SuccessMessage"]);
            Assert.Equal("owner@site.test", Assert.Single(sent).To);

            (page, _, _) = Page(() => Task.FromException(new InvalidOperationException("refused")));
            page.Request.Headers["HX-Request"] = "true";
            Assert.IsType<PartialViewResult>(await page.OnPostTestEmail());
            Assert.Equal("The test email could not be sent: refused", page.Status!.Text);
            Assert.Equal("smtp.site.test", page.Input.EmailHost);
        }
    }
}
