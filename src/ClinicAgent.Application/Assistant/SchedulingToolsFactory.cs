using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Appointments;

namespace ClinicAgent.Application.Assistant;

// A sessão muda a cada mensagem (quem está falando), as dependências vêm da injeção.
public sealed class SchedulingToolsFactory
{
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

    public SchedulingToolsFactory(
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

    // patientMessages: o que o paciente escreveu há pouco nesta conversa, da mais antiga para a mais nova.
    public SchedulingTools Create(AssistantSession session, IReadOnlyList<string>? patientMessages = null) => new(
        session,
        patientMessages ?? [],
        _clinicRepository,
        _serviceRepository,
        _professionalRepository,
        _authorizationRepository,
        _appointmentRepository,
        _getAvailableSlots,
        _book,
        _confirm,
        _reschedule,
        _cancel,
        _timeProvider);
}
