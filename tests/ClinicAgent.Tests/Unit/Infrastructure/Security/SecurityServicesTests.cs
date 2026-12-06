using System.Security.Cryptography;
using ClinicAgent.Infrastructure.Services.Security;

namespace ClinicAgent.Tests.Unit.Infrastructure.Security;

public class SecurityServicesTests
{
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public void VerificationCode_ShouldHaveSixDigitsAndVerifyAgainstHash()
    {
        var service = new VerificationCodeService(new string('k', 32));

        var code = service.GenerateCode();
        var hash = service.HashCode(code);

        Assert.Matches("^[0-9]{6}$", code);
        Assert.DoesNotContain(code, hash);
        Assert.True(service.VerifyCode(code, hash));
        Assert.False(service.VerifyCode(code == "000000" ? "000001" : "000000", hash));
        Assert.False(service.VerifyCode("abc", hash));
    }

    [Fact]
    public void VerificationCode_WithShortSecret_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new VerificationCodeService("curta"));
    }

    [Fact]
    public void CpfProtector_ShouldEncryptAndDecrypt()
    {
        var protector = new CpfProtector(NewKey(), NewKey());

        var encrypted = protector.Encrypt("52998224725");

        Assert.DoesNotContain("52998224725", encrypted);
        Assert.NotEqual(encrypted, protector.Encrypt("52998224725"));
        Assert.Equal("52998224725", protector.Decrypt(encrypted));
    }

    [Fact]
    public void CpfProtector_Hmac_ShouldBeStableAndDependOnKey()
    {
        var key = NewKey();
        var protector = new CpfProtector(key, NewKey());

        Assert.Equal(protector.ComputeHmac("52998224725"), new CpfProtector(key, NewKey()).ComputeHmac("52998224725"));
        Assert.NotEqual(protector.ComputeHmac("52998224725"), new CpfProtector(NewKey(), NewKey()).ComputeHmac("52998224725"));
        Assert.Equal(64, protector.ComputeHmac("52998224725").Length);
    }

    [Fact]
    public void CpfProtector_WithWrongKeySize_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new CpfProtector(NewKey(), Convert.ToBase64String(new byte[16])));
    }
}
