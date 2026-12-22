using System.Security.Cryptography;
using System.Text;
using ClinicAgent.Application.Abstractions.Security;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ClinicAgent.Infrastructure.Identity;

// Nomes das claims do token de acesso.
public static class ClinicClaims
{
    public const string UserId = JwtRegisteredClaimNames.Sub;
    public const string Name = JwtRegisteredClaimNames.Name;
    public const string SessionId = JwtRegisteredClaimNames.Sid;
    public const string ClinicId = "clinic_id";
    public const string Role = "role";
}

public sealed class JwtAccessTokenIssuer : IAccessTokenIssuer
{
    private readonly JwtOptions _options;
    private readonly TimeProvider _timeProvider;

    public JwtAccessTokenIssuer(JwtOptions options, TimeProvider timeProvider)
    {
        _options = options;
        _timeProvider = timeProvider;
    }

    public AccessToken Issue(AccessTokenData data)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var expiresAt = now.AddMinutes(_options.AccessTokenMinutes);

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expiresAt,
            Claims = new Dictionary<string, object>
            {
                [ClinicClaims.UserId] = data.UserId.ToString(),
                [ClinicClaims.Name] = data.Name,
                [ClinicClaims.ClinicId] = data.ClinicId.ToString(),
                [ClinicClaims.Role] = data.Role.ToString(),
                [ClinicClaims.SessionId] = data.SessionId.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString()
            },
            SigningCredentials = new SigningCredentials(_options.GetSecurityKey(), SecurityAlgorithms.HmacSha256)
        });

        return new AccessToken(token, expiresAt);
    }
}

// 256 bits aleatórios. Com essa entropia um SHA-256 simples basta: não dá para adivinhar o token pelo hash.
public sealed class RefreshTokenGenerator : IRefreshTokenGenerator
{
    public string Generate() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
