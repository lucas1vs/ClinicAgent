using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Security;

// Gera códigos de 6 dígitos e guarda só o HMAC deles (mesma ideia do CentralIT).
public class VerificationCodeService : IVerificationCodeService
{
    private const string PayloadPrefix = "ClinicAgent:EmailVerification:";

    private readonly byte[] _secretKey;

    public VerificationCodeService(string secretKey)
    {
        if (string.IsNullOrWhiteSpace(secretKey))
            throw new ArgumentException("A chave secreta é obrigatória.", nameof(secretKey));

        _secretKey = Encoding.UTF8.GetBytes(secretKey);

        if (_secretKey.Length < 32)
            throw new ArgumentException(
                "A chave secreta deve possuir pelo menos 32 bytes.", nameof(secretKey));
    }

    public string GenerateCode()
    {
        var number = RandomNumberGenerator.GetInt32(0, 1_000_000);

        return number.ToString("D6", CultureInfo.InvariantCulture);
    }

    public string HashCode(string code)
    {
        if (!IsValidCode(code))
            throw new ArgumentException("O código deve possuir exatamente 6 dígitos.", nameof(code));

        return Convert.ToBase64String(ComputeHash(code));
    }

    public bool VerifyCode(string code, string codeHash)
    {
        if (!IsValidCode(code) || string.IsNullOrWhiteSpace(codeHash))
            return false;

        try
        {
            var expectedHash = Convert.FromBase64String(codeHash);

            return CryptographicOperations.FixedTimeEquals(ComputeHash(code), expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private byte[] ComputeHash(string code) =>
        HMACSHA256.HashData(_secretKey, Encoding.UTF8.GetBytes(PayloadPrefix + code));

    private static bool IsValidCode(string code) =>
        !string.IsNullOrEmpty(code) && code.Length == 6 && code.All(char.IsAsciiDigit);
}
