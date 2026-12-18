using System.Security.Cryptography;
using System.Text;

namespace Converge.Data.Services
{
    // Low-level primitives: PBKDF2-SHA256 key derivation and AES-256-GCM encryption.
    // GCM is authenticated, so a wrong key or altered data always fails to decrypt -
    // the vault's password check and the Change Password safety check depend on that.
    public static class CryptoUtils
    {
        private const int NonceSize = 12;
        private const int TagSize = 16;

        public static string GenerateSalt(int length = 32)
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(length));
        }

        public static byte[] DeriveKey(string password, string base64Salt, int iterations = 100_000)
        {
            var saltBytes = Convert.FromBase64String(base64Salt);
            return Rfc2898DeriveBytes.Pbkdf2(password, saltBytes, iterations, HashAlgorithmName.SHA256, 32); // 256-bit key
        }

        // Returns base64 of nonce | tag | ciphertext.
        public static string Encrypt(string plainText, byte[] key)
        {
            var plainBytes = Encoding.UTF8.GetBytes(plainText);
            var combined = new byte[NonceSize + TagSize + plainBytes.Length];
            var nonce = combined.AsSpan(0, NonceSize);
            var tag = combined.AsSpan(NonceSize, TagSize);
            var cipher = combined.AsSpan(NonceSize + TagSize);

            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plainBytes, cipher, tag);

            return Convert.ToBase64String(combined);
        }

        // Throws InvalidOperationException for a wrong key, altered data, or anything
        // that is not ciphertext produced by Encrypt (plain text included).
        public static string Decrypt(string encryptedText, byte[] key)
        {
            try
            {
                var combined = Convert.FromBase64String(encryptedText);
                if (combined.Length < NonceSize + TagSize)
                    throw new CryptographicException("Ciphertext is too short.");

                var nonce = combined.AsSpan(0, NonceSize);
                var tag = combined.AsSpan(NonceSize, TagSize);
                var cipher = combined.AsSpan(NonceSize + TagSize);
                var plainBytes = new byte[cipher.Length];

                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plainBytes);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                throw new InvalidOperationException("Decryption failed due to incorrect password or corrupted data.", ex);
            }
        }
    }
}
