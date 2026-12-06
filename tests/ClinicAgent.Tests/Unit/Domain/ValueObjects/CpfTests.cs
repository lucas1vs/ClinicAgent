using ClinicAgent.Domain.ValueObjects;

namespace ClinicAgent.Tests.Unit.Domain.ValueObjects;

public class CpfTests
{
    [Theory]
    [InlineData("529.982.247-25", "52998224725")]
    [InlineData("52998224725", "52998224725")]
    [InlineData(" 111.444.777-35 ", "11144477735")]
    public void Normalize_WithValidCpf_ShouldReturnDigits(string input, string expected)
    {
        Assert.Equal(expected, Cpf.Normalize(input));
    }

    [Theory]
    [InlineData("529.982.247-24")]
    [InlineData("111.111.111-11")]
    [InlineData("1234567890")]
    [InlineData("")]
    public void Normalize_WithInvalidCpf_ShouldThrowArgumentException(string input)
    {
        Assert.Throws<ArgumentException>(() => Cpf.Normalize(input));
    }
}
