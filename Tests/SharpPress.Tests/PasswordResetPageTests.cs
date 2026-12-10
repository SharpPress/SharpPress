using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Pages;
using SharpPress.Services;
using Xunit;

namespace SharpPress.Tests
{
    public class PasswordResetPageTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        [Fact]
        public async Task ForgotPasswordSendsALinkOnlyWhenAnAccountMatches()
        {
            var user = new User { Username = "reader", Email = "reader@example.test", PasswordResetToken = "token-1" };
            var sent = new List<(string To, string Subject, string Body)>();
            var (users, _) = Fake<IUserService>.Create(new()
            {
                ["StartPasswordResetAsync"] = args => Task.FromResult<User?>((string?)args[0] == "reader" ? user : null)
            });
            var (email, _) = Fake<IEmailService>.Create(new()
            {
                ["SendAsync"] = args =>
                {
                    sent.Add(((string)args[0]!, (string)args[1]!, (string)args[2]!));
                    return Task.CompletedTask;
                }
            });
            var services = PageHarness.Services(s => s.AddSingleton(users).AddSingleton(email).AddSingleton(Log));

            var unknown = PageHarness.Prepare(new ForgotPasswordModel(), services);
            unknown.Login = "nobody";
            Assert.IsType<PageResult>(await unknown.OnPostAsync());
            Assert.True(unknown.Sent);
            Assert.Empty(sent);

            var known = PageHarness.Prepare(new ForgotPasswordModel(), services);
            known.Login = "reader";
            Assert.IsType<PageResult>(await known.OnPostAsync());
            Assert.True(known.Sent);
            var mail = Assert.Single(sent);
            Assert.Equal("reader@example.test", mail.To);
            Assert.Contains("/reset-password?email=reader%40example.test&token=token-1", mail.Body);
        }

        [Fact]
        public async Task ForgotPasswordAnswersTheSameWhenTheEmailCannotBeSent()
        {
            var user = new User { Username = "reader", Email = "reader@example.test", PasswordResetToken = "token-2" };
            var (users, _) = Fake<IUserService>.Create(new()
            {
                ["StartPasswordResetAsync"] = _ => Task.FromResult<User?>(user)
            });
            var (email, _) = Fake<IEmailService>.Create(new()
            {
                ["SendAsync"] = _ => Task.FromException(new InvalidOperationException("smtp is not set up"))
            });
            var services = PageHarness.Services(s => s.AddSingleton(users).AddSingleton(email).AddSingleton(Log));

            var page = PageHarness.Prepare(new ForgotPasswordModel(), services);
            page.Login = "reader";
            Assert.IsType<PageResult>(await page.OnPostAsync());
            Assert.True(page.Sent);
        }

        [Fact]
        public async Task ResetPasswordChecksTheTwoPasswordsAndSavesWithTheToken()
        {
            var requests = new List<ChangePasswordRequest>();
            var (users, _) = Fake<IUserService>.Create(new()
            {
                ["ConfirmPasswordResetAsync"] = args =>
                {
                    requests.Add((ChangePasswordRequest)args[0]!);
                    return Task.FromResult((true, "ok"));
                }
            });
            var services = PageHarness.Services(s => s.AddSingleton(users));

            var page = PageHarness.Prepare(new ResetPasswordModel(users), services);
            page.Email = "reader@example.test";
            page.Token = "token-1";
            page.NewPassword = "longenough1";
            page.ConfirmPassword = "different1";
            await page.OnPostAsync();
            Assert.Equal("The two passwords do not match.", page.ErrorMessage);
            Assert.Empty(requests);

            page.NewPassword = "short";
            page.ConfirmPassword = "short";
            await page.OnPostAsync();
            Assert.Equal("Use at least 8 characters.", page.ErrorMessage);
            Assert.Empty(requests);

            page.NewPassword = "longenough1";
            page.ConfirmPassword = "longenough1";
            await page.OnPostAsync();
            Assert.True(page.Done);
            var request = Assert.Single(requests);
            Assert.Equal("token-1", request.Token);
            Assert.Equal("reader@example.test", request.Email);
            Assert.Equal("longenough1", request.NewPassword);
        }
    }
}
