
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

public class Appointment
{
    public Guid AppointmentId { get; private set; }

    public Guid PatientId { get; private set; }
    public Guid ContactId { get; private set; }
    public Guid ProfessionalId { get; private set; }
    public Guid ServiceId { get; private set; }

    public DateTime StartAt { get; private set; }
    public DateTime EndAt { get; private set; }

    public AppointmentStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }

    // Chave de idempotência da operação que criou a consulta (ex.: pedido do assistente). Única quando existe:
    // a mesma operação não cria duas consultas, e dá para verificar depois se ela foi concluída.
    public string? IdempotencyKey { get; private set; }

    // Até quando o horário fica reservado aguardando a confirmação do paciente.
    public DateTime HoldExpiresAt { get; private set; }

    public CancellationSource? CancelledBy { get; private set; }
    public DateTime? CancelledAt { get; private set; }

    public DateTime? ReminderSentAt { get; private set; }
    public bool ReminderUnanswered { get; private set; }

    // Quando o paciente confirmou presença pelo lembrete.
    public DateTime? ReminderAnsweredAt { get; private set; }

    public string? GoogleCalendarId { get; private set; }
    public string? GoogleEventId { get; private set; }

    public Patient Patient { get; private set; } = null!;
    public Contact Contact { get; private set; } = null!;
    public Professional Professional { get; private set; } = null!;
    public Service Service { get; private set; } = null!;

    public Appointment? RescheduledFromAppointment { get; private set; }
    public Appointment? RescheduledToAppointment { get; private set; }

    // A nova consulta referencia a consulta anterior.
    public Guid? RescheduledFromAppointmentId { get; private set; }

    // Construtor utilizado pelo Entity Framework Core
    private Appointment()
    {
    }

    public static readonly TimeSpan HoldDuration = TimeSpan.FromMinutes(30);

    public bool IsActive =>
        Status == AppointmentStatus.Pending || Status == AppointmentStatus.Confirmed;

    public Appointment(
        Guid patientId,
        Guid contactId,
        Guid professionalId,
        Guid serviceId,
        DateTime startAt,
        DateTime endAt,
        DateTime? createdAtUtc = null)
    {
        if (patientId == Guid.Empty)
            throw new ArgumentException("O paciente é obrigatório.");

        if (contactId == Guid.Empty)
            throw new ArgumentException("O contato é obrigatório.");

        if (professionalId == Guid.Empty)
            throw new ArgumentException("O profissional é obrigatório.");

        if (serviceId == Guid.Empty)
            throw new ArgumentException("O serviço é obrigatório.");

        if (startAt.Kind != DateTimeKind.Utc || endAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("As datas da consulta devem estar em UTC.");

        if (endAt <= startAt)
            throw new ArgumentException("O horário final deve ser posterior ao inicial.");

        AppointmentId = Guid.NewGuid();

        PatientId = patientId;
        ContactId = contactId;
        ProfessionalId = professionalId;
        ServiceId = serviceId;

        StartAt = startAt;
        EndAt = endAt;

        Status = AppointmentStatus.Pending;
        CreatedAt = createdAtUtc ?? DateTime.UtcNow;
        HoldExpiresAt = CreatedAt.Add(HoldDuration);
    }

    public const int IdempotencyKeyLength = 64;

    public void SetIdempotencyKey(string idempotencyKey)
    {
        if (idempotencyKey is not { Length: IdempotencyKeyLength })
            throw new ArgumentException($"A chave de idempotência deve ter {IdempotencyKeyLength} caracteres.");

        if (IdempotencyKey is not null)
            throw new InvalidOperationException("A consulta já tem chave de idempotência.");

        IdempotencyKey = idempotencyKey;
    }

    public void Confirm()
    {
        if (Status != AppointmentStatus.Pending)
            throw new InvalidOperationException(
                "Não é possível confirmar uma consulta que não esteja pendente.");

        Status = AppointmentStatus.Confirmed;
    }

    public void Cancel(CancellationSource cancelledBy)
    {
        if (Status != AppointmentStatus.Pending &&
            Status != AppointmentStatus.Confirmed)
            throw new InvalidOperationException(
                "Não é possível cancelar uma consulta neste estado.");

        Status = AppointmentStatus.Cancelled;
        CancelledBy = cancelledBy;
        CancelledAt = DateTime.UtcNow;
    }

    public void MarkAsRescheduled()
    {
        if (Status != AppointmentStatus.Pending &&
            Status != AppointmentStatus.Confirmed)
            throw new InvalidOperationException(
                "Não é possível remarcar uma consulta neste estado.");

        Status = AppointmentStatus.Rescheduled;
    }

    public void MarkAsExpired()
    {
        if (Status != AppointmentStatus.Pending)
            throw new InvalidOperationException(
                "Não é possível expirar uma consulta que não esteja pendente.");

        Status = AppointmentStatus.Expired;
    }

    public void MarkAsFailed()
    {
        if (Status != AppointmentStatus.Pending)
            throw new InvalidOperationException(
                "Não é possível marcar como falha uma consulta que não esteja pendente.");

        Status = AppointmentStatus.Failed;
    }

    // Liga esta consulta (nova) à consulta que ela substitui.
    public void SetRescheduledFrom(Appointment previous)
    {
        ArgumentNullException.ThrowIfNull(previous);

        if (previous.PatientId != PatientId)
            throw new InvalidOperationException(
                "A remarcação deve ser para o mesmo paciente.");

        RescheduledFromAppointmentId = previous.AppointmentId;
        RescheduledFromAppointment = previous;
    }

    public void MarkReminderSent() => MarkReminderSent(DateTime.UtcNow);

    public void MarkReminderSent(DateTime utcNow)
    {
        if (Status != AppointmentStatus.Confirmed)
            throw new InvalidOperationException(
                "Só é possível enviar lembrete de uma consulta confirmada.");

        ReminderSentAt = utcNow;
    }

    // O paciente confirmou que vai comparecer.
    public void AnswerReminder(DateTime utcNow)
    {
        if (Status != AppointmentStatus.Confirmed)
            throw new InvalidOperationException("Esta consulta não está confirmada.");

        if (ReminderSentAt is null)
            throw new InvalidOperationException("Nenhum lembrete foi enviado.");

        ReminderAnsweredAt ??= utcNow;
        ReminderUnanswered = false;
    }

    public void MarkReminderUnanswered()
    {
        if (ReminderSentAt is null)
            throw new InvalidOperationException("Nenhum lembrete foi enviado.");

        if (ReminderAnsweredAt is not null)
            throw new InvalidOperationException("O paciente já respondeu ao lembrete.");

        ReminderUnanswered = true;
    }

    public void SetGoogleEvent(string googleCalendarId, string googleEventId)
    {
        if (string.IsNullOrWhiteSpace(googleCalendarId) || string.IsNullOrWhiteSpace(googleEventId))
            throw new ArgumentException("A agenda e o evento do Google são obrigatórios.");

        GoogleCalendarId = googleCalendarId;
        GoogleEventId = googleEventId;
    }

    public void ClearGoogleEvent()
    {
        GoogleCalendarId = null;
        GoogleEventId = null;
    }
}
