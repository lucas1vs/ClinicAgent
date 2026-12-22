namespace ClinicAgent.Domain.Entities;

// Sessão de um usuário numa clínica, criada no login. Todos os refresh tokens de uma sessão formam uma
// cadeia: a renovação troca o token, mas não estende o prazo da sessão.
public class UserSession
{
    public Guid UserSessionId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid ClinicId { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    public DateTime? RevokedAt { get; private set; }

    public ICollection<RefreshToken> RefreshTokens { get; private set; } = new List<RefreshToken>();

    // Construtor utilizado pelo Entity Framework Core
    private UserSession()
    {
    }

    public UserSession(Guid userId, Guid clinicId, DateTime nowUtc, TimeSpan lifetime)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("O usuário é obrigatório.");

        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        if (lifetime <= TimeSpan.Zero)
            throw new ArgumentException("A duração da sessão deve ser positiva.");

        UserSessionId = Guid.NewGuid();
        UserId = userId;
        ClinicId = clinicId;
        CreatedAt = nowUtc;
        ExpiresAt = nowUtc.Add(lifetime);
    }

    public bool IsActive(DateTime nowUtc) => RevokedAt is null && nowUtc < ExpiresAt;

    public void Revoke(DateTime nowUtc) => RevokedAt ??= nowUtc;
}

// Um elo da cadeia. Só o hash é guardado; o token em si só existe na resposta enviada ao cliente.
public class RefreshToken
{
    public const int HashLength = 64;

    public Guid RefreshTokenId { get; private set; }

    public Guid UserSessionId { get; private set; }

    public string TokenHash { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }

    // Preenchido quando o token é trocado. Apresentar um token já trocado é sinal de roubo.
    public DateTime? UsedAt { get; private set; }

    public UserSession Session { get; private set; } = null!;

    // Construtor utilizado pelo Entity Framework Core
    private RefreshToken()
    {
    }

    public RefreshToken(Guid userSessionId, string tokenHash, DateTime nowUtc)
    {
        if (userSessionId == Guid.Empty)
            throw new ArgumentException("A sessão é obrigatória.");

        if (string.IsNullOrWhiteSpace(tokenHash))
            throw new ArgumentException("O hash do token é obrigatório.");

        RefreshTokenId = Guid.NewGuid();
        UserSessionId = userSessionId;
        TokenHash = tokenHash;
        CreatedAt = nowUtc;
    }

    public void MarkUsed(DateTime nowUtc)
    {
        if (UsedAt is not null)
            throw new InvalidOperationException("Este token já foi usado.");

        UsedAt = nowUtc;
    }
}
