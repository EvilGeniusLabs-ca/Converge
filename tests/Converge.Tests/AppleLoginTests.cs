using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using MarcusW.VncClient.Protocol.Implementation.SecurityTypes;

namespace Converge.Tests;

// Apple's login (security type 30): the server's side of the exchange, worked out
// here, must reach the same key and read back the name and password
public class AppleLoginTests
{
    // The 1024-bit prime from RFC 2409 (Oakley group 2), generator 2 - the size
    // macOS uses
    private static readonly byte[] Prime = Convert.FromHexString(
        "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DD" +
        "EF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED" +
        "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE65381FFFFFFFFFFFFFFFF");

    [Fact]
    public void The_server_reads_back_the_name_and_password()
    {
        var (serverPrivate, serverPublic) = ServerKeys();
        var (clientPublic, credentials) = AppleLoginSecurityType.Answer(2, Prime, serverPublic, "richard", "pässword 1");

        var block = Decrypt(serverPrivate, clientPublic, credentials);
        Assert.Equal("richard", Field(block, 0));
        Assert.Equal("pässword 1", Field(block, 64));
    }

    [Fact]
    public void Public_value_and_credentials_have_the_expected_sizes()
    {
        var (_, serverPublic) = ServerKeys();
        var (clientPublic, credentials) = AppleLoginSecurityType.Answer(2, Prime, serverPublic, "u", "p");
        Assert.Equal(Prime.Length, clientPublic.Length);
        Assert.Equal(128, credentials.Length);
    }

    [Fact]
    public void A_long_name_is_cut_to_fit_its_field()
    {
        var (serverPrivate, serverPublic) = ServerKeys();
        var name = new string('n', 100);
        var (clientPublic, credentials) = AppleLoginSecurityType.Answer(2, Prime, serverPublic, name, "p");
        Assert.Equal(new string('n', 63), Field(Decrypt(serverPrivate, clientPublic, credentials), 0));
    }

    private static (BigInteger Private, byte[] Public) ServerKeys()
    {
        var p = new BigInteger(Prime, isUnsigned: true, isBigEndian: true);
        var x = new BigInteger(RandomNumberGenerator.GetBytes(64), isUnsigned: true, isBigEndian: true);
        return (x, Fixed(BigInteger.ModPow(2, x, p)));
    }

    private static byte[] Decrypt(BigInteger serverPrivate, byte[] clientPublic, byte[] credentials)
    {
        var p = new BigInteger(Prime, isUnsigned: true, isBigEndian: true);
        var secret = Fixed(BigInteger.ModPow(new BigInteger(clientPublic, isUnsigned: true, isBigEndian: true), serverPrivate, p));
        using var aes = Aes.Create();
        aes.Key = MD5.HashData(secret);
        return aes.DecryptEcb(credentials, PaddingMode.None);
    }

    private static byte[] Fixed(BigInteger value)
    {
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        var result = new byte[Prime.Length];
        bytes.CopyTo(result, Prime.Length - bytes.Length);
        return result;
    }

    private static string Field(byte[] block, int offset)
    {
        var field = block.AsSpan(offset, 64);
        return Encoding.UTF8.GetString(field[..field.IndexOf((byte)0)]);
    }
}
