namespace ClinicAgent.Domain.Entities;

public class Patient
{
    public Guid PatientId { get; private set; }

    // Clínica dona do cadastro. A mesma pessoa em duas clínicas tem dois cadastros independentes.
    // Só fica nula em cadastros antigos que a migration não conseguiu ligar a uma clínica.
    public Guid? ClinicId { get; private set; }

    // ALTERADO: nome dividido em duas propriedades
    public string FirstName { get; private set; }
    public string LastName { get; private set; }

    // ALTERADO: substitui o CPF puro por HMAC
    public string CpfHmac { get; private set; }

    // NOVO: armazena o CPF de forma criptografada e reversível
    public string CpfEncrypted { get; private set; }

    public string? Email { get; private set; }

    public DateTime? EmailVerifiedAt { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    // LEGADO, só leitura: data marcada pela equipe no modelo antigo, sem versão do aviso, canal, evidência nem
    // quem aceitou. Não comprova nada e nunca conta como aceite válido (ver PrivacyAcceptance).
    public DateTime? LegacyPrivacyAcceptedAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public bool IsActive { get; private set; }

    public ICollection<PatientContactAuthorization> ContactAuthorizations { get; private set; }
    = new List<PatientContactAuthorization>();

    public ICollection<Appointment> Appointments { get; private set; }
        = new List<Appointment>();

    public const int AdultAge = 18;

    public bool IsEmailVerified => EmailVerifiedAt.HasValue;

    // Construtor utilizado pelo Entity Framework Core
    private Patient()
    {
        FirstName = null!;
        LastName = null!;
        CpfHmac = null!;
        CpfEncrypted = null!;
    }

    // Construtor utilizado na criação de um paciente
    public Patient(
        string firstName,
        string lastName,
        string cpfHmac,
        string cpfEncrypted)
    {
        if (string.IsNullOrWhiteSpace(firstName))
            throw new ArgumentException("O primeiro nome é obrigatório.");

        if (string.IsNullOrWhiteSpace(lastName))
            throw new ArgumentException("O sobrenome é obrigatório.");

        if (string.IsNullOrWhiteSpace(cpfHmac))
            throw new ArgumentException("O HMAC do CPF é obrigatório.");

        if (string.IsNullOrWhiteSpace(cpfEncrypted))
            throw new ArgumentException("O CPF criptografado é obrigatório.");

        PatientId = Guid.NewGuid();
        FirstName = firstName;
        LastName = lastName;
        CpfHmac = cpfHmac;
        CpfEncrypted = cpfEncrypted;
        CreatedAt = DateTime.UtcNow;
        IsActive = true;
    }

    // O cadastro não muda de clínica depois de atribuído.
    public void AssignToClinic(Guid clinicId)
    {
        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        if (ClinicId is not null && ClinicId != clinicId)
            throw new InvalidOperationException("O paciente já pertence a uma clínica.");

        ClinicId = clinicId;
    }

    public void SetEmail(string? email)
    {
        var normalized = string.IsNullOrWhiteSpace(email)
            ? null
            : email.Trim().ToLowerInvariant();

        if (normalized == Email)
            return;

        // Trocar o e-mail exige uma nova verificação.
        Email = normalized;
        EmailVerifiedAt = null;
    }

    public void MarkEmailAsVerified()
    {
        if (Email is null)
            throw new InvalidOperationException("O paciente não possui e-mail cadastrado.");

        EmailVerifiedAt = DateTime.UtcNow;
    }

    public void SetBirthDate(DateOnly birthDate, DateOnly today)
    {
        if (birthDate > today)
            throw new ArgumentException("A data de nascimento não pode ser no futuro.");

        BirthDate = birthDate;
    }

    public bool IsMinor(DateOnly today)
    {
        if (BirthDate is null)
            return false;

        var age = today.Year - BirthDate.Value.Year;

        if (BirthDate.Value > today.AddYears(-age))
            age--;

        return age < AdultAge;
    }
}
