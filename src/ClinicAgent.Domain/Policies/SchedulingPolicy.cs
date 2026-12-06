namespace ClinicAgent.Domain.Policies;

// Regras de agenda definidas em docs/regras-de-negocio.md.
public static class SchedulingPolicy
{
    // Antecedência mínima para marcar (e para o novo horário de uma remarcação).
    public static readonly TimeSpan MinimumBookingNotice = TimeSpan.FromHours(5);

    // Até quantos dias à frente o paciente pode marcar.
    public static readonly TimeSpan MaximumBookingAdvance = TimeSpan.FromDays(30);

    // O paciente pode cancelar ou remarcar até esse tempo antes do início.
    public static readonly TimeSpan PatientChangeDeadline = TimeSpan.FromHours(4);

    // Remarcações permitidas por paciente por dia (no fuso da clínica).
    public const int MaxReschedulesPerPatientPerDay = 2;

    // Intervalo entre os horários oferecidos.
    public static readonly TimeSpan SlotInterval = TimeSpan.FromMinutes(30);

    // Intervalo livre obrigatório antes e depois de cada consulta (e de cada evento do Google Agenda).
    public static readonly TimeSpan AppointmentGap = TimeSpan.FromMinutes(10);

    // Quando o lembrete é enviado.
    public static readonly TimeSpan ReminderLeadTime = TimeSpan.FromHours(24);
}
