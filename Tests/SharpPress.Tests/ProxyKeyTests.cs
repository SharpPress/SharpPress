using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Plugins;
using Xunit;

namespace SharpPress.Tests
{
    public class ProxyKeyTests
    {
        private const string Secret = "secret-value-that-is-long-enough";

        private static async Task<HttpContext> Send(string? key, string? secret = Secret)
        {
            var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
            var app = new ApplicationBuilder(services);
            app.UseProxyKey(() => secret);
            app.Run(_ => Task.CompletedTask);

            var context = new DefaultHttpContext { RequestServices = services };
            context.Connection.RemoteIpAddress = IPAddress.Parse("81.12.50.10");
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("10.0.0.5", 1063);
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-Host"] = "shop.test";
            if (key != null)
                context.Request.Headers[ProxyKey.HeaderName] = key;

            await app.Build()(context);
            return context;
        }

        [Fact]
        public void TheKeyIsThePrefixedSha256InLowercaseHex()
        {
            var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("sharppress-proxy-key:" + Secret))).ToLowerInvariant();
            Assert.Equal(expected, ProxyKey.Compute(Secret));
            Assert.NotEqual(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Secret))).ToLowerInvariant(), ProxyKey.Compute(Secret));
        }

        [Fact]
        public async Task ForwardedHeadersAreUsedWhenTheKeyMatches()
        {
            var context = await Send(ProxyKey.Compute(Secret));

            Assert.Equal("https", context.Request.Scheme);
            Assert.Equal("shop.test", context.Request.Host.Value);
            Assert.Equal("203.0.113.7", context.Connection.RemoteIpAddress!.ToString());
            Assert.False(context.Request.Headers.ContainsKey(ProxyKey.HeaderName));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("wrong")]
        [InlineData(Secret)]
        public async Task ForwardedHeadersAreIgnoredWithoutTheRightKey(string? key)
        {
            var context = await Send(key);

            Assert.Equal("http", context.Request.Scheme);
            Assert.Equal("10.0.0.5:1063", context.Request.Host.Value);
            Assert.Equal("81.12.50.10", context.Connection.RemoteIpAddress!.ToString());
            Assert.False(context.Request.Headers.ContainsKey(ProxyKey.HeaderName));
        }

        [Fact]
        public async Task PluginLinksUseTheForwardedHostInsteadOfTheConfiguredAddress()
        {
            var services = new ServiceCollection().AddSingleton(new ServerConfig { PanelDomain = "configured.test" }).BuildServiceProvider();
            var pages = new PluginPages(services);

            Assert.Equal("https://shop.test", pages.SiteUrl(await Send(ProxyKey.Compute(Secret))));
            Assert.Equal("https://configured.test", pages.SiteUrl(await Send("wrong")));
        }

        [Fact]
        public async Task AnEmptySecretNeverMatches()
        {
            var context = await Send(ProxyKey.Compute(string.Empty), string.Empty);
            Assert.Equal("10.0.0.5:1063", context.Request.Host.Value);
        }

        [Fact]
        public void AChangedSecretReplacesTheCachedKey()
        {
            Assert.True(ProxyKey.Matches(ProxyKey.Compute("first"), "first"));
            Assert.True(ProxyKey.Matches(ProxyKey.Compute("second"), "second"));
            Assert.False(ProxyKey.Matches(ProxyKey.Compute("first"), "second"));
        }
    }
}
