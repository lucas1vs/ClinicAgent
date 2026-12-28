namespace ClinicAgent.Application.Assistant;

// Resposta padrão das ferramentas. Regra de negócio violada vira Success = false com a
// mensagem do caso de uso, para o LLM explicar ao paciente em vez de receber uma exceção.
public sealed record ToolResult<T>(bool Success, T? Data, string? Error)
{
    public static ToolResult<T> Ok(T data) => new(true, data, null);

    public static ToolResult<T> Fail(string error) => new(false, default, error);
}

public sealed record ServiceInfo(Guid ServiceId, string Name, int DurationMinutes, decimal Price);

public sealed record ProfessionalInfo(Guid ProfessionalId, string Name, string Specialty);

// Name: o mínimo que diferencia o paciente (PatientNames), nunca o nome completo.
public sealed record PatientInfo(Guid PatientId, string Name);

// Horários sempre no fuso da clínica, no formato yyyy-MM-ddTHH:mm.
public sealed record SlotInfo(string Start, string End);

public sealed record AppointmentInfo(Guid AppointmentId, string Status, string Start, string End);

// Outcome: "Aceite" ou "Recusa".
public sealed record PrivacyManifestationInfo(string Outcome);

public sealed record MyAppointmentInfo(
    Guid AppointmentId,
    string Status,
    string Start,
    string End,
    Guid PatientId,
    string PatientName,
    string ServiceName,
    string ProfessionalName);
