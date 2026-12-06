namespace ClinicAgent.Domain.Entities;

// Período em que o profissional não atende (imprevisto, folga, feriado).
public class ScheduleBlock
{
    public Guid ScheduleBlockId { get; private set; }

    public Guid ProfessionalId { get; private set; }

    public DateTime StartAt { get; private set; }

    public DateTime EndAt { get; private set; }

    public string Reason { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }

    public Professional Professional { get; private set; } = null!;

    // Construtor utilizado pelo Entity Framework Core
    private ScheduleBlock()
    {
    }

    public ScheduleBlock(
        Guid professionalId,
        DateTime startAt,
        DateTime endAt,
        string reason)
    {
        if (professionalId == Guid.Empty)
            throw new ArgumentException("O profissional é obrigatório.");

        if (startAt.Kind != DateTimeKind.Utc || endAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("As datas do bloqueio devem estar em UTC.");

        if (endAt <= startAt)
            throw new ArgumentException("O fim do bloqueio deve ser posterior ao início.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("O motivo do bloqueio é obrigatório.");

        ScheduleBlockId = Guid.NewGuid();
        ProfessionalId = professionalId;
        StartAt = startAt;
        EndAt = endAt;
        Reason = reason.Trim();
        CreatedAt = DateTime.UtcNow;
    }

    public bool Overlaps(DateTime startAt, DateTime endAt) =>
        startAt < EndAt && StartAt < endAt;
}
