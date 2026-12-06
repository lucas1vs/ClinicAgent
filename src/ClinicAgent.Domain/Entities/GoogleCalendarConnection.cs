namespace ClinicAgent.Domain.Entities;

// Acesso ao Google Agenda autorizado pela própria clínica (login Google do profissional).
// O refresh token fica criptografado; nunca é gravado em texto.
public class GoogleCalendarConnection
{
    public Guid GoogleCalendarConnectionId { get; private set; }

    public Guid ProfessionalId { get; private set; }

    public string GoogleAccountEmail { get; private set; } = null!;

    public string RefreshTokenEncrypted { get; private set; } = null!;

    public DateTime ConnectedAt { get; private set; }

    public Professional Professional { get; private set; } = null!;

    // Construtor utilizado pelo Entity Framework Core
    private GoogleCalendarConnection()
    {
    }

    public GoogleCalendarConnection(
        Guid professionalId,
        string googleAccountEmail,
        string refreshTokenEncrypted,
        DateTime connectedAtUtc)
    {
        if (professionalId == Guid.Empty)
            throw new ArgumentException("O profissional é obrigatório.");

        GoogleCalendarConnectionId = Guid.NewGuid();
        ProfessionalId = professionalId;
        Update(googleAccountEmail, refreshTokenEncrypted, connectedAtUtc);
    }

    // Reconectar (outra conta ou novo consentimento) substitui o acesso anterior.
    public void Update(string googleAccountEmail, string refreshTokenEncrypted, DateTime connectedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(googleAccountEmail))
            throw new ArgumentException("O e-mail da conta Google é obrigatório.");

        if (string.IsNullOrWhiteSpace(refreshTokenEncrypted))
            throw new ArgumentException("O token de acesso é obrigatório.");

        GoogleAccountEmail = googleAccountEmail.Trim().ToLowerInvariant();
        RefreshTokenEncrypted = refreshTokenEncrypted;
        ConnectedAt = connectedAtUtc;
    }
}
