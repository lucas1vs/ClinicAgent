namespace ClinicAgent.Domain.Entities;

public class Clinic
{
    public const string DefaultTimeZoneId = "America/Sao_Paulo";

    public Guid ClinicId { get; private set; }

    public string Name { get; private set; } = null!;

    // Número de WhatsApp da clínica, no formato internacional (ex.: +5511999999999).
    public string PhoneNumber { get; private set; } = null!;

    public string Address { get; private set; } = null!;

    public string? PixKey { get; private set; }

    public string TimeZoneId { get; private set; } = null!;

    // Informações livres que a IA pode usar para responder (FAQ, preparo, regras da clínica).
    public string? Information { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public bool IsActive { get; private set; }

    public ICollection<Professional> Professionals { get; private set; }
        = new List<Professional>();

    public ICollection<Service> Services { get; private set; }
        = new List<Service>();

    // Construtor utilizado pelo Entity Framework Core
    private Clinic()
    {
    }

    public Clinic(
        string name,
        string phoneNumber,
        string address,
        string timeZoneId = DefaultTimeZoneId)
    {
        ClinicId = Guid.NewGuid();
        CreatedAt = DateTime.UtcNow;
        IsActive = true;

        UpdateDetails(name, phoneNumber, address, timeZoneId);
    }

    public void UpdateDetails(
        string name,
        string phoneNumber,
        string address,
        string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("O nome da clínica é obrigatório.");

        if (string.IsNullOrWhiteSpace(phoneNumber))
            throw new ArgumentException("O telefone da clínica é obrigatório.");

        if (string.IsNullOrWhiteSpace(address))
            throw new ArgumentException("O endereço da clínica é obrigatório.");

        if (string.IsNullOrWhiteSpace(timeZoneId))
            throw new ArgumentException("O fuso horário da clínica é obrigatório.");

        Name = name.Trim();
        PhoneNumber = phoneNumber.Trim();
        Address = address.Trim();
        TimeZoneId = timeZoneId.Trim();
    }

    public void SetPixKey(string? pixKey)
    {
        PixKey = string.IsNullOrWhiteSpace(pixKey) ? null : pixKey.Trim();
    }

    public void SetInformation(string? information)
    {
        Information = string.IsNullOrWhiteSpace(information) ? null : information.Trim();
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
