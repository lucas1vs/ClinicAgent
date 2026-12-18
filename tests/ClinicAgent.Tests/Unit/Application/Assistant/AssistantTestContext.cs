using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// Agente de verdade (FunctionInvokingChatClient + ferramentas + SQLite), só o modelo é falso.
public sealed class AssistantTestContext : IAsyncDisposable
{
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

    public SchedulingToolsFactory ToolsFactory => new(
        new ClinicRepository(Scheduling.Context),
        new ServiceRepository(Scheduling.Context),
        new ProfessionalRepository(Scheduling.Context),
        new PatientContactAuthorizationRepository(Scheduling.Context),
        new AppointmentRepository(Scheduling.Context),
        new GetAvailableSlotsUseCase(
            new ProfessionalRepository(Scheduling.Context), new ServiceRepository(Scheduling.Context), Scheduling.Availability),
        Scheduling.Book,
        Scheduling.Confirm,
        Scheduling.Reschedule,
        Scheduling.Cancel,
        Scheduling.Time);

    public HandleChatMessageUseCase CreateUseCase(IConversationRepository? repository = null) => new(
        new FunctionInvokingChatClient(Model),
        repository ?? new ConversationRepository(Scheduling.Context),
        new ClinicRepository(Scheduling.Context),
        ToolsFactory,
        Options,
        Scheduling.Time);

    public Task<ChatMessageResult> SendAsync(string message, AssistantSession? session = null, string? messageId = null) =>
        CreateUseCase().ExecuteAsync(session ?? Session, message, messageId);

    public async Task<List<ConversationMessage>> MessagesAsync()
    {
        Scheduling.Context.ChangeTracker.Clear();
        return await Scheduling.Context.ConversationMessages.OrderBy(m => m.ConversationId).ThenBy(m => m.Sequence).ToListAsync();
    }

    public async Task<Contact> AddContactAsync(string phone = "+5511888888888")
    {
        var contact = new Contact(phone);
        Scheduling.Context.Add(contact);
        await Scheduling.Context.SaveChangesAsync();
        return contact;
    }

    public ValueTask DisposeAsync() => Scheduling.DisposeAsync();
}

// Modelo falso: cada chamada consome o próximo passo do roteiro e guarda o que recebeu.
public sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatResponse>> _steps = new();

    public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public ScriptedChatClient Reply(string text)
    {
        _steps.Enqueue(_ => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        return this;
    }

    public ScriptedChatClient CallTool(string name, Dictionary<string, object?>? arguments = null)
    {
        _steps.Enqueue(_ => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [new FunctionCallContent(Guid.NewGuid().ToString("N"), name, arguments ?? [])])));
        return this;
    }

    public ScriptedChatClient Throw(Exception exception)
    {
        _steps.Enqueue(_ => throw exception);
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var snapshot = messages.ToList();
        Calls.Add((snapshot, options));

        if (_steps.Count == 0)
            throw new InvalidOperationException("O roteiro do modelo falso acabou.");

        return Task.FromResult(_steps.Dequeue()(snapshot));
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
