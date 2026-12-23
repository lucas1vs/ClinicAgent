using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Tests.Unit.Application.Scheduling;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// O modelo real erra: diz que marcou sem marcar, ou troca o horário. A resposta só afirma o que está no banco.
public class SchedulingClaimsTests
{
    [Theory]
    [InlineData("Sua consulta está confirmada para amanhã às 10h.")]
    [InlineData("Pronto! Sua consulta com a Dra. Ana foi marcada para 08/12 às 10:00.")]
    [InlineData("Marquei sua limpeza de pele para terça.")]
    [InlineData("Reservado!")]
    [InlineData("Sua consulta foi cancelada com sucesso.")]
    [InlineData("Consulta remarcada para quarta às 15h.")]
    [InlineData("Seu horário já está reservado.")]
    [InlineData("Vi que você tem uma limpeza de pele agendada para amanhã às 10h.")]
    public async Task ClaimWithoutOperation_ShouldBeReplacedByTheFacts(string claim)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply($"Olá, Maria. {claim}");

        var result = await ctx.SendAsync("Confirmo");

        Assert.DoesNotContain(claim, result.Reply);
        Assert.Contains(SchedulingClaims.NothingDone, result.Reply);
        Assert.Contains(SchedulingClaims.NoAppointments, result.Reply);
        Assert.Empty(await ctx.AppointmentsAsync());
    }

    [Theory]
    [InlineData("Sua consulta ainda não foi confirmada.")]
    [InlineData("Posso deixar sua consulta marcada para terça às 9h?")]
    [InlineData("Quando a consulta for confirmada, você recebe um lembrete.")]
    [InlineData("A consulta precisa ser confirmada em até 30 minutos.")]
    [InlineData("Você não tem consultas marcadas.")]
    [InlineData("Esse horário já está reservado para outra pessoa.")]
    [InlineData("Temos horários às 9h e às 10h. Qual você prefere?")]
    [InlineData("Vou verificar as consultas marcadas.")]
    public async Task SentencesThatDoNotClaimAnOperation_ShouldBeKept(string text)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply(text);

        Assert.Equal(text, (await ctx.SendAsync("Oi")).Reply);
    }

    [Fact]
    public async Task ConfirmationClaim_WithOnlyAHold_ShouldSayItStillNeedsConfirming()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Sua consulta está confirmada para terça às 9h!");

        var booked = await ctx.SendAsync("Quero terça às 9h");

        Assert.StartsWith("Reservei o horário de 08/12/2026 às 09:00.", booked.Reply);
        Assert.DoesNotContain("confirmada", booked.Reply);

        // Na mensagem seguinte o modelo esquece a ferramenta e só diz que confirmou.
        ctx.Model.Reply("Sua consulta está confirmada para terça às 9h!");
        var claimed = await ctx.SendAsync("Confirmo");

        Assert.Contains(SchedulingClaims.NothingDone, claimed.Reply);
        Assert.Contains("Limpeza de pele, 08/12/2026 às 09:00: reservada, falta confirmar.", claimed.Reply);
        Assert.Equal(AppointmentStatus.Pending, Assert.Single(await ctx.AppointmentsAsync()).Status);
    }

    [Theory]
    [InlineData("Reservei terça às 11h.")]
    [InlineData("Reservei quarta-feira às 9h.")]
    [InlineData("Reservei o dia 09/12 às 9h.")]
    public async Task WrongTimeInTheClaim_ShouldBeReplacedByTheRecordedTime(string claim)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply($"{claim} Posso ajudar em algo mais?");

        var result = await ctx.SendAsync("Quero terça às 9h");

        Assert.StartsWith("Reservei o horário de 08/12/2026 às 09:00.", result.Reply);
        Assert.DoesNotContain(claim, result.Reply);
        Assert.EndsWith("Posso ajudar em algo mais?", result.Reply);
    }

    [Fact]
    public async Task ExistingConfirmedAppointment_ShouldAllowSayingItIsConfirmed_OnlyWithItsTime()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));
        ctx.Model.Reply("Sua consulta está confirmada para terça às 9h.").Reply("Sua consulta está confirmada para terça às 15h.");

        Assert.Equal("Sua consulta está confirmada para terça às 9h.", (await ctx.SendAsync("Minha consulta está certa?")).Reply);

        var wrong = await ctx.SendAsync("Que horas mesmo?");
        Assert.DoesNotContain("15h", wrong.Reply);
        Assert.Contains("08/12/2026 às 09:00: confirmada.", wrong.Reply);
    }

    [Fact]
    public async Task EmptyTextAfterAnOperation_ShouldTellWhatWasDone_AndNotAskToRepeat()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("");

        var result = await ctx.SendAsync("Quero terça às 9h");

        Assert.StartsWith("Reservei o horário de 08/12/2026 às 09:00.", result.Reply);
        Assert.DoesNotContain(HandleChatMessageUseCase.FallbackReply, result.Reply);
        Assert.Single(await ctx.AppointmentsAsync());
    }

    [Theory]
    [InlineData("Reservei terça às 9h. Confirme quando chegar na clínica.", true)]
    [InlineData("Reservei terça às 9h. Responda \"confirmo\" em até 30 minutos.", false)]
    public async Task InstructionToConfirmLater_ShouldCarryTheDeadline(string text, bool added)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply(text);

        var result = await ctx.SendAsync("Pode marcar");

        Assert.Equal(added ? $"{text}\n\n{SchedulingClaims.HoldReminder}" : text, result.Reply);
    }

    [Fact]
    public async Task ConfirmingInTheSameMessageAsTheBooking_ShouldWaitForThePatient()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var confirm = new Dictionary<string, object?> { ["appointmentId"] = "consulta-1" };
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).CallTool("ConfirmarConsulta", confirm)
            .Reply("Sua consulta está confirmada para terça às 9h.");

        var booked = await ctx.SendAsync("Pode marcar");

        Assert.Equal($"Reservei o horário de 08/12/2026 às 09:00. {SchedulingClaims.HoldReminder}", booked.Reply);
        Assert.Equal(AppointmentStatus.Pending, Assert.Single(await ctx.AppointmentsAsync()).Status);

        ctx.Model.CallTool("ListarMinhasConsultas").CallTool("ConfirmarConsulta", confirm)
            .Reply("Sua consulta está confirmada para terça às 9h.");

        Assert.Equal("Sua consulta está confirmada para terça às 9h.", (await ctx.SendAsync("Confirmo")).Reply);
        Assert.Equal(AppointmentStatus.Confirmed, Assert.Single(await ctx.AppointmentsAsync()).Status);
    }

    [Fact]
    public async Task TwoOperationsOfTheSameKind_ShouldBothBeTold()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments())
            .CallTool("MarcarConsulta", ctx.BookArguments(11))
            .Reply("Reservei terça às 9h.");

        var result = await ctx.SendAsync("Pode marcar");

        Assert.Contains("Reservei o horário de 08/12/2026 às 09:00.", result.Reply);
        Assert.Contains("Reservei o horário de 08/12/2026 às 11:00.", result.Reply);
        Assert.Equal(2, (await ctx.AppointmentsAsync()).Count);
    }

    [Fact]
    public async Task SystemFacts_ShouldNotGoBackToTheModel_NorBeCopiedByIt()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Sua consulta foi confirmada. Quer mais alguma coisa?");
        Assert.Contains(SchedulingClaims.NoAppointments, (await ctx.SendAsync("Oi")).Reply);

        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments())
            .Reply($"Reservei terça às 9h. {SchedulingClaims.NothingDone} {SchedulingClaims.NoAppointments}");
        var booked = await ctx.SendAsync("Pode marcar");

        Assert.Equal("Quer mais alguma coisa?", ctx.Model.Calls[^1].Messages[2].Text);
        Assert.Equal("Reservei terça às 9h.", booked.Reply);
    }

    [Fact]
    public async Task ClaimWithoutTheTool_ShouldGetOneSecondChance()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Reservei terça às 9h.").CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");

        var result = await ctx.SendAsync("Sim, pode marcar");

        Assert.Equal("Reservei terça às 9h. Confirma?", result.Reply);
        Assert.Equal(AppointmentStatus.Pending, Assert.Single(await ctx.AppointmentsAsync()).Status);
        Assert.Equal(HandleChatMessageUseCase.CorrectionMessage, ctx.Model.Calls[1].Messages[^1].Text);

        // O aviso é interno: não fica na conversa.
        ctx.Model.Reply("Certo.");
        await ctx.SendAsync("Obrigada");
        Assert.DoesNotContain(ctx.Model.Calls[^1].Messages, m => m.Text == HandleChatMessageUseCase.CorrectionMessage);
    }

    [Fact]
    public async Task RejectedArguments_WhenTheModelGivesUp_ShouldGetOneSecondChance()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var invented = ctx.BookArguments();
        invented["patientId"] = "maria-123";
        ctx.Model.CallTool("MarcarConsulta", invented).Reply("Posso reservar?")
            .CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");

        Assert.Equal("Reservei terça às 9h. Confirma?", (await ctx.SendAsync("Sim, pode marcar")).Reply);
        Assert.Single(await ctx.AppointmentsAsync());
    }

    [Fact]
    public async Task SecondChance_ShouldHappenOnlyOnce_AndNeverAfterAnOperation()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Reservei terça às 9h.").Reply("Reservei terça às 9h.").Reply("não deve ser usada");

        Assert.Contains(SchedulingClaims.NothingDone, (await ctx.SendAsync("Sim, pode marcar")).Reply);
        Assert.Equal(2, ctx.Model.Calls.Count);

        await using var booked = await AssistantTestContext.CreateAsync();
        booked.Model.CallTool("MarcarConsulta", booked.BookArguments()).Reply("Sua consulta está confirmada.").Reply("não deve ser usada");

        Assert.StartsWith("Reservei o horário de 08/12/2026 às 09:00.", (await booked.SendAsync("Sim, pode marcar")).Reply);
        Assert.Equal(2, booked.Model.Calls.Count);
    }
}
