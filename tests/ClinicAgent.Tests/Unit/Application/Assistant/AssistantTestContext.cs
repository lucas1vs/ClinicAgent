using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Application.UseCases.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Infrastructure.Services.Security;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// Agente de verdade (FunctionInvokingChatClient + ferramentas + guard + SQLite); só o modelo é falso.
public sealed class AssistantTestContext : IAsyncDisposable
{
    public static readonly MessageFingerprint Fingerprint = new(Convert.ToBase64String(new byte[32]));

    public SchedulingTestContext Scheduling { get; }
    public ScriptedChatClient Model { get; } = new();
    public AssistantOptions Options { get; } = new();

    private AssistantTestContext(SchedulingTestContext scheduling)
    {
        Scheduling = scheduling;
    }

    public static async Task<AssistantTestContext> CreateAsync() =>
        new(await SchedulingTestContext.CreateAsync());

    public AssistantSession Session => new(Scheduling.Clinic.ClinicId, Scheduling.Contact.ContactId);

    public static SchedulingToolsFactory ToolsFactory(SchedulingTestContext s) => new(
        new ClinicRepository(s.Context),
        new ServiceRepository(s.Context),
        new ProfessionalRepository(s.Context),
        new PatientContactAuthorizationRepository(s.Context),
        new AppointmentRepository(s.Context),
        new GetAvailableSlotsUseCase(new ProfessionalRepository(s.Context), new ServiceRepository(s.Context), s.Availability),
        s.Book,
        s.Confirm,
        s.Reschedule,
        s.Cancel,
        s.Time);

    public static ToolExecutionReconciler Reconciler(SchedulingTestContext s) => new(
        new AppointmentRepository(s.Context), new ClinicRepository(s.Context), new PrivacyRepository(s.Context), s.Time);

    // scheduling: outro DbContext (segunda requisição). Os decoradores simulam falhas e corridas.
    public HandleChatMessageUseCase CreateUseCase(
        SchedulingTestContext? scheduling = null,
        Func<IConversationRepository, IConversationRepository>? decorateConversations = null,
        Func<IToolExecutionRepository, IToolExecutionRepository>? decorateExecutions = null,
        bool concurrentTools = false)
    {
        var s = scheduling ?? Scheduling;
        var repository = new ConversationRepository(s.Context);
        var privacy = new PrivacyRepository(s.Context);
        var consent = new PrivacyConsentService(
            privacy, new PatientContactAuthorizationRepository(s.Context), repository, s.Time);

        return new HandleChatMessageUseCase(
            new FunctionInvokingChatClient(Model) { AllowConcurrentInvocation = concurrentTools },
            decorateConversations?.Invoke(repository) ?? repository,
            decorateExecutions?.Invoke(repository) ?? repository,
            new ClinicRepository(s.Context),
            ToolsFactory(s),
            Reconciler(s),
            new RegisterPrivacyManifestationUseCase(consent, privacy, repository, s.Time),
            new PrivacyReplyComposer(consent, privacy, repository, s.Time),
            Fingerprint,
            Options,
            s.Time);
    }

    public Task<ChatMessageResult> SendAsync(string message, AssistantSession? session = null, string? messageId = null) =>
        CreateUseCase().ExecuteAsync(session ?? Session, message, messageId);

    public async Task<List<ConversationMessage>> MessagesAsync()
    {
        Scheduling.Context.ChangeTracker.Clear();
        return await Scheduling.Context.ConversationMessages.OrderBy(m => m.ConversationId).ThenBy(m => m.Sequence).ToListAsync();
    }

    public async Task<List<ToolExecution>> ExecutionsAsync()
    {
        Scheduling.Context.ChangeTracker.Clear();
        return await Scheduling.Context.ToolExecutions.OrderBy(t => t.StartedAt).ToListAsync();
    }

    public async Task<List<Appointment>> AppointmentsAsync()
    {
        Scheduling.Context.ChangeTracker.Clear();
        return await Scheduling.Context.Appointments.ToListAsync();
    }

    public async Task<Conversation> ConversationAsync()
    {
        Scheduling.Context.ChangeTracker.Clear();
        return await Scheduling.Context.Conversations.SingleAsync();
    }

    public async Task<Contact> AddContactAsync(string phone = "+5511888888888")
    {
        var contact = new Contact(phone);
        Scheduling.Context.Add(contact);
        await Scheduling.Context.SaveChangesAsync();
        return contact;
    }

    // Mais um paciente que este contato pode agendar.
    public async Task<Patient> AddPatientAsync(string firstName, string lastName, Guid? patientOfClinicId = null)
    {
        var patient = new Patient(firstName, lastName, $"hmac-{Guid.NewGuid():N}", "cpf-cifrado");
        patient.AssignToClinic(patientOfClinicId ?? Scheduling.Clinic.ClinicId);
        patient.SetEmail($"{Guid.NewGuid():N}@email.com");
        patient.MarkEmailAsVerified();

        var authorization = new PatientContactAuthorization(
            patient.PatientId, Scheduling.Contact.ContactId, Scheduling.Contact.ContactId);
        authorization.Accept();
        Scheduling.Context.AddRange(patient, authorization);
        await Scheduling.Context.SaveChangesAsync();
        return patient;
    }

    // Consulta já existente, marcada pela recepção.
    public async Task<Appointment> BookForAsync(Patient patient, DateTime startUtc, bool confirm = true)
    {
        var appointment = await Scheduling.Book.ExecuteAsync(new BookAppointmentCommand(
            patient.PatientId, Scheduling.Contact.ContactId, Scheduling.Professional.ProfessionalId,
            Scheduling.Service.ServiceId, startUtc, ChosenByStaff: true));
        return confirm
            ? await Scheduling.Confirm.ExecuteAsync(appointment.AppointmentId, Scheduling.Contact.ContactId)
            : appointment;
    }

    // Outro contato, com paciente e consulta confirmada próprios: as ferramentas de cancelar e remarcar valem para ele.
    public async Task<(Contact Contact, Appointment Appointment)> AddContactWithAppointmentAsync(DateTime startUtc)
    {
        var contact = await AddContactAsync();
        var patient = new Patient("João", "Pereira", "hmac-joao", "encrypted");
        patient.AssignToClinic(Scheduling.Clinic.ClinicId);
        patient.SetEmail("joao@email.com");
        patient.MarkEmailAsVerified();

        var authorization = new PatientContactAuthorization(patient.PatientId, contact.ContactId, null);
        authorization.Accept();
        Scheduling.Context.AddRange(patient, authorization);
        await Scheduling.Context.SaveChangesAsync();

        var appointment = await Scheduling.Book.ExecuteAsync(new BookAppointmentCommand(
            patient.PatientId, contact.ContactId, Scheduling.Professional.ProfessionalId, Scheduling.Service.ServiceId, startUtc));
        return (contact, await Scheduling.Confirm.ExecuteAsync(appointment.AppointmentId, contact.ContactId));
    }

    public Dictionary<string, object?> BookArguments(int hour = 9) => new()
    {
        ["patientId"] = Scheduling.Patient.PatientId.ToString(),
        ["professionalId"] = Scheduling.Professional.ProfessionalId.ToString(),
        ["serviceId"] = Scheduling.Service.ServiceId.ToString(),
        ["inicio"] = $"2026-12-08T{hour:00}:00"
    };

    public ValueTask DisposeAsync() => Scheduling.DisposeAsync();
}

// Modelo falso: cada chamada consome o próximo passo do roteiro e guarda o que recebeu.
public sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, Task<ChatResponse>>> _steps = new();

    public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public ScriptedChatClient Reply(string text)
    {
        _steps.Enqueue(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))));
        return this;
    }

    public ScriptedChatClient CallTool(string name, Dictionary<string, object?>? arguments = null) =>
        CallTools((name, arguments));

    // Texto e chamada de ferramenta na mesma mensagem, como os modelos reais fazem.
    public ScriptedChatClient CallToolSaying(string text, string name)
    {
        _steps.Enqueue(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [new TextContent(text), new FunctionCallContent(Guid.NewGuid().ToString("N"), name, new Dictionary<string, object?>())]))));
        return this;
    }

    // Várias chamadas de ferramenta na mesma resposta do modelo.
    public ScriptedChatClient CallTools(params (string Name, Dictionary<string, object?>? Arguments)[] calls)
    {
        _steps.Enqueue(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            calls.Select(c => (AIContent)new FunctionCallContent(Guid.NewGuid().ToString("N"), c.Name, c.Arguments ?? []))
                .ToList()))));
        return this;
    }

    public ScriptedChatClient Throw(Exception exception)
    {
        _steps.Enqueue(_ => throw exception);
        return this;
    }

    // Faz algo enquanto o modelo "pensa" (ex.: outra requisição chega) e depois responde.
    public ScriptedChatClient Run(Func<Task> action, string reply)
    {
        _steps.Enqueue(async _ =>
        {
            await action();
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
        });
        return this;
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var snapshot = messages.ToList();
        Calls.Add((snapshot, options));

        if (_steps.Count == 0)
            throw new InvalidOperationException("O roteiro do modelo falso acabou.");

        return await _steps.Dequeue()(snapshot);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    // Resultados de ferramenta que o modelo recebeu na última chamada.
    public IEnumerable<FunctionResultContent> ToolResultsInLastCall() =>
        Calls[^1].Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>();
}
