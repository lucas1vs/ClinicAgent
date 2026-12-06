using System.Security.Cryptography;
using ClinicAgent.Infrastructure.Services.Security;

namespace ClinicAgent.Tests.Unit.Infrastructure.Security;

public class AesGcmSecretProtectorTests
{
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)3, 32).ToArray());

    [Fact]
    public void Protect_ShouldRoundTripWithoutKeepingPlainText()
    {
        var protector = new AesGcmSecretProtector(Key);

        var encrypted = protector.Protect("1//refresh-token-da-clinica");

        Assert.DoesNotContain("refresh", encrypted);
        Assert.NotEqual(encrypted, protector.Protect("1//refresh-token-da-clinica"));
        Assert.Equal("1//refresh-token-da-clinica", protector.Unprotect(encrypted));
    }

    [Fact]
    public void Unprotect_WithOtherKey_ShouldFail()
    {
        var encrypted = new AesGcmSecretProtector(Key).Protect("segredo");
        var other = new AesGcmSecretProtector(Convert.ToBase64String(new byte[32]));

        Assert.ThrowsAny<CryptographicException>(() => other.Unprotect(encrypted));
    }

    [Fact]
    public void Unprotect_Tampered_ShouldFail()
    {
        var protector = new AesGcmSecretProtector(Key);
        var data = Convert.FromBase64String(protector.Protect("segredo"));
        data[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(Convert.ToBase64String(data)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nao-e-base64")]
    [InlineData("AAAA")]
    public void InvalidKey_ShouldThrow(string key)
    {
        Assert.Throws<ArgumentException>(() => new AesGcmSecretProtector(key));
    }
}
