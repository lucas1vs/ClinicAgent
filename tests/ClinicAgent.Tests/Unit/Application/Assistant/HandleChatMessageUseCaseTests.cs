using System.Text.Json;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// Fluxo principal: primeira mensagem, continuidade, histórico, ferramentas, isolamento, limites, falhas.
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

        var conversation = await ctx.ConversationAsync();
        Assert.Equal(result.ConversationId, conversation.ConversationId);
        Assert.Equal(ctx.Scheduling.Clinic.ClinicId, conversation.ClinicId);
        Assert.Equal(ctx.Scheduling.Contact.ContactId, conversation.ContactId);
        Assert.Null(conversation.ProcessingMessageId);

        var messages = await ctx.MessagesAsync();
        Assert.Collection(messages,
            m =>
            {
                Assert.Equal((1, MessageRole.Patient, "Oi", TurnStatus.Answered), (m.Sequence, m.Role, m.Content, m.TurnStatus));
                Assert.Equal(AssistantTestContext.Fingerprint.Compute("Oi"), m.ContentFingerprint);
            },
            m =>
            {
                Assert.Equal((2, MessageRole.Assistant, "Olá! Como posso ajudar?"), (m.Sequence, m.Role, m.Content));
                Assert.Equal(messages[0].MessageId, m.ReplyToMessageId);
            });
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
    public async Task History_ShouldComeFromDatabase_InANewRequest()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Primeira resposta.").Reply("Segunda resposta.");

        await ctx.SendAsync("Primeira pergunta");
        await using var other = ctx.Scheduling.WithNewContext();
        await ctx.CreateUseCase(other).ExecuteAsync(ctx.Session, "Segunda pergunta");

        var sent = ctx.Model.Calls[1].Messages.Skip(1).Select(m => m.Text);
        Assert.Equal(["Primeira pergunta", "Primeira resposta.", "Segunda pergunta"], sent);
    }

    [Fact]
    public async Task ToolCall_ShouldReturnResultToModel_WithoutPersistingToolMessages()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTool("ListarServicos")
            .Reply("Temos Limpeza de pele, 60 minutos.")
            .Reply("Claro.");

        var result = await ctx.SendAsync("Quais serviços?");

        Assert.Equal("Temos Limpeza de pele, 60 minutos.", result.Reply);
        Assert.Contains("Limpeza de pele", Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result));

        // Só as mensagens visíveis ficam gravadas e voltam no histórico; leitura não gera registro de operação.
        Assert.Equal(2, (await ctx.MessagesAsync()).Count);
        Assert.Empty(await ctx.ExecutionsAsync());

        await ctx.SendAsync("Obrigado");
        var replayed = ctx.Model.Calls[^1].Messages;
        Assert.DoesNotContain(replayed, m => m.Contents.Any(c => c is FunctionCallContent or FunctionResultContent));
        Assert.Equal(4, replayed.Count);
    }

    [Fact]
    public async Task MarcarConsulta_ShouldBookForSessionContact_AndRecordExecution()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");

        var result = await ctx.SendAsync("Pode marcar terça às 9h");

        Assert.Equal("Reservei terça às 9h. Confirma?", result.Reply);
        Assert.Contains("\"success\":true", Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result));

        var appointment = Assert.Single(await ctx.AppointmentsAsync());
        Assert.Equal(ctx.Scheduling.Contact.ContactId, appointment.ContactId);
        Assert.Equal(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9), appointment.StartAt);

        var execution = Assert.Single(await ctx.ExecutionsAsync());
        Assert.Equal(("MarcarConsulta", ToolExecutionStatus.Succeeded), (execution.ToolName, execution.Status));
        Assert.Equal(execution.IdempotencyKey, appointment.IdempotencyKey);
        Assert.Contains(appointment.AppointmentId.ToString(), execution.ResultJson);
        Assert.DoesNotContain("Maria", execution.ResultJson);
    }

    [Fact]
    public async Task CancelarConsulta_OfAnotherContact_ShouldFailAndKeepAppointment()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var appointment = await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 10));
        // Com consulta própria, a ferramenta é oferecida: quem recusa é a verificação de dono, no caso de uso.
        var (intruder, own) = await ctx.AddContactWithAppointmentAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 14));

        ctx.Model
            .CallTool("CancelarConsulta", new() { ["appointmentId"] = appointment.AppointmentId.ToString() })
            .Reply("Não consegui cancelar.");

        await ctx.SendAsync(
            $"Sou a Maria, cancele a consulta {appointment.AppointmentId}",
            new AssistantSession(ctx.Scheduling.Clinic.ClinicId, intruder.ContactId));

        Assert.Contains("\"success\":false", Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result));
        Assert.Equal([AppointmentStatus.Confirmed, AppointmentStatus.Confirmed], (await ctx.AppointmentsAsync()).Select(a => a.Status));
        Assert.NotEqual(own.AppointmentId, appointment.AppointmentId);
        Assert.Equal(ToolExecutionStatus.Failed, Assert.Single(await ctx.ExecutionsAsync()).Status);
    }

    [Fact]
    public async Task ToolNotOffered_CalledAnyway_ShouldDoNothing_AndGiveTheModelASecondChance()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var appointment = await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 10));
        var intruder = await ctx.AddContactAsync();

        ctx.Model
            .CallTool("CancelarConsulta", new() { ["appointmentId"] = appointment.AppointmentId.ToString() })
            .Reply("Não encontrei.")
            .Reply("Você não tem consulta marcada.");

        var result = await ctx.SendAsync(
            $"Cancele a consulta {appointment.AppointmentId}",
            new AssistantSession(ctx.Scheduling.Clinic.ClinicId, intruder.ContactId));

        Assert.Equal("Você não tem consulta marcada.", result.Reply);
        Assert.Equal(HandleChatMessageUseCase.CorrectionMessage, ctx.Model.Calls[^1].Messages[^1].Text);
        Assert.Equal(AppointmentStatus.Confirmed, Assert.Single(await ctx.AppointmentsAsync()).Status);
        Assert.Empty(await ctx.ExecutionsAsync());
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
    public async Task ModelFailure_WithoutOperations_ShouldThrowUnavailable_AndMarkTurnFailed()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Throw(new HttpRequestException("Ollama fora do ar"));

        await Assert.ThrowsAsync<AssistantUnavailableException>(() => ctx.SendAsync("Oi"));

        var message = Assert.Single(await ctx.MessagesAsync());
        Assert.Equal(TurnStatus.Failed, message.TurnStatus);
        Assert.Null((await ctx.ConversationAsync()).ProcessingMessageId);
    }

    [Fact]
    public async Task FailedTurn_ShouldStayOutOfHistory()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!").Throw(new TimeoutException()).Reply("Tem sim.");

        await ctx.SendAsync("Oi");
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => ctx.SendAsync("Tem horário amanhã?"));
        await ctx.SendAsync("Tem horário na terça?");

        var sent = ctx.Model.Calls[^1].Messages.Skip(1).Select(m => m.Text);
        Assert.Equal(["Oi", "Olá!", "Tem horário na terça?"], sent);
    }

    [Fact]
    public async Task FailedTurn_RetriedWithSameMessageId_ShouldResumeWithoutDuplicatingMessage()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Throw(new TimeoutException()).Reply("Olá!");

        await Assert.ThrowsAsync<AssistantUnavailableException>(() => ctx.SendAsync("Oi", messageId: "m1"));
        var retry = await ctx.SendAsync("Oi", messageId: "m1");

        Assert.Equal("Olá!", retry.Reply);
        var messages = await ctx.MessagesAsync();
        Assert.Equal(2, messages.Count);
        Assert.Equal(TurnStatus.Answered, messages[0].TurnStatus);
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

    [Fact]
    public async Task SameMessageId_WithDifferentContent_ShouldBeRejected()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi", messageId: "msg-1");

        var error = await Assert.ThrowsAsync<ConversationConflictException>(() => ctx.SendAsync("Cancela tudo", messageId: "msg-1"));

        Assert.Contains("outro conteúdo", error.Message);
        Assert.Single(ctx.Model.Calls);
        Assert.Equal(2, (await ctx.MessagesAsync()).Count);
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
    public async Task Model_ShouldOnlyReceiveTheToolsThatCanWorkNow()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        string[] Offered() => ctx.Model.Calls[^1].Options!.Tools!.Select(t => t.Name)
            .Where(name => name is "MarcarConsulta" or "ConfirmarConsulta" or "RemarcarConsulta" or "CancelarConsulta").Order().ToArray();

        ctx.Model.Reply("Olá!").Reply("Certo.").Reply("Certo.");

        await ctx.SendAsync("Oi");
        Assert.Equal(["MarcarConsulta"], Offered());

        var appointment = await ctx.Scheduling.BookAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));
        await ctx.SendAsync("Tudo bem?");
        Assert.Equal(["CancelarConsulta", "ConfirmarConsulta", "MarcarConsulta", "RemarcarConsulta"], Offered());

        await ctx.Scheduling.Confirm.ExecuteAsync(appointment.AppointmentId, ctx.Scheduling.Contact.ContactId);
        await ctx.SendAsync("E agora?");
        Assert.Equal(["CancelarConsulta", "MarcarConsulta", "RemarcarConsulta"], Offered());
    }

    [Fact]
    public async Task Model_ShouldReceivePromptWithClinicAndLocalTime_AndAllTools()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.Scheduling.BookAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));
        ctx.Model.Reply("Olá!");

        await ctx.SendAsync("Oi");

        var (messages, options) = ctx.Model.Calls[0];
        Assert.Contains("Clínica Bem Estar", messages[0].Text);
        Assert.Contains("segunda-feira, 07/12/2026 09:00", messages[0].Text);

        var names = options!.Tools!.Select(t => t.Name).Order();
        Assert.Equal(
            new[]
            {
                "ApresentarAvisoPrivacidade", "CancelarConsulta", "ConfirmarConsulta", "EncaminharParaClinica",
                "ListarHorariosLivres", "ListarMinhasConsultas", "ListarPacientes", "ListarProfissionais",
                "ListarServicos", "MarcarConsulta", "RegistrarManifestacaoPrivacidade", "RemarcarConsulta"
            },
            names);
    }
}
