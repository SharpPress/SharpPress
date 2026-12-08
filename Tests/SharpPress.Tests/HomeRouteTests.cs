using SharpPress.Helpers;
using Xunit;

namespace SharpPress.Tests
{
    public class HomeRouteTests
    {
        [Theory]
        [InlineData(null, null, null)]
        [InlineData("", null, null)]
        [InlineData(" Posts ", null, null)]
        [InlineData("/shop", "/shop", null)]
        [InlineData("/shop/", "/shop", null)]
        [InlineData("/shop/category/phones", "/shop/category/phones", null)]
        [InlineData("about", null, "about")]
        [InlineData(" درباره ", null, "درباره")]
        [InlineData("/", null, null)]
        [InlineData("//evil.test", null, null)]
        [InlineData("/\\evil.test", null, null)]
        [InlineData("/shop?x=1", null, null)]
        [InlineData("/shop#top", null, null)]
        public void HomePageChoices(string? value, string? path, string? slug)
        {
            Assert.Equal((path, slug), HomeRoute.Choice(value));
        }

        [Fact]
        public void LongAddressesAreRefused()
        {
            Assert.Equal((null, null), HomeRoute.Choice("/" + new string('a', 250)));
        }
    }
}
