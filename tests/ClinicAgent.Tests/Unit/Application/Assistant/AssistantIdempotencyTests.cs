using System.Text.Json;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// Idempotência, concorrência e operações com resultado desconhecido.
public class AssistantIdempotencyTests
{
    private static string Json(object? value) => JsonSerializer.Serialize(value);

    [Fact]
    public async Task ToolSucceeded_ThenModelFailed_ShouldReplyFromPersistedResult_WithoutError()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Throw(new HttpRequestException("caiu"));

        var result = await ctx.SendAsync("Pode marcar terça às 9h", messageId: "m1");

        Assert.StartsWith("Reservei o horário de 08/12/2026 às 09:00.", result.Reply);
        Assert.EndsWith(RecoveryReply.Closing, result.Reply);
        Assert.Single(await ctx.AppointmentsAsync());
        Assert.Equal(ToolExecutionStatus.Succeeded, Assert.Single(await ctx.ExecutionsAsync()).Status);

        var messages = await ctx.MessagesAsync();
        Assert.Equal(TurnStatus.Answered, messages[0].TurnStatus);
        Assert.Equal(result.Reply, messages[1].Content);
    }

    [Fact]
    public async Task ToolSucceeded_ThenModelFailed_RetryWithSameMessageId_ShouldNotBookAgain()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Throw(new HttpRequestException("caiu"));

        var first = await ctx.SendAsync("Pode marcar terça às 9h", messageId: "m1");
        var retry = await ctx.SendAsync("Pode marcar terça às 9h", messageId: "m1");

        Assert.True(retry.Duplicate);
        Assert.Equal(first.Reply, retry.Reply);
        Assert.Equal(2, ctx.Model.Calls.Count);
        Assert.Single(await ctx.AppointmentsAsync());
    }

    [Fact]
    public async Task SameOperationTwiceInOneTurn_ShouldRunOnce_AndReturnStoredResult()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTools(("MarcarConsulta", ctx.BookArguments()), ("MarcarConsulta", ctx.BookArguments()))
            .Reply("Reservado.");

        await ctx.SendAsync("Pode marcar terça às 9h");

        Assert.Single(await ctx.AppointmentsAsync());
        Assert.Single(await ctx.ExecutionsAsync());
        var results = ctx.Model.ToolResultsInLastCall().Select(r => Json(r.Result)).ToList();
        Assert.Equal(2, results.Count);
        Assert.Equal(results[0], results[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // mesmo com o FunctionInvokingChatClient liberado para chamadas em paralelo
    public async Task TwoChangingOperationsInOneResponse_ShouldEachUseItsOwnKey(bool concurrentTools)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model
            .CallTools(("MarcarConsulta", ctx.BookArguments(9)), ("MarcarConsulta", ctx.BookArguments(14)))
            .Reply("Reservei os dois horários.");

        await ctx.CreateUseCase(concurrentTools: concurrentTools).ExecuteAsync(ctx.Session, "Marca terça às 9h e às 14h");

        var executions = await ctx.ExecutionsAsync();
        var appointments = await ctx.AppointmentsAsync();
        Assert.Equal(2, executions.Count);
        Assert.Equal(2, appointments.Count);
        Assert.All(executions, e => Assert.Equal(ToolExecutionStatus.Succeeded, e.Status));
        Assert.NotEqual(executions[0].IdempotencyKey, executions[1].IdempotencyKey);

        // Cada consulta guarda a chave da própria chamada (o resultado gravado aponta para ela).
        foreach (var appointment in appointments)
        {
            var execution = Assert.Single(executions, e => e.ResultJson!.Contains(appointment.AppointmentId.ToString()));
            Assert.Equal(execution.IdempotencyKey, appointment.IdempotencyKey);
        }
    }

    [Fact]
    public async Task Guard_ShouldRunOneCallAtATime_AndGiveEachCallItsOwnKey()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi");
        var conversation = await ctx.ConversationAsync();
        var turn = (await ctx.MessagesAsync())[0];

        var running = 0;
        var maxRunning = 0;
        var keysSeen = new System.Collections.Concurrent.ConcurrentBag<string?>();

        // Ferramenta lenta: se duas chamadas entrassem juntas, se sobreporiam durante o Delay.
        var slow = Microsoft.Extensions.AI.AIFunctionFactory.Create(
            async (Microsoft.Extensions.AI.AIFunctionArguments arguments) =>
            {
                var now = Interlocked.Increment(ref running);
                maxRunning = Math.Max(maxRunning, now);
                keysSeen.Add(ToolExecutionGuard.ReadIdempotencyKey(arguments));
                await Task.Delay(50);
                Interlocked.Decrement(ref running);
                return ToolResult<string>.Ok("feito");
            },
            name: "CancelarConsulta");

        var repository = new ConversationRepository(ctx.Scheduling.Context);
        var guard = new ToolExecutionGuard(
            conversation, turn.MessageId, repository, repository,
            AssistantTestContext.Reconciler(ctx.Scheduling),
            ctx.Scheduling.Time);

        Microsoft.Extensions.AI.AIFunctionArguments Args(Guid id) => new() { ["appointmentId"] = id.ToString() };

        await Task.WhenAll(
            guard.InvokeAsync(slow, Args(Guid.NewGuid()), CancellationToken.None),
            guard.InvokeAsync(slow, Args(Guid.NewGuid()), CancellationToken.None));

        Assert.Equal(1, maxRunning);
        var executions = await ctx.ExecutionsAsync();
        Assert.Equal(2, executions.Count);
        Assert.Equal(executions.Select(e => e.IdempotencyKey).Order(), keysSeen.Order());
    }

    [Fact]
    public async Task IdempotencyKey_ShouldTravelPerCall_NotAsSharedStateOrModelParameter()
    {
        // SchedulingTools não tem propriedade que possa ser alterada entre chamadas.
        Assert.DoesNotContain(typeof(SchedulingTools).GetProperties(), p => p.CanWrite);

        // O parâmetro que recebe a chave não aparece para o modelo.
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.Scheduling.BookAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi");

        var tools = ctx.Model.Calls[0].Options!.Tools!.OfType<Microsoft.Extensions.AI.AIFunction>().ToList();
        foreach (var name in new[] { "MarcarConsulta", "RemarcarConsulta" })
        {
            var schema = tools.Single(t => t.Name == name).JsonSchema.GetRawText();
            Assert.DoesNotContain("arguments", schema);
            Assert.DoesNotContain("idempotency", schema, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task RecordFailsAfterOperation_ShouldVerifyRealStateImmediately()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h.");

        // 1ª gravação = Started; 2ª = Succeeded (falha); 3ª = resultado da verificação.
        var result = await ctx.CreateUseCase(decorateExecutions: r => new FailingExecutionRepository(r, 2))
            .ExecuteAsync(ctx.Session, "Pode marcar terça às 9h");

        Assert.Equal("Reservei terça às 9h.", result.Reply);
        Assert.Single(await ctx.AppointmentsAsync());
        var execution = Assert.Single(await ctx.ExecutionsAsync());
        Assert.Equal(ToolExecutionStatus.Succeeded, execution.Status);
    }

    [Fact]
    public async Task UnknownOutcome_ThatCannotBeVerified_ShouldHandOff_AndBeResolvedLaterWithoutRepeating()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("não deve aparecer");

        // Nem o registro nem a verificação conseguem gravar.
        var result = await ctx.CreateUseCase(decorateExecutions: r => new FailingExecutionRepository(r, 2, 3))
            .ExecuteAsync(ctx.Session, "Pode marcar terça às 9h");

        Assert.Equal(HandleChatMessageUseCase.UnknownOutcomeReply, result.Reply);
        Assert.Equal(ConversationStatus.Human, result.Status);
        Assert.Equal(HandleChatMessageUseCase.UnknownOutcomeReason, (await ctx.ConversationAsync()).HandoffReason);
        Assert.Equal(ToolExecutionStatus.Started, Assert.Single(await ctx.ExecutionsAsync()).Status);
        Assert.Single(await ctx.AppointmentsAsync());

        // A clínica devolve; na próxima mensagem, o registro é verificado e nada é repetido.
        await new ReturnConversationToAssistantUseCase(new ConversationRepository(ctx.Scheduling.Context), ctx.Scheduling.Time)
            .ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, result.ConversationId, "Recepção");
        ctx.Model.Reply("Sua reserva está feita.");

        await ctx.SendAsync("E aí, ficou marcado?");

        Assert.Equal(ToolExecutionStatus.Succeeded, Assert.Single(await ctx.ExecutionsAsync()).Status);
        Assert.Single(await ctx.AppointmentsAsync());
    }

    // Estado deixado por uma requisição que caiu no meio: turno Processing e operação Started.
    private static async Task<(Conversation Conversation, ConversationMessage Turn, ToolExecution Execution)> SimulateCrashAsync(
        AssistantTestContext ctx, string text, string toolName, Guid? targetAppointmentId = null)
    {
        var s = ctx.Scheduling;
        var now = s.Time.GetUtcNow().UtcDateTime;
        var conversation = new Conversation(s.Clinic.ClinicId, s.Contact.ContactId, now);
        var turn = new ConversationMessage(conversation.ConversationId, 1, MessageRole.Patient, text, now, "m1",
            AssistantTestContext.Fingerprint.Compute(text));
        conversation.StartProcessing(turn.MessageId, now);
        var execution = new ToolExecution(conversation.ConversationId, turn.MessageId, toolName, new string('a', 64), targetAppointmentId, now);

        s.Context.AddRange(conversation, turn, execution);
        await s.Context.SaveChangesAsync();
        return (conversation, turn, execution);
    }

    [Fact]
    public async Task CrashAfterBooking_RetryAfterLease_ShouldReplyFromVerifiedState_WithoutCallingModel()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var (_, _, execution) = await SimulateCrashAsync(ctx, "Marca terça às 9h", "MarcarConsulta");

        // A operação chegou a ser gravada (a consulta tem a chave), mas o registro ficou em Started.
        var s = ctx.Scheduling;
        await s.Book.ExecuteAsync(new BookAppointmentCommand(
            s.Patient.PatientId, s.Contact.ContactId, s.Professional.ProfessionalId, s.Service.ServiceId,
            SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9), execution.IdempotencyKey));
        s.Time.Advance(ctx.Options.TurnLease + TimeSpan.FromSeconds(1));

        var result = await ctx.SendAsync("Marca terça às 9h", messageId: "m1");

        Assert.StartsWith("Reservei o horário de 08/12/2026 às 09:00.", result.Reply);
        Assert.Empty(ctx.Model.Calls);
        Assert.Single(await ctx.AppointmentsAsync());
        Assert.Equal(ToolExecutionStatus.Succeeded, Assert.Single(await ctx.ExecutionsAsync()).Status);
        Assert.Equal(TurnStatus.Answered, (await ctx.MessagesAsync())[0].TurnStatus);
    }

    [Fact]
    public async Task CrashBeforeBooking_RetryAfterLease_ShouldMarkNotExecuted_AndOnlyThenRunModelAgain()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await SimulateCrashAsync(ctx, "Marca terça às 9h", "MarcarConsulta");
        ctx.Scheduling.Time.Advance(ctx.Options.TurnLease + TimeSpan.FromSeconds(1));
        ctx.Model.Reply("Quer que eu tente reservar de novo?");

        var result = await ctx.SendAsync("Marca terça às 9h", messageId: "m1");

        Assert.Equal("Quer que eu tente reservar de novo?", result.Reply);
        Assert.Equal(ToolExecutionStatus.NotExecuted, Assert.Single(await ctx.ExecutionsAsync()).Status);
        Assert.Empty(await ctx.AppointmentsAsync());
        Assert.Equal(2, (await ctx.MessagesAsync()).Count);
    }

    [Fact]
    public async Task CrashWithUnverifiableState_ShouldHandOffWithoutRepeating()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var original = await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 10));
        await ctx.Scheduling.Reschedule.ExecuteAsync(
            original.AppointmentId, ctx.Scheduling.Contact.ContactId, SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 14));

        // Confirmar uma consulta que hoje está Rescheduled: não dá para saber se a confirmação aconteceu.
        await SimulateCrashAsync(ctx, "Confirmo", "ConfirmarConsulta", original.AppointmentId);
        ctx.Scheduling.Time.Advance(ctx.Options.TurnLease + TimeSpan.FromSeconds(1));

        var result = await ctx.SendAsync("Confirmo", messageId: "m1");

        Assert.Equal(HandleChatMessageUseCase.UnknownOutcomeReply, result.Reply);
        Assert.Equal(ConversationStatus.Human, result.Status);
        Assert.Empty(ctx.Model.Calls);
        Assert.Equal(ToolExecutionStatus.Unknown, Assert.Single(await ctx.ExecutionsAsync()).Status);
    }

    [Fact]
    public async Task RetryWithinLease_ShouldBeRejectedAsInProgress()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await SimulateCrashAsync(ctx, "Marca terça às 9h", "MarcarConsulta");

        await Assert.ThrowsAsync<ConversationConflictException>(() => ctx.SendAsync("Marca terça às 9h", messageId: "m1"));
        await Assert.ThrowsAsync<ConversationConflictException>(() => ctx.SendAsync("Outra coisa"));

        Assert.Empty(ctx.Model.Calls);
        Assert.Equal(ToolExecutionStatus.Started, Assert.Single(await ctx.ExecutionsAsync()).Status);
    }

    [Fact]
    public async Task MessageArrivingWhileAnotherIsBeingAnswered_ShouldBeRejected()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi");

        await using var other = ctx.Scheduling.WithNewContext();
        Exception? secondError = null;

        ctx.Model.Run(async () =>
        {
            secondError = await Record.ExceptionAsync(() =>
                ctx.CreateUseCase(other).ExecuteAsync(ctx.Session, "Segunda mensagem"));
        }, "Resposta da primeira.");

        var first = await ctx.SendAsync("Primeira mensagem");

        Assert.Equal("Resposta da primeira.", first.Reply);
        Assert.IsType<ConversationConflictException>(secondError);
        Assert.Equal(4, (await ctx.MessagesAsync()).Count);
    }

    [Fact]
    public async Task TwoMessagesClaimingTheConversationAtTheSameTime_OnlyOneShouldPass()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!").Reply("Resposta da segunda.");
        await ctx.SendAsync("Oi");

        await using var other = ctx.Scheduling.WithNewContext();

        // A primeira lê a conversa; antes de reservar, a segunda passa inteira.
        var racing = ctx.CreateUseCase(decorateConversations: r => new BeforeClaimRepository(r, () =>
            ctx.CreateUseCase(other).ExecuteAsync(ctx.Session, "Segunda")));

        await Assert.ThrowsAsync<ConversationConflictException>(() => racing.ExecuteAsync(ctx.Session, "Primeira"));

        Assert.Equal(["Oi", "Olá!", "Segunda", "Resposta da segunda."], (await ctx.MessagesAsync()).Select(m => m.Content));
    }

    [Fact]
    public async Task ConfirmedAppointment_ShouldUseDeterministicCalendarEventId()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();

        var appointment = await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));

        var eventId = CalendarEventIds.ForAppointment(appointment.AppointmentId);
        Assert.Equal(eventId, appointment.GoogleEventId);
        Assert.Equal(eventId, Assert.Single(ctx.Scheduling.Calendar.Events).Key);
        Assert.Matches("^[a-v0-9]{5,1024}$", eventId);
    }
}
