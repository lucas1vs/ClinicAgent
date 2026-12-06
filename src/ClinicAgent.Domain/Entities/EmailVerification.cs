namespace ClinicAgent.Domain.Entities;

// Código OTP enviado por e-mail para confirmar o cadastro do paciente.
public class EmailVerification
{
    public const int MaxFailedAttempts = 5;
    public const int MaxResends = 5;
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ResendInterval = TimeSpan.FromSeconds(60);

    public Guid EmailVerificationId { get; private set; }

    public Guid PatientId { get; private set; }

    public string Email { get; private set; } = null!;

    public string CodeHash { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    public DateTime LastCodeSentAt { get; private set; }

    public int ResendCount { get; private set; }

    public int FailedAttempts { get; private set; }

    public DateTime? VerifiedAt { get; private set; }

    public bool IsVerified => VerifiedAt.HasValue;

    public Patient Patient { get; private set; } = null!;

    // Construtor utilizado pelo Entity Framework Core
    private EmailVerification()
    {
    }

    public EmailVerification(Guid patientId, string email, string codeHash, DateTime utcNow)
    {
        if (patientId == Guid.Empty)
            throw new ArgumentException("O paciente é obrigatório.");

        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("O e-mail é obrigatório.");

        if (string.IsNullOrWhiteSpace(codeHash))
            throw new ArgumentException("O hash do código é obrigatório.");

        EmailVerificationId = Guid.NewGuid();
        PatientId = patientId;
        Email = email.Trim().ToLowerInvariant();
        CodeHash = codeHash;
        CreatedAt = utcNow;
        LastCodeSentAt = utcNow;
        ExpiresAt = utcNow.Add(CodeLifetime);
    }

    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAt;

    public bool CanAttemptVerification(DateTime utcNow) =>
        !IsVerified && !IsExpired(utcNow) && FailedAttempts < MaxFailedAttempts;

    public TimeSpan GetResendCooldown(DateTime utcNow)
    {
        var remaining = LastCodeSentAt + ResendInterval - utcNow;

        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    public void RegisterFailedAttempt()
    {
        if (IsVerified)
            throw new InvalidOperationException("Esta verificação já foi concluída.");

        if (FailedAttempts >= MaxFailedAttempts)
            throw new InvalidOperationException("O limite de tentativas foi atingido.");

        FailedAttempts++;
    }

    public void MarkAsVerified(DateTime utcNow)
    {
        if (!CanAttemptVerification(utcNow))
            throw new InvalidOperationException(
                "Esta verificação expirou, já foi concluída ou atingiu o limite de tentativas.");

        VerifiedAt = utcNow;
    }

    public void Renew(string codeHash, DateTime utcNow)
    {
        if (IsVerified)
            throw new InvalidOperationException("Esta verificação já foi concluída.");

        if (ResendCount >= MaxResends)
            throw new InvalidOperationException("O limite de reenvios de código foi atingido.");

        if (GetResendCooldown(utcNow) > TimeSpan.Zero)
            throw new InvalidOperationException("Aguarde um minuto antes de pedir um novo código.");

        if (string.IsNullOrWhiteSpace(codeHash))
            throw new ArgumentException("O hash do código é obrigatório.");

        CodeHash = codeHash;
        LastCodeSentAt = utcNow;
        ExpiresAt = utcNow.Add(CodeLifetime);
        FailedAttempts = 0;
        ResendCount++;
    }
}
