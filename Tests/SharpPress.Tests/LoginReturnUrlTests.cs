using SharpPress.Pages;

namespace SharpPress.Tests
{
    public class LoginReturnUrlTests
    {
        [Theory]
        [InlineData("/shop/account", true)]
        [InlineData("/fa/shop/account?tab=orders", true)]
        [InlineData("/", true)]
        [InlineData("https://evil.test/", false)]
        [InlineData("http://evil.test/", false)]
        [InlineData("//evil.test", false)]
        [InlineData("/\\evil.test", false)]
        [InlineData("evil.test", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void LoginReturnUrlOnlyLocal(string? url, bool local)
            => Assert.Equal(local, ScreenOptionsModel.IsLocal(url));
    }
}
