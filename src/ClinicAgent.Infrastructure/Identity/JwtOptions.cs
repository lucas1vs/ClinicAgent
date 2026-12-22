using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ClinicAgent.Infrastructure.Identity;

// Seção "Jwt". A chave vem de user-secrets ou variável de ambiente, nunca do repositório.
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinKeyBytes = 32;

    public string? SigningKey { get; set; }
    public string Issuer { get; set; } = "ClinicAgent";
    public string Audience { get; set; } = "ClinicAgent.API";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;

    // Chave aleatória que só existe enquanto a API está no ar. Usada só em Development.
    public void UseEphemeralKey() =>
        SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(MinKeyBytes));

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(SigningKey))
            throw new InvalidOperationException(
                "A configuração 'Jwt:SigningKey' não foi definida. Use user-secrets ou a variável Jwt__SigningKey (veja o README).");

        if (Encoding.UTF8.GetByteCount(SigningKey) < MinKeyBytes)
            throw new InvalidOperationException($"'Jwt:SigningKey' deve ter pelo menos {MinKeyBytes} bytes.");

        if (AccessTokenMinutes is < 1 or > 60)
            throw new InvalidOperationException("'Jwt:AccessTokenMinutes' deve estar entre 1 e 60.");

        if (RefreshTokenDays is < 1 or > 90)
            throw new InvalidOperationException("'Jwt:RefreshTokenDays' deve estar entre 1 e 90.");

        if (string.IsNullOrWhiteSpace(Issuer) || string.IsNullOrWhiteSpace(Audience))
            throw new InvalidOperationException("'Jwt:Issuer' e 'Jwt:Audience' são obrigatórios.");
    }

    public SymmetricSecurityKey GetSecurityKey() => new(Encoding.UTF8.GetBytes(SigningKey!));
}
