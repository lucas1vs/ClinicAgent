using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Globalization;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Assistant;

// Ferramentas que o LLM pode chamar (tool calling). Cada método é fino: converte o horário
// local da clínica para UTC, chama o caso de uso que já existe e devolve um resultado simples.
// Quem valida e grava é sempre o caso de uso; a IA só escolhe a ferramenta e os parâmetros.
// Tudo o que estas ferramentas devolvem vai para o modelo: o nome do paciente sai daqui já reduzido (PatientNames).
// As descrições ([Description]) são o que o LLM lê para decidir qual ferramenta usar.
public sealed class SchedulingTools
{
    private const string DateTimeFormat = "yyyy-MM-ddTHH:mm";
    private const int MaxDaysPerSearch = 7;

    private readonly AssistantSession _session;
    private readonly IReadOnlyList<string> _patientMessages;
    private readonly IClinicRepository _clinicRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly GetAvailableSlotsUseCase _getAvailableSlots;
    private readonly BookAppointmentUseCase _book;
    private readonly ConfirmAppointmentUseCase _confirm;
    private readonly RescheduleAppointmentUseCase _reschedule;
    private readonly CancelAppointmentUseCase _cancel;
    private readonly TimeProvider _timeProvider;

    public SchedulingTools(
        AssistantSession session,
        IReadOnlyList<string> patientMessages,
        IClinicRepository clinicRepository,
        IServiceRepository serviceRepository,
        IProfessionalRepository professionalRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IAppointmentRepository appointmentRepository,
        GetAvailableSlotsUseCase getAvailableSlots,
        BookAppointmentUseCase book,
        ConfirmAppointmentUseCase confirm,
        RescheduleAppointmentUseCase reschedule,
        CancelAppointmentUseCase cancel,
        TimeProvider timeProvider)
    {
        _session = session;
        _patientMessages = patientMessages;
        _clinicRepository = clinicRepository;
        _serviceRepository = serviceRepository;
        _professionalRepository = professionalRepository;
        _authorizationRepository = authorizationRepository;
        _appointmentRepository = appointmentRepository;
        _getAvailableSlots = getAvailableSlots;
        _book = book;
        _confirm = confirm;
        _reschedule = reschedule;
        _cancel = cancel;
        _timeProvider = timeProvider;
    }

    [Description("Lista os serviços ativos da clínica, com duração em minutos e preço.")]
    public async Task<ToolResult<IReadOnlyList<ServiceInfo>>> ListarServicosAsync()
    {
        var services = await _serviceRepository.ListByClinicAsync(_session.ClinicId, onlyActive: true);

        return ToolResult<IReadOnlyList<ServiceInfo>>.Ok(services
            .Select(s => new ServiceInfo(s.ServiceId, s.Name, s.DurationMinutes, s.Price))
            .ToList());
    }

    [Description("Lista os profissionais ativos da clínica.")]
    public async Task<ToolResult<IReadOnlyList<ProfessionalInfo>>> ListarProfissionaisAsync()
    {
        var professionals = await _professionalRepository.ListByClinicAsync(_session.ClinicId);

        return ToolResult<IReadOnlyList<ProfessionalInfo>>.Ok(professionals
            .Where(p => p.IsActive)
            .Select(p => new ProfessionalInfo(p.ProfessionalId, $"{p.FirstName} {p.LastName}", p.Specialty))
            .ToList());
    }

    [Description("Lista os pacientes que este contato pode agendar (ele mesmo e dependentes).")]
    public async Task<ToolResult<IReadOnlyList<PatientInfo>>> ListarPacientesAsync()
    {
        var patients = await _authorizationRepository.ListAuthorizedPatientsAsync(_session.ContactId);
        var names = MinimizeNames(patients);

        return ToolResult<IReadOnlyList<PatientInfo>>.Ok(patients
            // A mesma pessoa pode ter outro cadastro em outra clínica, com o mesmo telefone.
            .Where(p => p.IsActive && p.ClinicId == _session.ClinicId)
            .Select(p => new PatientInfo(p.PatientId, names[p.PatientId]))
            .ToList());
    }

    [Description("Lista as próximas consultas ativas (confirmadas ou reservadas) dos pacientes deste contato. " +
                 "Use para descobrir o id da consulta antes de confirmar, remarcar ou cancelar.")]
    public Task<ToolResult<IReadOnlyList<MyAppointmentInfo>>> ListarMinhasConsultasAsync() =>
        RunAsync(async () =>
        {
            var timeZone = await GetClinicTimeZoneAsync();
            var patients = await _authorizationRepository.ListAuthorizedPatientsAsync(_session.ContactId);
            var names = MinimizeNames(patients);
            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

            // O filtro de clínica e de pacientes autorizados é feito no banco.
            var appointments = await _appointmentRepository.ListUpcomingByPatientsAsync(
                _session.ClinicId, patients.Select(p => p.PatientId).ToList(), nowUtc);

            return (IReadOnlyList<MyAppointmentInfo>)appointments
                .Select(a => new MyAppointmentInfo(
                    a.AppointmentId,
                    a.Status.ToString(),
                    FormatLocal(a.StartAt, timeZone),
                    FormatLocal(a.EndAt, timeZone),
                    a.PatientId,
                    names.GetValueOrDefault(a.PatientId) ?? PatientNames.First(a.Patient.FirstName),
                    a.Service.Name,
                    $"{a.Professional.FirstName} {a.Professional.LastName}"))
                .ToList();
        });

    [Description("Lista os horários livres de um profissional para um serviço, no horário local da clínica.")]
    public Task<ToolResult<IReadOnlyList<SlotInfo>>> ListarHorariosLivresAsync(
        [Description("Id do profissional.")] Guid professionalId,
        [Description("Id do serviço.")] Guid serviceId,
        [Description("Primeiro dia da busca, no formato yyyy-MM-dd.")] DateOnly data,
        [Description("Quantos dias buscar a partir da data, de 1 a 7.")] int dias = 1) =>
        RunAsync(async () =>
        {
            if (dias is < 1 or > MaxDaysPerSearch)
                throw new ArgumentException($"Busque de 1 a {MaxDaysPerSearch} dias por vez.");

            await EnsureProfessionalOfClinicAsync(professionalId);
            var timeZone = await GetClinicTimeZoneAsync();

            var slots = await _getAvailableSlots.ExecuteAsync(professionalId, serviceId, data, data.AddDays(dias - 1));

            return (IReadOnlyList<SlotInfo>)slots
                .Select(s => new SlotInfo(FormatLocal(s.StartUtc, timeZone), FormatLocal(s.EndUtc, timeZone)))
                .ToList();
        });

    [Description("Reserva um horário por 30 minutos. A consulta só vale depois de ConfirmarConsulta, " +
                 "que deve ser chamada quando o paciente disser que confirma.")]
    public Task<ToolResult<AppointmentInfo>> MarcarConsultaAsync(
        [Description("Id do paciente (de ListarPacientes).")] Guid patientId,
        [Description("Id do profissional.")] Guid professionalId,
        [Description("Id do serviço.")] Guid serviceId,
        [Description("Início no horário local da clínica, no formato yyyy-MM-ddTHH:mm.")] DateTime inicio,
        AIFunctionArguments? arguments = null) =>
        RunAsync(async () =>
        {
            await EnsureProfessionalOfClinicAsync(professionalId);
            var timeZone = await GetClinicTimeZoneAsync();
            var cited = await FindCitedPatientsAsync();

            var appointment = await _book.ExecuteAsync(new BookAppointmentCommand(
                patientId, _session.ContactId, professionalId, serviceId, ToUtc(inicio, timeZone),
                ToolExecutionGuard.ReadIdempotencyKey(arguments), cited.Keys.ToList()));

            return ToInfo(appointment, timeZone);
        });

    [Description("Confirma uma consulta reservada. Use só depois do paciente confirmar.")]
    public Task<ToolResult<AppointmentInfo>> ConfirmarConsultaAsync(
        [Description("Id da consulta.")] Guid appointmentId) =>
        RunAsync(async () =>
        {
            var timeZone = await GetClinicTimeZoneAsync();
            await EnsureAppointmentOfClinicAsync(appointmentId);
            var appointment = await _confirm.ExecuteAsync(appointmentId, _session.ContactId);
            return ToInfo(appointment, timeZone);
        });

    [Description("Remarca uma consulta para outro horário e devolve a nova consulta.")]
    public Task<ToolResult<AppointmentInfo>> RemarcarConsultaAsync(
        [Description("Id da consulta atual.")] Guid appointmentId,
        [Description("Novo início no horário local da clínica, no formato yyyy-MM-ddTHH:mm.")] DateTime novoInicio,
        AIFunctionArguments? arguments = null) =>
        RunAsync(async () =>
        {
            var timeZone = await GetClinicTimeZoneAsync();
            await EnsureAppointmentOfClinicAsync(appointmentId);
            var appointment = await _reschedule.ExecuteAsync(appointmentId, _session.ContactId, ToUtc(novoInicio, timeZone),
                ToolExecutionGuard.ReadIdempotencyKey(arguments));
            return ToInfo(appointment, timeZone);
        });

    [Description("Cancela uma consulta. Use só depois do paciente confirmar o cancelamento.")]
    public Task<ToolResult<string>> CancelarConsultaAsync(
        [Description("Id da consulta.")] Guid appointmentId) =>
        RunAsync(async () =>
        {
            await EnsureAppointmentOfClinicAsync(appointmentId);
            await _cancel.ExecuteAsync(appointmentId, _session.ContactId);
            return "Consulta cancelada.";
        });

    // Não é ferramenta: o servidor lê o que o paciente escreveu e reconhece de quem ele fala (PatientNames.FindCited).
    internal async Task<IReadOnlyDictionary<Guid, string>> FindCitedPatientsAsync()
    {
        var patients = await _authorizationRepository.ListAuthorizedPatientsAsync(_session.ContactId);

        return PatientNames.FindCited(
            patients.Where(p => p.IsActive && p.ClinicId == _session.ClinicId).ToList(), _patientMessages);
    }

    // Não é ferramenta: quem escreve fala de um paciente que tem outro cadastro com o mesmo nome completo?
    internal async Task<bool> CitesSameNameAsync(IReadOnlyList<string> messages)
    {
        var patients = await _authorizationRepository.ListAuthorizedPatientsAsync(_session.ContactId);

        return PatientNames.CitesSameName(
            patients.Where(p => p.IsActive && p.ClinicId == _session.ClinicId).ToList(), messages);
    }

    // As duas listagens usam o mesmo conjunto de pacientes, para o mesmo paciente ter sempre o mesmo nome.
    private IReadOnlyDictionary<Guid, string> MinimizeNames(IEnumerable<Patient> patients) =>
        PatientNames.Minimize(patients.Where(p => p.ClinicId == _session.ClinicId));

    // Erros de regra de negócio viram mensagem para o LLM; qualquer outro erro sobe normalmente.
    private static async Task<ToolResult<T>> RunAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return ToolResult<T>.Ok(await action());
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or KeyNotFoundException
                                       or ArgumentException
                                       or CalendarUnavailableException)
        {
            return ToolResult<T>.Fail(ex.Message);
        }
    }

    // O id vem do LLM: garante que o profissional é desta clínica.
    private async Task EnsureProfessionalOfClinicAsync(Guid professionalId)
    {
        var professional = await _professionalRepository.GetByIdAsync(professionalId);

        if (professional is null || professional.ClinicId != _session.ClinicId)
            throw new KeyNotFoundException("Profissional não encontrado.");
    }

    // O id da consulta vem do LLM: garante que ela é desta clínica. Mesmo erro de "não encontrada"
    // dos casos de uso, para não revelar consultas de outras clínicas.
    private async Task EnsureAppointmentOfClinicAsync(Guid appointmentId)
    {
        var appointment = await _appointmentRepository.GetByIdAsync(appointmentId);

        if (appointment is null)
            return; // o caso de uso responde "Consulta não encontrada."

        var professional = await _professionalRepository.GetByIdAsync(appointment.ProfessionalId);

        if (professional is null || professional.ClinicId != _session.ClinicId)
            throw new KeyNotFoundException("Consulta não encontrada.");
    }

    private async Task<TimeZoneInfo> GetClinicTimeZoneAsync()
    {
        var clinic = await _clinicRepository.GetByIdAsync(_session.ClinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        return TimeZoneInfo.FindSystemTimeZoneById(clinic.TimeZoneId);
    }

    private static DateTime ToUtc(DateTime local, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), timeZone);

    internal static string FormatLocal(DateTime utc, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), timeZone)
            .ToString(DateTimeFormat, CultureInfo.InvariantCulture);

    internal static AppointmentInfo ToInfo(Appointment appointment, TimeZoneInfo timeZone) =>
        new(appointment.AppointmentId,
            appointment.Status.ToString(),
            FormatLocal(appointment.StartAt, timeZone),
            FormatLocal(appointment.EndAt, timeZone));
}
