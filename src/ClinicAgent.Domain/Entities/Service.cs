namespace ClinicAgent.Domain.Entities;

public class Service
{
    public const int MaxDurationMinutes = 480;

    public Guid ServiceId { get; private set; }

    public Guid ClinicId { get; private set; }

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    public int DurationMinutes { get; private set; }

    public decimal Price { get; private set; }

    public bool IsActive { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public Clinic Clinic { get; private set; } = null!;

    public ICollection<Appointment> Appointments { get; private set; }
        = new List<Appointment>();

    public TimeSpan Duration => TimeSpan.FromMinutes(DurationMinutes);

    // Construtor utilizado pelo Entity Framework Core
    private Service()
    {
    }

    public Service(
        Guid clinicId,
        string name,
        int durationMinutes,
        decimal price,
        string? description = null)
    {
        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        ServiceId = Guid.NewGuid();
        ClinicId = clinicId;
        CreatedAt = DateTime.UtcNow;
        IsActive = true;

        Update(name, durationMinutes, price, description);
    }

    public void Update(
        string name,
        int durationMinutes,
        decimal price,
        string? description = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("O nome do serviço é obrigatório.");

        if (durationMinutes <= 0 || durationMinutes > MaxDurationMinutes)
            throw new ArgumentException(
                $"A duração do serviço deve estar entre 1 e {MaxDurationMinutes} minutos.");

        if (price < 0)
            throw new ArgumentException("O preço do serviço não pode ser negativo.");

        Name = name.Trim();
        DurationMinutes = durationMinutes;
        Price = price;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
