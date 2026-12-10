using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using SharpPress.Models;

namespace SharpPress.Services.General
{
    public static class PostPasswords
    {
        public const string Purpose = "SharpPress.PostPassword";

        public static string CookieName(int postId) => "sp_post_" + postId.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static bool IsProtected(Post post) => !string.IsNullOrEmpty(post.Password);

        public static string Seal(IDataProtectionProvider protection, Post post)
            => protection.CreateProtector(Purpose).Protect(Payload(post));

        public static bool IsUnlocked(IDataProtectionProvider protection, Post post, string? cookie)
        {
            if (!IsProtected(post))
                return true;
            if (string.IsNullOrEmpty(cookie))
                return false;

            try
            {
                return protection.CreateProtector(Purpose).Unprotect(cookie) == Payload(post);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return false;
            }
        }

        private static string Payload(Post post) => $"{post.Id}:{post.Password}";
    }
}
