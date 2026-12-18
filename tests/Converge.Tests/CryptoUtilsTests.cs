using Converge.Data.Services;

namespace Converge.Tests;

public class CryptoUtilsTests
{
    private static byte[] NewKey(string password = "correct horse") =>
        CryptoUtils.DeriveKey(password, CryptoUtils.GenerateSalt(), iterations: 1_000);

    [Fact]
    public void Encrypt_then_Decrypt_returns_the_original_text()
    {
        var key = NewKey();

        var cipher = CryptoUtils.Encrypt("s3cret-p@ss", key);

        Assert.Equal("s3cret-p@ss", CryptoUtils.Decrypt(cipher, key));
    }

    [Fact]
    public void Decrypt_with_the_wrong_key_always_fails()
    {
        // Authenticated encryption: a wrong key must never return garbage. Repeated,
        // because the old AES-CBC code passed a single attempt ~255 times in 256.
        var right = NewKey("right");
        var wrong = NewKey("wrong");

        for (var i = 0; i < 300; i++)
        {
            var cipher = CryptoUtils.Encrypt("s3cret", right);
            Assert.Throws<InvalidOperationException>(() => CryptoUtils.Decrypt(cipher, wrong));
        }
    }

    [Fact]
    public void Decrypt_rejects_altered_ciphertext()
    {
        var key = NewKey();
        var bytes = Convert.FromBase64String(CryptoUtils.Encrypt("s3cret", key));
        bytes[^1] ^= 0x01;

        Assert.Throws<InvalidOperationException>(() => CryptoUtils.Decrypt(Convert.ToBase64String(bytes), key));
    }

    [Theory]
    [InlineData("hunter2")]   // plain text, not base64
    [InlineData("QUJD")]      // valid base64, too short to be ciphertext
    [InlineData("")]
    public void Decrypt_rejects_anything_that_is_not_ciphertext(string notCiphertext)
    {
        Assert.Throws<InvalidOperationException>(() => CryptoUtils.Decrypt(notCiphertext, NewKey()));
    }

    [Fact]
    public void Encrypt_does_not_return_the_plain_text()
    {
        var cipher = CryptoUtils.Encrypt("s3cret-p@ss", NewKey());

        Assert.DoesNotContain("s3cret", cipher);
    }

    [Fact]
    public void Encrypting_the_same_text_twice_gives_different_ciphertext()
    {
        // A fresh IV per call, so equal passwords are not visible as equal rows.
        var key = NewKey();

        Assert.NotEqual(CryptoUtils.Encrypt("same", key), CryptoUtils.Encrypt("same", key));
    }

    [Fact]
    public void DeriveKey_is_repeatable_for_the_same_password_and_salt()
    {
        var salt = CryptoUtils.GenerateSalt();

        Assert.Equal(
            CryptoUtils.DeriveKey("pw", salt, iterations: 1_000),
            CryptoUtils.DeriveKey("pw", salt, iterations: 1_000));
    }

    [Fact]
    public void DeriveKey_differs_when_the_salt_differs()
    {
        Assert.NotEqual(
            CryptoUtils.DeriveKey("pw", CryptoUtils.GenerateSalt(), iterations: 1_000),
            CryptoUtils.DeriveKey("pw", CryptoUtils.GenerateSalt(), iterations: 1_000));
    }

    [Fact]
    public void DeriveKey_produces_a_256_bit_key()
    {
        Assert.Equal(32, NewKey().Length);
    }

    [Fact]
    public void GenerateSalt_is_32_random_bytes()
    {
        var a = CryptoUtils.GenerateSalt();
        var b = CryptoUtils.GenerateSalt();

        Assert.Equal(32, Convert.FromBase64String(a).Length);
        Assert.NotEqual(a, b);
    }
}
