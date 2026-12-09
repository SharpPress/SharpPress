using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using SharpPress.Pages;
using Xunit;

namespace SharpPress.Tests
{
    public class AdminNoticeTests
    {
        private sealed class MemoryTempData : ITempDataProvider
        {
            private IDictionary<string, object> _values = new Dictionary<string, object>();
            public IDictionary<string, object> LoadTempData(HttpContext context) => _values;
            public void SaveTempData(HttpContext context, IDictionary<string, object> values) => _values = new Dictionary<string, object>(values);
        }

        private static TempDataDictionary TempData() => new(new DefaultHttpContext(), new MemoryTempData());

        [Theory]
        [InlineData(NoticeType.Success, "sp-notice-success", "status")]
        [InlineData(NoticeType.Error, "sp-notice-error", "alert")]
        [InlineData(NoticeType.Warning, "sp-notice-warning", "status")]
        [InlineData(NoticeType.Info, "sp-notice-info", "status")]
        public void EachTypeHasItsClassAndRole(NoticeType type, string css, string role)
        {
            var html = new AdminNotice(type, "Saved.").Html();
            Assert.Contains($"class=\"sp-notice {css} is-dismissible\"", html);
            Assert.Contains($"role=\"{role}\"", html);
            Assert.Contains("<p>Saved.</p>", html);
        }

        [Fact]
        public void TextAndLinksAreEncoded()
        {
            var html = AdminNotice.Error("<b>x</b>").With(new NoticeAction("Re\"load", "/a?b=1&c=<2>")).Html();
            Assert.Contains("&lt;b&gt;x&lt;/b&gt;", html);
            Assert.Contains("href=\"/a?b=1&amp;c=&lt;2&gt;\"", html);
            Assert.Contains("Re&quot;load", html);
        }

        [Fact]
        public void PostActionsCarryTheToken()
        {
            var html = AdminNotice.Success("Moved to the Trash.").With(new NoticeAction("Undo", "/admin/posts?handler=Undo&id=4", true)).Html("tok");
            Assert.Contains("<form method=\"post\" action=\"/admin/posts?handler=Undo&amp;id=4\"", html);
            Assert.Contains("name=\"__RequestVerificationToken\" value=\"tok\"", html);
            Assert.Contains(">Undo</button>", html);
        }

        [Fact]
        public void FixedAndInlineNoticesSaySo()
        {
            var html = AdminNotice.Info("x").Fixed().InPlace().Html();
            Assert.DoesNotContain("is-dismissible", html);
            Assert.Contains(" inline\"", html);
        }

        [Fact]
        public void OutOfBandGoesToTheNoticeArea()
            => Assert.StartsWith("<div hx-swap-oob=\"afterbegin:#admin-notices\"><div class=\"sp-notice", AdminNotice.OutOfBand(new[] { AdminNotice.Success("x") }));

        [Fact]
        public void SameTextReplacesAndOnlyFiveAreKept()
        {
            var tempData = TempData();
            for (var i = 0; i < 7; i++)
                tempData.Notify(AdminNotice.Success($"n{i}"));
            tempData.Notify(AdminNotice.Error("n6"));

            var notices = tempData.Take();
            Assert.Equal(new[] { "n2", "n3", "n4", "n5", "n6" }, notices.Select(n => n.Message));
            Assert.Equal(NoticeType.Error, notices[^1].Type);
        }

        [Fact]
        public void OldFlashMessagesStillShow()
        {
            var tempData = TempData();
            tempData["Flash"] = "Saved.";
            tempData["FlashError"] = "Broken.";

            var notices = tempData.Take();
            Assert.Equal(NoticeType.Success, notices.Single(n => n.Message == "Saved.").Type);
            Assert.Equal(NoticeType.Error, notices.Single(n => n.Message == "Broken.").Type);
        }
    }
}
