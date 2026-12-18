using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// Atendimento humano, dados pessoais, exclusão e retenção.
public class AssistantHandoffAndPrivacyTests
{
    private static ReturnConversationToAssistantUseCase ReturnUseCase(AssistantTestContext ctx) =>
        new(new ConversationRepository(ctx.Scheduling.Context), ctx.Scheduling.Time);

    [Fact]
    public async Task HandoffTool_ShouldStopAutomation_WithFixedReplyAndSavedReason()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTool("EncaminharParaClinica", new() { ["motivo"] = "pedido fora das regras" })
            .Reply("Pode tomar um analgésico enquanto isso."); // texto do modelo é ignorado

        var result = await ctx.SendAsync("Posso levar meu cachorro?");

        Assert.True(result.HandedOffNow);
        Assert.Equal(ConversationStatus.Human, result.Status);
        Assert.Equal(HandleChatMessageUseCase.HandoffReply, result.Reply);

        var conversation = await ctx.ConversationAsync();
        Assert.Equal("pedido fora das regras", conversation.HandoffReason);
        Assert.Equal(ctx.Scheduling.Time.GetUtcNow().UtcDateTime, conversation.HandedOffAt);
    }

    [Fact]
    public async Task AfterHandoffInSameResponse_ToolsShouldBeRefusedByCode()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTools(
                ("EncaminharParaClinica", new() { ["motivo"] = "reclamação" }),
                ("MarcarConsulta", ctx.BookArguments()))
            .Reply("ok");

        await ctx.SendAsync("Posso levar meu cachorro?");

        Assert.Empty(await ctx.AppointmentsAsync());
        Assert.Empty(await ctx.ExecutionsAsync());
        var refusal = ctx.Model.ToolResultsInLastCall().Last();
        var refused = Assert.IsType<ToolResult<string>>(refusal.Result);
        Assert.Equal(ToolExecutionGuard.BlockedByHumanMessage, refused.Error);
    }

    [Fact]
    public async Task ConversationWithHuman_ShouldSavePatientMessage_WithoutModelOrTools()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("EncaminharParaClinica", new() { ["motivo"] = "reclamação" }).Reply("x");
        await ctx.SendAsync("Posso levar meu cachorro?");
        var callsBefore = ctx.Model.Calls.Count;

        var result = await ctx.SendAsync("Marca terça às 9h pra mim");

        Assert.Null(result.Reply);
        Assert.Equal(ConversationStatus.Human, result.Status);
        Assert.Equal(callsBefore, ctx.Model.Calls.Count);
        Assert.Empty(await ctx.AppointmentsAsync());
        var last = (await ctx.MessagesAsync())[^1];
        Assert.Equal((3, MessageRole.Patient, TurnStatus.ForClinic), (last.Sequence, last.Role, last.TurnStatus));
    }

    [Theory]
    [InlineData("Quero falar com um atendente", "Paciente pediu atendimento humano", false)]
    [InlineData("Estou com sangramento depois do procedimento", "Possível urgência relatada pelo paciente", true)]
    [InlineData("Quero fazer uma reclamação", "Reclamação", false)]
    [InlineData("Por favor apaguem meus dados", "Pedido de exclusão de dados", false)]
    public async Task ObviousCases_ShouldGoToClinicByCode_WithoutCallingModel(string message, string reason, bool urgent)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();

        var result = await ctx.SendAsync(message);

        Assert.Empty(ctx.Model.Calls);
        Assert.True(result.HandedOffNow);
        Assert.Equal(urgent ? HandleChatMessageUseCase.UrgentReply : HandleChatMessageUseCase.HandoffReply, result.Reply);
        Assert.Equal(reason, (await ctx.ConversationAsync()).HandoffReason);
        if (urgent)
            Assert.Contains("192", result.Reply);
    }

    [Fact]
    public async Task ReturnToAssistant_ShouldRecordWhoAndWhen_AndLetAgentAnswerAgain()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var handed = await ctx.SendAsync("Quero falar com um atendente");
        ctx.Scheduling.Time.Advance(TimeSpan.FromMinutes(10));

        await ReturnUseCase(ctx).ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, handed.ConversationId, "  Recepção - Ana  ");
        ctx.Model.Reply("Voltei! Posso ajudar?");
        var result = await ctx.SendAsync("Oi de novo");

        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.Equal("Voltei! Posso ajudar?", result.Reply);
        var conversation = await ctx.ConversationAsync();
        Assert.Equal("Recepção - Ana", conversation.ReturnedBy);
        Assert.Equal(ctx.Scheduling.Time.GetUtcNow().UtcDateTime, conversation.ReturnedAt);
        Assert.Equal("Paciente pediu atendimento humano", conversation.HandoffReason);
    }

    [Fact]
    public async Task ReturnToAssistant_WithoutWho_ShouldThrow()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var handed = await ctx.SendAsync("Quero falar com um atendente");

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ReturnUseCase(ctx).ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, handed.ConversationId, " "));
    }

    [Fact]
    public async Task ReturnToAssistant_FromAnotherClinic_ShouldThrowNotFound()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var handed = await ctx.SendAsync("Quero falar com um atendente");

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            ReturnUseCase(ctx).ExecuteAsync(Guid.NewGuid(), handed.ConversationId, "Recepção"));
    }

    [Fact]
    public async Task SpontaneousCpf_ShouldNeverReachModelOrDatabase()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Seu CPF é 123.456.789-09, certo?");

        var result = await ctx.SendAsync("Meu CPF é 123.456.789-09 e o da minha filha 98765432100");

        Assert.Equal("Meu CPF é [CPF removido] e o da minha filha [CPF removido]", ctx.Model.Calls[0].Messages[^1].Text);
        Assert.Equal("Seu CPF é [CPF removido], certo?", result.Reply);
        var stored = await ctx.MessagesAsync();
        Assert.DoesNotContain(stored, m => m.Content.Contains("123.456") || m.Content.Contains("98765432100"));
        Assert.DoesNotContain(stored, m => m.ContentFingerprint?.Contains("123456") == true);
    }

    [Fact]
    public async Task SpontaneousEmailAndPhone_ShouldBeRedacted()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Anotado.");

        await ctx.SendAsync("Meu e-mail é maria.silva@email.com e meu celular (11) 98888-7777");

        var sent = ctx.Model.Calls[0].Messages[^1].Text;
        Assert.Equal("Meu e-mail é [e-mail removido] e meu celular [telefone removido]", sent);
        Assert.Equal(sent, (await ctx.MessagesAsync())[0].Content);
    }

    [Fact]
    public async Task DeleteConversation_ShouldRemoveMessagesAndExecutions_ButKeepAppointments()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservado.");
        var result = await ctx.SendAsync("Marca terça às 9h");

        await new DeleteConversationUseCase(new ConversationRepository(ctx.Scheduling.Context))
            .ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, result.ConversationId);

        Assert.Empty(await ctx.MessagesAsync());
        Assert.Empty(await ctx.ExecutionsAsync());
        Assert.Empty(ctx.Scheduling.Context.Conversations);
        Assert.Single(await ctx.AppointmentsAsync());
    }

    [Fact]
    public async Task DeleteConversation_FromAnotherClinic_ShouldThrowNotFound()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!");
        var result = await ctx.SendAsync("Oi");

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            new DeleteConversationUseCase(new ConversationRepository(ctx.Scheduling.Context))
                .ExecuteAsync(Guid.NewGuid(), result.ConversationId));
    }

    [Fact]
    public async Task Retention_ShouldDeleteOldAssistantConversations_AndKeepRecentOrWithClinic()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Options.HistoryRetentionDays = 30;
        var withClinic = await ctx.AddContactAsync("+5511777777777");
        var recent = await ctx.AddContactAsync("+5511666666666");

        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi");                                                         // vai vencer
        await ctx.SendAsync("Quero falar com um atendente",
            new AssistantSession(ctx.Scheduling.Clinic.ClinicId, withClinic.ContactId));    // com a clínica

        ctx.Scheduling.Time.Advance(TimeSpan.FromDays(31));
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi", new AssistantSession(ctx.Scheduling.Clinic.ClinicId, recent.ContactId));

        var deleted = await new PurgeConversationHistoryUseCase(
            new ConversationRepository(ctx.Scheduling.Context), ctx.Options, ctx.Scheduling.Time).ExecuteAsync();

        Assert.Equal(1, deleted);
        ctx.Scheduling.Context.ChangeTracker.Clear();
        var remaining = await ctx.Scheduling.Context.Conversations.Select(c => c.ContactId).ToListAsync();
        Assert.Equal(new[] { withClinic.ContactId, recent.ContactId }.Order(), remaining.Order());
    }

    [Fact]
    public async Task Retention_Disabled_ShouldDeleteNothing()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Options.HistoryRetentionDays = 0;
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi");
        ctx.Scheduling.Time.Advance(TimeSpan.FromDays(1000));

        var deleted = await new PurgeConversationHistoryUseCase(
            new ConversationRepository(ctx.Scheduling.Context), ctx.Options, ctx.Scheduling.Time).ExecuteAsync();

        Assert.Equal(0, deleted);
    }
}

public class PersonalDataRedactorTests
{
    [Theory]
    [InlineData("CPF 123.456.789-09", "CPF [CPF removido]")]
    [InlineData("cpf 12345678909.", "cpf [CPF removido].")]
    [InlineData("contato: joao@clinica.com.br", "contato: [e-mail removido]")]
    [InlineData("liga no +55 61 99999-0000", "liga no [telefone removido]")]
    // 11 dígitos sem pontuação podem ser CPF ou celular: sai como CPF, e de qualquer forma não fica no texto.
    [InlineData("liga no 61999990000", "liga no [CPF removido]")]
    [InlineData("liga no 6199999-0000", "liga no [telefone removido]")]
    [InlineData("fixo (61) 3333-4444", "fixo [telefone removido]")]
    public void Redact_ShouldReplacePersonalData(string input, string expected) =>
        Assert.Equal(expected, PersonalDataRedactor.Redact(input));

    [Theory]
    [InlineData("Marca dia 08/12 às 09:00")]
    [InlineData("2026-12-08T09:00")]
    [InlineData("consulta 3f2b8c4e-1234-5678-9abc-def012345678")]
    [InlineData("custa R$ 150,00")]
    public void Redact_ShouldKeepDatesIdsAndPrices(string input) =>
        Assert.Equal(input, PersonalDataRedactor.Redact(input));
}

public class HandoffDetectorTests
{
    [Theory]
    [InlineData("QUERO FALAR COM UM ATENDENTE")]
    [InlineData("estou com uma reação alérgica")]
    [InlineData("saiu pus do local")]
    [InlineData("fiquei insatisfeita com o atendimento")]
    public void Detect_ShouldMatch(string message) =>
        Assert.NotNull(HandoffDetector.Detect(message));

    [Theory]
    [InlineData("Quero marcar uma limpeza de pele")]
    [InlineData("Nós pusemos o nome errado")]
    [InlineData("Qual o endereço?")]
    public void Detect_ShouldNotMatchOrdinaryMessages(string message) =>
        Assert.Null(HandoffDetector.Detect(message));
}
