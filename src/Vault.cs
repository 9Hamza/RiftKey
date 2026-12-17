using System;
using System.Security.Cryptography;
using System.Text;

namespace RiftKey
{
    /// <summary>Windows encrypts each password for this Windows user only.</summary>
    internal static class Vault
    {
        // Permanent. Every saved password depends on this exact text.
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LeagueSwitcher.v2");

        public static string Protect(string plain)
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            try { return Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        /// <summary>Returns characters instead of a string so the caller can wipe them.</summary>
        public static char[] Unprotect(string blob)
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetChars(bytes); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        public static bool TryUnprotect(string blob, out char[] plain)
        {
            plain = null;
            try { plain = Unprotect(blob); return true; }
            catch (CryptographicException) { return false; }
            catch (FormatException) { return false; }
        }
    }
}
