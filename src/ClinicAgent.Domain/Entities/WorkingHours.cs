namespace ClinicAgent.Domain.Entities;

// Uma faixa de atendimento do profissional em um dia da semana.
// O intervalo de almoço aparece como duas faixas no mesmo dia (ex.: 08:00-12:00 e 13:00-18:00).
// Os horários estão no fuso da clínica.
public class WorkingHours
{
    public Guid WorkingHoursId { get; private set; }

    public Guid ProfessionalId { get; private set; }

    public DayOfWeek DayOfWeek { get; private set; }

    public TimeOnly StartTime { get; private set; }

    public TimeOnly EndTime { get; private set; }

    public Professional Professional { get; private set; } = null!;

    // Construtor utilizado pelo Entity Framework Core
    private WorkingHours()
    {
    }

    public WorkingHours(
        Guid professionalId,
        DayOfWeek dayOfWeek,
        TimeOnly startTime,
        TimeOnly endTime)
    {
        if (professionalId == Guid.Empty)
            throw new ArgumentException("O profissional é obrigatório.");

        if (!Enum.IsDefined(dayOfWeek))
            throw new ArgumentException("O dia da semana é inválido.");

        if (endTime <= startTime)
            throw new ArgumentException("O horário final deve ser posterior ao inicial.");

        WorkingHoursId = Guid.NewGuid();
        ProfessionalId = professionalId;
        DayOfWeek = dayOfWeek;
        StartTime = startTime;
        EndTime = endTime;
    }

    public bool Overlaps(DayOfWeek dayOfWeek, TimeOnly startTime, TimeOnly endTime) =>
        DayOfWeek == dayOfWeek && startTime < EndTime && StartTime < endTime;
}
