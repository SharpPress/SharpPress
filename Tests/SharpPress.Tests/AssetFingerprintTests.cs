using SharpPress.Services;

namespace SharpPress.Tests
{
    public class AssetFingerprintTests
    {
        [Fact]
        public void HashIsEightLowercaseHexCharacters()
        {
            var hash = AssetFingerprint.Of("body{}"u8);
            Assert.Matches("^[0-9a-f]{8}$", hash);
            Assert.Equal(hash, AssetFingerprint.Of("body{}"u8));
        }

        [Fact]
        public void HashChangesWithTheContent()
        {
            Assert.NotEqual(AssetFingerprint.Of("body{}"u8), AssetFingerprint.Of("body{color:red}"u8));
        }

        [Fact]
        public void FileHashFollowsEditsAndMissingFilesHaveNoHash()
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            var path = Path.Combine(root, "app.css");
            Assert.Null(AssetFingerprint.OfFile(path));

            File.WriteAllText(path, "body{}");
            var first = AssetFingerprint.OfFile(path);
            Assert.Equal(AssetFingerprint.Of("body{}"u8), first);

            File.WriteAllText(path, "body{color:red}");
            Assert.NotEqual(first, AssetFingerprint.OfFile(path));

            File.WriteAllText(path, "body{}");
            Assert.Equal(first, AssetFingerprint.OfFile(path));

            Directory.Delete(root, true);
        }
    }
}
