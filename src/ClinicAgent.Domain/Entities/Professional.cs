
namespace ClinicAgent.Domain.Entities;

public class Professional
{
    public Guid ProfessionalId { get; private set; }

    public Guid ClinicId { get; private set; }

    public string FirstName { get; private set; }
    public string LastName { get; private set; }
    public string Specialty { get; private set; }
    public string Email { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public bool IsActive { get; private set; }

    // Agenda do Google usada como fonte da verdade para os horários ocupados.
    public string? GoogleCalendarId { get; private set; }

    public Clinic Clinic { get; private set; } = null!;

    public ICollection<WorkingHours> WorkingHours { get; private set; }
        = new List<WorkingHours>();

    public ICollection<ScheduleBlock> ScheduleBlocks { get; private set; }
        = new List<ScheduleBlock>();

    public ICollection<Appointment> Appointments { get; private set; }
        = new List<Appointment>();

    // Construtor utilizado pelo Entity Framework Core
    private Professional()
    {
        FirstName = null!;
        LastName = null!;
        Specialty = null!;
        Email = null!;
    }

    public Professional(
        Guid clinicId,
        string firstName,
        string lastName,
        string specialty,
        string email)
    {
        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        if (string.IsNullOrWhiteSpace(firstName))
            throw new ArgumentException("O primeiro nome é obrigatório.");

        if (string.IsNullOrWhiteSpace(lastName))
            throw new ArgumentException("O sobrenome é obrigatório.");

        if (string.IsNullOrWhiteSpace(specialty))
            throw new ArgumentException("A especialidade é obrigatória.");

        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("O e-mail é obrigatório.");

        ProfessionalId = Guid.NewGuid();
        ClinicId = clinicId;

        FirstName = firstName;
        LastName = lastName;
        Specialty = specialty;
        Email = email.Trim();

        CreatedAt = DateTime.UtcNow;
        IsActive = true;
    }

    public void SetGoogleCalendarId(string? googleCalendarId)
    {
        GoogleCalendarId = string.IsNullOrWhiteSpace(googleCalendarId)
            ? null
            : googleCalendarId.Trim();
    }

    public WorkingHours AddWorkingHours(
        DayOfWeek dayOfWeek,
        TimeOnly startTime,
        TimeOnly endTime)
    {
        if (WorkingHours.Any(w => w.Overlaps(dayOfWeek, startTime, endTime)))
            throw new InvalidOperationException(
                "A faixa de horário se sobrepõe a outra faixa do mesmo dia.");

        var workingHours = new WorkingHours(ProfessionalId, dayOfWeek, startTime, endTime);

        WorkingHours.Add(workingHours);

        return workingHours;
    }

    public void RemoveWorkingHours(Guid workingHoursId)
    {
        var workingHours = WorkingHours.SingleOrDefault(w => w.WorkingHoursId == workingHoursId)
            ?? throw new KeyNotFoundException("Faixa de horário não encontrada.");

        WorkingHours.Remove(workingHours);
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
