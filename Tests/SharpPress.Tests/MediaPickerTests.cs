using SharpPress.Models;
using SharpPress.Pages;
using Xunit;

namespace SharpPress.Tests
{
    public class MediaPickerTests
    {
        private static MediaItem Item(int id, string type, string name, int minutes, string alt = "")
            => new() { Id = id, MediaType = type, FileName = name, FilePath = $"{id}.bin", AltText = alt, CreatedAt = new DateTime(2026, 1, 1).AddMinutes(minutes) };

        private static readonly MediaItem[] Library =
        {
            Item(1, "image", "beach.jpg", 1, "Sea at dusk"),
            Item(2, "video", "clip.mp4", 2),
            Item(3, "image", "logo.png", 3),
            Item(4, "document", "price-list.pdf", 4),
            Item(5, "audio", "song.mp3", 5)
        };

        [Theory]
        [InlineData("image", new[] { 3, 1 })]
        [InlineData("video", new[] { 2 })]
        [InlineData("audio", new[] { 5 })]
        [InlineData("file", new[] { 5, 4, 3, 2, 1 })]
        [InlineData("nonsense", new[] { 3, 1 })]
        [InlineData(null, new[] { 3, 1 })]
        public void OnlyTheRequestedKindIsListedNewestFirst(string? type, int[] ids)
            => Assert.Equal(ids, MediaPicker.Build(Library, type, null, 1).Items.Select(item => item.Id));

        [Theory]
        [InlineData("LOGO", new[] { 3 })]
        [InlineData("dusk", new[] { 1 })]
        [InlineData("  ", new[] { 3, 1 })]
        [InlineData("zzz", new int[0])]
        public void SearchLooksAtNamesAndAltText(string query, int[] ids)
            => Assert.Equal(ids, MediaPicker.Build(Library, "image", query, 1).Items.Select(item => item.Id));

        [Fact]
        public void PagesGrowByFortyAndSayWhenThereIsMore()
        {
            var many = Enumerable.Range(1, 90).Select(i => Item(i, "image", $"p{i}.png", i)).ToList();
            var first = MediaPicker.Build(many, "image", null, 1);
            Assert.Equal(40, first.Items.Count);
            Assert.True(first.HasMore);
            Assert.Equal(90, first.Items[0].Id);
            var third = MediaPicker.Build(many, "image", null, 3);
            Assert.Equal(90, third.Items.Count);
            Assert.False(third.HasMore);
            Assert.Equal(1, MediaPicker.Build(many, "image", null, 0).Page);
        }

        [Fact]
        public void ASelectedFileOutsideThePageIsStillShown()
        {
            var many = Enumerable.Range(1, 50).Select(i => Item(i, "image", $"p{i}.png", i)).ToList();
            var view = MediaPicker.Build(many, "image", null, 1, selected: 2);
            Assert.Equal(2, view.Items[0].Id);
            Assert.Equal(41, view.Items.Count);
        }

        [Fact]
        public void AnEmptyLibraryIsReportedPerKind()
        {
            Assert.True(MediaPicker.Build(Library.Where(item => item.MediaType != "audio"), "audio", null, 1).LibraryEmpty);
            Assert.False(MediaPicker.Build(Library, "audio", "nothing", 1).LibraryEmpty);
        }

        [Fact]
        public void AddressesAndPreviewsPointAtTheMediaFolder()
        {
            var plain = Item(7, "image", "a.png", 0);
            Assert.Equal("/media/7.bin", MediaPicker.UrlOf(plain));
            Assert.Equal("/media/7.bin", MediaPicker.PreviewOf(plain));
            plain.ThumbnailPath = "7_thumb.jpg";
            Assert.Equal("/media/thumbnails/7_thumb.jpg", MediaPicker.PreviewOf(plain));
        }

        [Theory]
        [InlineData("image", "image/*")]
        [InlineData("video", "video/*")]
        [InlineData("audio", "audio/*")]
        [InlineData("file", "")]
        public void UploadsAcceptTheRightFiles(string type, string accept)
            => Assert.Equal(accept, MediaPicker.Accept(type));
    }
}
