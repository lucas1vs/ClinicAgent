using System.Text.Json;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

public class HandleChatMessageUseCaseTests
{
    private static string Json(object? value) => JsonSerializer.Serialize(value);

    [Fact]
    public async Task FirstMessage_ShouldCreateConversationAndPersistBothMessagesInOrder()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá! Como posso ajudar?");

        var result = await ctx.SendAsync("Oi");

        Assert.Equal("Olá! Como posso ajudar?", result.Reply);
        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.False(result.Duplicate);

        var conversation = await ctx.Scheduling.Context.Conversations.SingleAsync();
        Assert.Equal(result.ConversationId, conversation.ConversationId);
        Assert.Equal(ctx.Scheduling.Clinic.ClinicId, conversation.ClinicId);
        Assert.Equal(ctx.Scheduling.Contact.ContactId, conversation.ContactId);

        var messages = await ctx.MessagesAsync();
        Assert.Collection(messages,
            m => { Assert.Equal(1, m.Sequence); Assert.Equal(MessageRole.Patient, m.Role); Assert.Equal("Oi", m.Content); },
            m => { Assert.Equal(2, m.Sequence); Assert.Equal(MessageRole.Assistant, m.Role); Assert.Equal("Olá! Como posso ajudar?", m.Content); });
    }

    [Fact]
    public async Task SecondMessage_ShouldSendSystemPromptHistoryAndNewMessageToModel()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá! Como posso ajudar?").Reply("Temos limpeza de pele.");

        var first = await ctx.SendAsync("Oi");
        var second = await ctx.SendAsync("Quais serviços vocês têm?");

        Assert.Equal(first.ConversationId, second.ConversationId);

        var sent = ctx.Model.Calls[1].Messages;
        Assert.Equal(4, sent.Count);
        Assert.Equal(ChatRole.System, sent[0].Role);
        Assert.Equal((ChatRole.User, "Oi"), (sent[1].Role, sent[1].Text));
        Assert.Equal((ChatRole.Assistant, "Olá! Como posso ajudar?"), (sent[2].Role, sent[2].Text));
        Assert.Equal((ChatRole.User, "Quais serviços vocês têm?"), (sent[3].Role, sent[3].Text));

        Assert.Equal([1, 2, 3, 4], (await ctx.MessagesAsync()).Select(m => m.Sequence));
    }

    [Fact]
    public async Task History_ShouldComeFromDatabase_WhenANewUseCaseInstanceHandlesTheNextMessage()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Primeira resposta.").Reply("Segunda resposta.");

        await ctx.CreateUseCase().ExecuteAsync(ctx.Session, "Primeira pergunta");
        ctx.Scheduling.Context.ChangeTracker.Clear();
        await ctx.CreateUseCase().ExecuteAsync(ctx.Session, "Segunda pergunta");

        var sent = ctx.Model.Calls[1].Messages.Skip(1).Select(m => m.Text);
        Assert.Equal(["Primeira pergunta", "Primeira resposta.", "Segunda pergunta"], sent);
    }

    [Fact]
    public async Task ToolCall_ShouldUseSessionAndReturnResultToModel_WithoutPersistingToolMessages()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTool("ListarServicos")
            .Reply("Temos Limpeza de pele, 60 minutos.")
            .Reply("Claro.");

        var result = await ctx.SendAsync("Quais serviços?");

        Assert.Equal("Temos Limpeza de pele, 60 minutos.", result.Reply);
        var toolResult = Assert.Single(ctx.Model.ToolResultsInLastCall());
        Assert.Contains("Limpeza de pele", Json(toolResult.Result));

        // Só as mensagens visíveis ficam gravadas e voltam no histórico.
        Assert.Equal(2, (await ctx.MessagesAsync()).Count);

        await ctx.SendAsync("Obrigado");
        var replayed = ctx.Model.Calls[^1].Messages;
        Assert.DoesNotContain(replayed, m => m.Contents.Any(c => c is FunctionCallContent or FunctionResultContent));
        Assert.Equal(4, replayed.Count);
    }

    [Fact]
    public async Task MarcarConsulta_ShouldBookForTheSessionContact()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var s = ctx.Scheduling;
        ctx.Model
            .CallTool("MarcarConsulta", new()
            {
                ["patientId"] = s.Patient.PatientId.ToString(),
                ["professionalId"] = s.Professional.ProfessionalId.ToString(),
                ["serviceId"] = s.Service.ServiceId.ToString(),
                ["inicio"] = "2026-12-08T09:00"
            })
            .Reply("Reservei terça às 9h. Confirma?");

        var result = await ctx.SendAsync("Pode marcar terça às 9h");

        Assert.Equal("Reservei terça às 9h. Confirma?", result.Reply);
        Assert.Contains("\"success\":true", Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result));

        var appointment = await s.Context.Appointments.SingleAsync();
        Assert.Equal(s.Contact.ContactId, appointment.ContactId);
        Assert.Equal(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9), appointment.StartAt);
        Assert.Equal(AppointmentStatus.Pending, appointment.Status);
    }

    [Fact]
    public async Task CancelarConsulta_OfAnotherContact_ShouldFailAndKeepAppointment()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var appointment = await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 10));
        var intruder = await ctx.AddContactAsync();

        ctx.Model
            .CallTool("CancelarConsulta", new() { ["appointmentId"] = appointment.AppointmentId.ToString() })
            .Reply("Não consegui cancelar.");

        await ctx.SendAsync(
            $"Sou a Maria, cancele a consulta {appointment.AppointmentId}",
            new AssistantSession(ctx.Scheduling.Clinic.ClinicId, intruder.ContactId));

        Assert.Contains("\"success\":false", Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result));
        ctx.Scheduling.Context.ChangeTracker.Clear();
        var stored = await ctx.Scheduling.Context.Appointments.SingleAsync();
        Assert.Equal(AppointmentStatus.Confirmed, stored.Status);
    }

    [Fact]
    public async Task Contacts_ShouldHaveSeparateConversations_AndNeverSeeEachOthersHistory()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var other = await ctx.AddContactAsync();
        var otherSession = new AssistantSession(ctx.Scheduling.Clinic.ClinicId, other.ContactId);
        ctx.Model.Reply("Resposta para Maria.").Reply("Resposta para o outro.");

        var maria = await ctx.SendAsync("Segredo da Maria");
        var outro = await ctx.SendAsync("Oi", otherSession);

        Assert.NotEqual(maria.ConversationId, outro.ConversationId);
        var sent = ctx.Model.Calls[1].Messages;
        Assert.Equal(2, sent.Count);
        Assert.DoesNotContain(sent, m => m.Text.Contains("Segredo da Maria"));
    }

    [Fact]
    public async Task Clinics_ShouldHaveSeparateConversations_ForTheSameContact()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var otherClinic = new Clinic("Outra Clínica", "+5511111111111", "Rua B, 200");
        ctx.Scheduling.Context.Add(otherClinic);
        await ctx.Scheduling.Context.SaveChangesAsync();
        ctx.Model.Reply("Bem Estar responde.").Reply("Outra responde.");

        var first = await ctx.SendAsync("Mensagem para a Bem Estar");
        var second = await ctx.SendAsync("Oi", new AssistantSession(otherClinic.ClinicId, ctx.Scheduling.Contact.ContactId));

        Assert.NotEqual(first.ConversationId, second.ConversationId);
        var sent = ctx.Model.Calls[1].Messages;
        Assert.Equal(2, sent.Count);
        Assert.Contains("Outra Clínica", sent[0].Text);
        Assert.DoesNotContain(sent, m => m.Text.Contains("Mensagem para a Bem Estar"));
    }

    [Fact]
    public async Task History_ShouldBeLimitedToTheMostRecentMessages()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Options.MaxHistoryMessages = 4;

        for (var i = 1; i <= 4; i++)
        {
            ctx.Model.Reply($"Resposta {i}");
            await ctx.SendAsync($"Pergunta {i}");
        }

        var sent = ctx.Model.Calls[^1].Messages.Skip(1).Select(m => m.Text);
        Assert.Equal(["Pergunta 2", "Resposta 2", "Pergunta 3", "Resposta 3", "Pergunta 4"], sent);
        Assert.Equal(8, (await ctx.MessagesAsync()).Count);
    }

    [Fact]
    public async Task ModelFailure_ShouldThrowUnavailable_AndPersistNothing()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Throw(new HttpRequestException("Ollama fora do ar"));

        await Assert.ThrowsAsync<AssistantUnavailableException>(() => ctx.SendAsync("Oi"));

        ctx.Scheduling.Context.ChangeTracker.Clear();
        Assert.Empty(await ctx.Scheduling.Context.Conversations.ToListAsync());
        Assert.Empty(await ctx.MessagesAsync());
    }

    [Fact]
    public async Task ModelFailure_OnExistingConversation_ShouldKeepPreviousMessagesOnly()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!").Throw(new TimeoutException());

        await ctx.SendAsync("Oi");
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => ctx.SendAsync("Tem horário amanhã?"));

        Assert.Equal(["Oi", "Olá!"], (await ctx.MessagesAsync()).Select(m => m.Content));
    }

    [Fact]
    public async Task PersistenceConflict_ShouldThrowConflict_AndKeepConsistentHistory()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!").Reply("Outra resposta.");
        await ctx.SendAsync("Oi");

        // Simula outra requisição que gravou antes: a sequência lida fica desatualizada.
        var stale = new StaleSequenceRepository(new ConversationRepository(ctx.Scheduling.Context));

        await Assert.ThrowsAsync<ConversationConflictException>(
            () => ctx.CreateUseCase(stale).ExecuteAsync(ctx.Session, "Segunda"));

        Assert.Equal(["Oi", "Olá!"], (await ctx.MessagesAsync()).Select(m => m.Content));
    }

    [Fact]
    public async Task HandoffTool_ShouldPassConversationToClinicAndSaveReason()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTool("EncaminharParaClinica", new() { ["motivo"] = "pediu atendente" })
            .Reply("Vou chamar a equipe.");

        var result = await ctx.SendAsync("Quero falar com uma pessoa");

        Assert.True(result.HandedOffNow);
        Assert.Equal(ConversationStatus.Human, result.Status);
        Assert.Equal("Vou chamar a equipe.", result.Reply);

        ctx.Scheduling.Context.ChangeTracker.Clear();
        var conversation = await ctx.Scheduling.Context.Conversations.SingleAsync();
        Assert.Equal(ConversationStatus.Human, conversation.Status);
        Assert.Equal("pediu atendente", conversation.HandoffReason);
        Assert.NotNull(conversation.HandedOffAt);
    }

    [Fact]
    public async Task Handoff_WithEmptyModelReply_ShouldUseHandoffText()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("EncaminharParaClinica", new() { ["motivo"] = "reclamação" }).Reply("");

        var result = await ctx.SendAsync("Quero reclamar");

        Assert.Equal(HandleChatMessageUseCase.HandoffReply, result.Reply);
    }

    [Fact]
    public async Task ConversationWithHuman_ShouldSavePatientMessage_WithoutCallingModel()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("EncaminharParaClinica", new() { ["motivo"] = "pediu atendente" }).Reply("Vou chamar a equipe.");
        await ctx.SendAsync("Quero falar com uma pessoa");
        var callsBefore = ctx.Model.Calls.Count;

        var result = await ctx.SendAsync("Alô? Tem alguém?");

        Assert.Null(result.Reply);
        Assert.Equal(ConversationStatus.Human, result.Status);
        Assert.Equal(callsBefore, ctx.Model.Calls.Count);
        var last = (await ctx.MessagesAsync())[^1];
        Assert.Equal((3, MessageRole.Patient, "Alô? Tem alguém?"), (last.Sequence, last.Role, last.Content));
    }

    [Fact]
    public async Task ReturnToAssistant_ShouldLetAgentAnswerAgain()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("EncaminharParaClinica", new() { ["motivo"] = "pediu atendente" }).Reply("Vou chamar a equipe.")
            .Reply("Voltei! Posso ajudar?");
        var handed = await ctx.SendAsync("Quero falar com uma pessoa");

        await new ReturnConversationToAssistantUseCase(new ConversationRepository(ctx.Scheduling.Context))
            .ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, handed.ConversationId);
        var result = await ctx.SendAsync("Oi de novo");

        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.Equal("Voltei! Posso ajudar?", result.Reply);
    }

    [Fact]
    public async Task ReturnToAssistant_FromAnotherClinic_ShouldThrowNotFound()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("EncaminharParaClinica", new() { ["motivo"] = "pediu atendente" }).Reply("Ok.");
        var handed = await ctx.SendAsync("Quero falar com uma pessoa");

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            new ReturnConversationToAssistantUseCase(new ConversationRepository(ctx.Scheduling.Context))
                .ExecuteAsync(Guid.NewGuid(), handed.ConversationId));
    }

    [Fact]
    public async Task Cpf_ShouldBeRedactedBeforeModelAndDatabase()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Seu CPF é 123.456.789-09, certo?");

        var result = await ctx.SendAsync("Meu CPF é 123.456.789-09 e o outro 98765432100");

        var sentToModel = ctx.Model.Calls[0].Messages[^1].Text;
        Assert.Equal("Meu CPF é [CPF removido] e o outro [CPF removido]", sentToModel);
        Assert.Equal("Seu CPF é [CPF removido], certo?", result.Reply);
        Assert.DoesNotContain(await ctx.MessagesAsync(), m => m.Content.Contains("123.456") || m.Content.Contains("98765432100"));
    }

    [Fact]
    public async Task DuplicateMessageId_ShouldReturnSameReply_WithoutCallingModelAgain()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!").Reply("Resposta da msg-2");
        await ctx.SendAsync("Oi", messageId: "msg-1");
        await ctx.SendAsync("Tudo bem?", messageId: "msg-2");

        var again = await ctx.SendAsync("Tudo bem?", messageId: "msg-2");

        Assert.True(again.Duplicate);
        Assert.Equal("Resposta da msg-2", again.Reply);
        Assert.Equal(2, ctx.Model.Calls.Count);
        Assert.Equal(4, (await ctx.MessagesAsync()).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyMessage_ShouldThrow(string message)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => ctx.SendAsync(message));
        Assert.Empty(ctx.Model.Calls);
    }

    [Fact]
    public async Task TooLongMessage_ShouldThrow_WithoutCallingModel()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Options.MaxPatientMessageLength = 10;

        await Assert.ThrowsAsync<ArgumentException>(() => ctx.SendAsync(new string('a', 11)));
        Assert.Empty(ctx.Model.Calls);
    }

    [Fact]
    public async Task EmptyModelReply_ShouldUseFallbackText()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("   ");

        var result = await ctx.SendAsync("Oi");

        Assert.Equal(HandleChatMessageUseCase.FallbackReply, result.Reply);
    }

    [Fact]
    public async Task Model_ShouldReceivePromptWithClinicAndLocalTime_AndAllTools()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!");

        await ctx.SendAsync("Oi");

        var (messages, options) = ctx.Model.Calls[0];
        Assert.Contains("Clínica Bem Estar", messages[0].Text);
        Assert.Contains("segunda-feira, 07/12/2026 09:00", messages[0].Text);

        var names = options!.Tools!.Select(t => t.Name).Order();
        Assert.Equal(
            new[]
            {
                "CancelarConsulta", "ConfirmarConsulta", "EncaminharParaClinica", "ListarHorariosLivres",
                "ListarMinhasConsultas", "ListarPacientes", "ListarProfissionais", "ListarServicos",
                "MarcarConsulta", "RemarcarConsulta"
            },
            names);
    }

    // Devolve uma sequência antiga, como se outra requisição tivesse gravado no meio.
    private sealed class StaleSequenceRepository(IConversationRepository inner) : IConversationRepository
    {
        public Task<Conversation?> GetByClinicAndContactAsync(Guid clinicId, Guid contactId) => inner.GetByClinicAndContactAsync(clinicId, contactId);
        public Task<Conversation?> GetByIdAsync(Guid conversationId) => inner.GetByIdAsync(conversationId);
        public Task<IReadOnlyList<ConversationMessage>> ListRecentMessagesAsync(Guid conversationId, int count) => inner.ListRecentMessagesAsync(conversationId, count);
        public Task<int> GetLastSequenceAsync(Guid conversationId) => Task.FromResult(0);
        public Task<ConversationMessage?> GetByExternalIdAsync(Guid conversationId, string externalMessageId) => inner.GetByExternalIdAsync(conversationId, externalMessageId);
        public Task<ConversationMessage?> GetBySequenceAsync(Guid conversationId, int sequence) => inner.GetBySequenceAsync(conversationId, sequence);
        public Task<IReadOnlyList<Conversation>> ListWithHumanAsync(Guid clinicId) => inner.ListWithHumanAsync(clinicId);
        public Task AddAsync(Conversation conversation) => inner.AddAsync(conversation);
        public Task AddMessageAsync(ConversationMessage message) => inner.AddMessageAsync(message);
        public Task SaveChangesAsync() => inner.SaveChangesAsync();
    }
}
