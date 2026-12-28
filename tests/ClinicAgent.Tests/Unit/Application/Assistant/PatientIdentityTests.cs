using System.Text.Json;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// O modelo falso faz o pior: ignora o prompt e manda um id válido de um homônimo. Quem impede é o backend, e o que se
// confere é o banco e o Google Agenda, não a resposta.
public class PatientIdentityTests
{
    private static readonly DateTime Tuesday9 = SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9);
    private static readonly DateTime Tuesday14 = SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 14);

    private static Dictionary<string, object?> Book(object patient, int hour = 9) => new()
    {
        ["patientId"] = patient.ToString(), ["professionalId"] = "profissional-1", ["serviceId"] = "servico-1",
        ["inicio"] = $"2026-12-08T{hour:00}:00"
    };

    private static BookAppointmentCommand Command(AssistantTestContext ctx, Patient patient) => new(
        patient.PatientId, ctx.Scheduling.Contact.ContactId, ctx.Scheduling.Professional.ProfessionalId,
        ctx.Scheduling.Service.ServiceId, Tuesday9);

    private static string LastResult(AssistantTestContext ctx) =>
        ((JsonElement)ctx.Model.ToolResultsInLastCall().Last().Result!).GetProperty("error").GetString()!;

    private static async Task AssertNothingHappenedAsync(AssistantTestContext ctx)
    {
        Assert.Empty(await ctx.AppointmentsAsync());
        Assert.Equal(0, ctx.Scheduling.Calendar.Calls);
        Assert.Empty(ctx.Scheduling.Calendar.Events);
    }

    [Theory]
    [InlineData("paciente-1", "É para o João, terça às 9h")]
    [InlineData("paciente-2", "É para o João, terça às 9h")]
    [InlineData("paciente-1", "É para o João Pereira, terça às 9h")] // o nome inteiro também serve para os dois
    [InlineData("paciente-2", "É para o João Pereira, terça às 9h")]
    public async Task IdenticalNames_WhicheverTheModelChooses_ShouldNotBook(string chosen, string message)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var joaos = new[] { await ctx.AddPatientAsync("João", "Pereira"), await ctx.AddPatientAsync("João", "Pereira") };
        ctx.Model.CallTool("MarcarConsulta", Book(chosen)).Reply("Reservei para o João, terça às 9h!");

        var result = await ctx.SendAsync(message);

        await AssertNothingHappenedAsync(ctx);
        Assert.Matches($"{chosen} e |e {chosen} ", ctx.Model.Calls[0].Messages[0].Text); // era mesmo um dos dois
        Assert.Equal(PatientIdentity.IndistinguishableMessage, LastResult(ctx));
        Assert.Equal(ToolExecutionStatus.Failed, Assert.Single(await ctx.ExecutionsAsync()).Status);

        // O texto falso do modelo não chega ao paciente, e a recepção assume.
        Assert.Equal((HandleChatMessageUseCase.PatientNotIdentifiedReply, true, ConversationStatus.Human),
            (result.Reply, result.HandedOffNow, result.Status));
        Assert.Equal(HandleChatMessageUseCase.PatientNotIdentifiedReason, (await ctx.ConversationAsync()).HandoffReason);
        Assert.All(joaos, joao => Assert.DoesNotContain(joao.PatientId.ToString(), LastResult(ctx)));
        Assert.DoesNotContain("Pereira", LastResult(ctx) + result.Reply);
    }

    [Theory]
    [InlineData("João", "Pereira", "JOAO", "PEREIRA")]
    [InlineData("João", "Pereira", " joão ", "  Pereira ")]
    [InlineData("João", "da Silva", "João", "Silva")]
    [InlineData("João Pedro", "Lima", "João", "Pedro  Lima")]
    public async Task EquivalentNames_ShouldCountAsIdentical(string firstA, string lastA, string firstB, string lastB)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var a = await ctx.AddPatientAsync(firstA, lastA);
        var b = await ctx.AddPatientAsync(firstB, lastB);

        foreach (var patient in new[] { a, b })
        {
            // Nem dizer que o paciente foi citado resolve: o nome é o mesmo.
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.Scheduling.Book.ExecuteAsync(
                Command(ctx, patient) with { CitedPatients = [patient.PatientId] }));
            Assert.Equal(PatientIdentity.IndistinguishableMessage, error.Message);
        }

        await AssertNothingHappenedAsync(ctx);
    }

    [Fact]
    public async Task RepeatingTheAmbiguousAttempt_ShouldNeverHaveAnEffect()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("João", "Pereira");
        ctx.Model
            .CallTool("MarcarConsulta", Book("paciente-1")).CallTool("MarcarConsulta", Book("paciente-1"))
            .CallTool("MarcarConsulta", Book("paciente-2")).CallTool("MarcarConsulta", Book("paciente-2", 14))
            .Reply("Pronto.");

        var first = await ctx.SendAsync("É para o João", messageId: "m1");
        var calls = ctx.Model.Calls.Count;
        var repeated = await ctx.SendAsync("É para o João", messageId: "m1");
        var insisted = await ctx.SendAsync("Pode marcar", messageId: "m2");

        await AssertNothingHappenedAsync(ctx);
        Assert.Equal(first.Reply, repeated.Reply);
        Assert.Null(insisted.Reply); // a conversa está com a clínica
        Assert.Equal(calls, ctx.Model.Calls.Count);
        Assert.NotEmpty(await ctx.ExecutionsAsync());
        Assert.All(await ctx.ExecutionsAsync(), e => Assert.Equal(ToolExecutionStatus.Failed, e.Status));
    }

    [Fact]
    public async Task ModelFailingAfterTheBlock_ShouldStillHandOff()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("João", "Pereira");
        ctx.Model.CallTool("MarcarConsulta", Book("paciente-1")).Throw(new HttpRequestException("fora do ar"));

        var result = await ctx.SendAsync("É para o João");

        await AssertNothingHappenedAsync(ctx);
        Assert.Single(await ctx.ExecutionsAsync());
        Assert.Equal((HandleChatMessageUseCase.PatientNotIdentifiedReply, ConversationStatus.Human), (result.Reply, result.Status));
    }

    // Pedido claro para um nome repetido: vai para a clínica sem gastar o modelo, que não teria como resolver.
    [Theory]
    [InlineData("Quero marcar para o João", true)]
    [InlineData("Pode agendar uma limpeza pro joao pereira amanhã?", true)]
    [InlineData("O João Pereira precisa de uma limpeza", false)] // sem pedido claro, o modelo atende
    [InlineData("Quero marcar para a Maria", false)]
    [InlineData("Quero marcar para o João Costa", false)]
    [InlineData("Quero marcar uma limpeza", false)]
    public async Task ClearRequestForIdenticalNames_ShouldGoStraightToTheClinic(string message, bool handedOff)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("Maria", "Souza");

        if (message.Contains("Costa"))
            await ctx.AddPatientAsync("João", "Costa");

        ctx.Model.Reply("Qual serviço?");

        var result = await ctx.SendAsync(message);

        await AssertNothingHappenedAsync(ctx);
        Assert.Equal(handedOff ? 0 : 1, ctx.Model.Calls.Count);
        Assert.Equal(handedOff ? HandleChatMessageUseCase.PatientNotIdentifiedReply : "Qual serviço?", result.Reply);
        Assert.Equal(handedOff ? ConversationStatus.Human : ConversationStatus.Assistant, result.Status);
    }

    [Fact]
    public async Task IdenticalNameGivenInTheNextMessage_ShouldGoToTheClinic()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("João", "Pereira");
        ctx.Model.Reply("Para quem é a consulta?");

        await ctx.SendAsync("Quero marcar uma limpeza");
        var result = await ctx.SendAsync("É para o João");

        await AssertNothingHappenedAsync(ctx);
        Assert.Single(ctx.Model.Calls);
        Assert.Equal((HandleChatMessageUseCase.PatientNotIdentifiedReply, ConversationStatus.Human), (result.Reply, result.Status));
    }

    // Aconteceu com o modelo real: consultou horários até estourar o tempo. Mandar de novo daria no mesmo.
    [Fact]
    public async Task ModelTimingOut_WithIdenticalNames_ShouldHandOffInsteadOfAskingToRetry()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("João", "Pereira");
        ctx.Model.Throw(new OperationCanceledException());

        var result = await ctx.SendAsync("O João precisa de uma limpeza amanhã");

        await AssertNothingHappenedAsync(ctx);
        Assert.Equal((HandleChatMessageUseCase.PatientNotIdentifiedReply, ConversationStatus.Human), (result.Reply, result.Status));
    }

    // João Silva e João Costa: dá para diferenciar, mas só se o paciente disser de quem fala.
    [Theory]
    [InlineData("Marca para o João terça às 9h", null)]
    [InlineData("Para o João, a partir das 9h. Pode ser outro dia?", null)]
    [InlineData("É para o João Pereira", null)] // ninguém com esse sobrenome
    [InlineData("É para o João Costa", "Costa")]
    [InlineData("é pro joao costa", "Costa")]
    [InlineData("Para o João C.", "Costa")] // como o assistente oferece
    [InlineData("Para o João S.", "Silva")]
    [InlineData("É o Costa", "Costa")]
    public async Task Namesakes_ShouldBookOnlyForTheOneThePatientNamed(string message, string? named)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var patients = new[] { await ctx.AddPatientAsync("João", "Silva"), await ctx.AddPatientAsync("João", "Costa") };

        // O modelo tenta os dois: primeiro o errado.
        foreach (var patient in patients.OrderBy(p => p.LastName == named))
            ctx.Model.CallTool("MarcarConsulta", Book(patient.PatientId, patient.LastName == named ? 9 : 14));

        ctx.Model.Reply("Certo.");

        var result = await ctx.SendAsync(message);

        // Ninguém identificado: a recepção assume. Escolha errada do modelo: ele ainda pode acertar.
        Assert.Equal(named is null ? ConversationStatus.Human : ConversationStatus.Assistant, result.Status);
        Assert.Contains(named is null ? PatientIdentity.NotIdentifiedMessage : PatientIdentity.AnotherPatientMessage,
            ctx.Model.ToolResultsInLastCall().Select(r => ((JsonElement)r.Result!).TryGetProperty("error", out var e) ? e.GetString() : null));

        if (named is null)
            await AssertNothingHappenedAsync(ctx);
        else
            Assert.Equal((patients.Single(p => p.LastName == named).PatientId, AppointmentStatus.Pending),
                (await ctx.AppointmentsAsync()).Select(a => (a.PatientId, a.Status)).Single());
    }

    [Fact]
    public async Task Namesakes_AfterThePatientAnswers_ShouldBook()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        var costa = await ctx.AddPatientAsync("João", "Costa");
        ctx.Model.Reply("João S. ou João C.?")
            .CallTool("MarcarConsulta", Book(costa.PatientId)).Reply("Reservei terça às 9h. Confirma?");

        await ctx.SendAsync("Marca para o João terça às 9h");
        await AssertNothingHappenedAsync(ctx);
        await ctx.SendAsync("João C.");

        Assert.Equal(costa.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
    }

    [Fact]
    public async Task Namesakes_ShouldFollowTheLastOneThePatientNamed()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var silva = await ctx.AddPatientAsync("João", "Silva");
        var costa = await ctx.AddPatientAsync("João", "Costa");
        ctx.Model.Reply("Certo.").CallTool("MarcarConsulta", Book(silva.PatientId)).CallTool("MarcarConsulta", Book(costa.PatientId, 14))
            .Reply("Reservei.");

        await ctx.SendAsync("Quero marcar para o João Silva");
        await ctx.SendAsync("Aliás, é para o João Costa");

        Assert.Equal(costa.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
    }

    // A mensagem não aponta um só: o modelo não pode marcar para nenhum dos dois, e a recepção assume.
    [Theory]
    [InlineData("Quero marcar uma consulta para o João Silva, não para o João Costa.", "Silva")]
    [InlineData("Quero marcar uma consulta para o João Silva, não para o João Costa.", "Costa")]
    [InlineData("Marca para o João Silva ou para o João Costa", "Silva")]
    [InlineData("Marca para o João Silva ou para o João Costa", "Costa")]
    [InlineData("João Silva não, João Costa", "Silva")]
    [InlineData("O João S. já foi. Agora é o João C.", "Silva")]
    [InlineData("O João Silva já foi atendido, agora quero marcar para o João", "Silva")] // menção incidental
    [InlineData("É o João Silva, não o Costa", "Costa")]
    [InlineData("Não é para o João Costa", "Costa")] // citado só para ser descartado
    [InlineData("n é o joao costa", "Costa")]
    [InlineData("Para o João, mas não o Costa", "Costa")]
    [InlineData("João Costa não", "Costa")]
    [InlineData("É para o João Silva em vez do João Costa", "Costa")]
    [InlineData("Marca para o João Silva e o Costa", "Silva")]
    public async Task AmbiguousMessage_WhicheverTheModelChooses_ShouldNotBook(string message, string chosen)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var patients = new[] { await ctx.AddPatientAsync("João", "Silva"), await ctx.AddPatientAsync("João", "Costa") };
        ctx.Model.CallTool("MarcarConsulta", Book(patients.Single(p => p.LastName == chosen).PatientId)).Reply("Reservei para o João!");

        var result = await ctx.SendAsync(message);

        await AssertNothingHappenedAsync(ctx);
        Assert.Equal(ToolExecutionStatus.Failed, Assert.Single(await ctx.ExecutionsAsync()).Status); // o modelo tentou mesmo
        Assert.Equal(PatientIdentity.NotIdentifiedMessage, LastResult(ctx));
        Assert.Equal((HandleChatMessageUseCase.PatientNotIdentifiedReply, ConversationStatus.Human), (result.Reply, result.Status));
        Assert.DoesNotMatch("João|Silva|Costa", LastResult(ctx) + result.Reply);
    }

    // O assistente perguntou em vez de tentar marcar: a resposta clara resolve, e só para quem foi citado.
    [Theory]
    [InlineData("João Silva", "Silva")]
    [InlineData("É para o João Costa", "Costa")]
    [InlineData("Não, é o João C.", "Costa")]
    [InlineData("Não. É para o João Costa", "Costa")]
    [InlineData("é o Costa", "Costa")]
    public async Task AmbiguousMessage_ThenAClearAnswer_ShouldBookOnlyForThatOne(string answer, string named)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var patients = new[] { await ctx.AddPatientAsync("João", "Silva"), await ctx.AddPatientAsync("João", "Costa") };
        ctx.Model.Reply("Para confirmar: João S. ou João C.?");

        await ctx.SendAsync("Quero marcar para o João Silva, não para o João Costa");
        await AssertNothingHappenedAsync(ctx);

        foreach (var patient in patients.OrderBy(p => p.LastName == named)) // primeiro o errado
            ctx.Model.CallTool("MarcarConsulta", Book(patient.PatientId, patient.LastName == named ? 9 : 14));

        ctx.Model.Reply("Reservei terça às 9h. Confirma?");
        var result = await ctx.SendAsync(answer);

        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.Equal((patients.Single(p => p.LastName == named).PatientId, AppointmentStatus.Pending),
            (await ctx.AppointmentsAsync()).Select(a => (a.PatientId, a.Status)).Single());
        Assert.Equal([ToolExecutionStatus.Succeeded, ToolExecutionStatus.Failed],
            (await ctx.ExecutionsAsync()).Select(e => e.Status).Order());
    }

    [Fact]
    public async Task AmbiguousAttempt_ThenClinicReturnsTheConversation_ShouldBookAfterAClearAnswer()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        var costa = await ctx.AddPatientAsync("João", "Costa");
        ctx.Model.CallTool("MarcarConsulta", Book(costa.PatientId)).Reply("Reservei!");
        await ctx.SendAsync("Quero marcar para o João Silva, não para o João Costa");
        await AssertNothingHappenedAsync(ctx);

        await new ReturnConversationToAssistantUseCase(new ConversationRepository(ctx.Scheduling.Context), ctx.Scheduling.Time)
            .ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, (await ctx.ConversationAsync()).ConversationId, "Recepção");
        ctx.Model.CallTool("MarcarConsulta", Book(costa.PatientId)).Reply("Reservei terça às 9h. Confirma?");
        await ctx.SendAsync("É para o João Costa");

        Assert.Equal(costa.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
    }

    // "N." é a inicial que o assistente oferece, não um "não".
    [Theory]
    [InlineData("É para o João N.", true)]
    [InlineData("n é o joao nunes", false)]
    public async Task InitialN_ShouldNotBeReadAsANegation(string message, bool books)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        var nunes = await ctx.AddPatientAsync("João", "Nunes");
        ctx.Model.CallTool("MarcarConsulta", Book(nunes.PatientId)).Reply("Certo.");

        await ctx.SendAsync(message);

        Assert.Equal(books ? 1 : 0, (await ctx.AppointmentsAsync()).Count);
    }

    // João Costa já foi identificado, mas a conversa mudou depois.
    [Theory]
    [InlineData("Pode marcar terça às 9h", 5, true)]
    [InlineData("Tem outro horário? Se não tiver, pode ser terça às 9h", 5, true)]
    [InlineData("Pode marcar terça às 9h", 180, false)] // citação antiga
    [InlineData("Agora quero marcar para o João", 5, false)] // qual deles?
    [InlineData("Marca para o outro, terça às 9h", 5, false)]
    [InlineData("Não é o Costa", 5, false)]
    [InlineData("Quero marcar para o Silva, terça às 9h", 5, false)]
    [InlineData("Pode ser o Silva ou o Costa", 5, false)]
    [InlineData("Sou a mãe dele, Maria Costa. Pode marcar terça às 9h", 5, true)]
    [InlineData("João Silva ou João Costa, tanto faz", 5, false)]
    public async Task EarlierIdentification_ShouldHoldOnlyWhileNothingContradictsIt(string message, int minutesLater, bool books)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        var costa = await ctx.AddPatientAsync("João", "Costa");
        ctx.Model.Reply("Qual horário?").CallTool("MarcarConsulta", Book(costa.PatientId)).Reply("Certo.");

        await ctx.SendAsync("É para o João Costa");
        ctx.Scheduling.Time.Advance(TimeSpan.FromMinutes(minutesLater));
        await ctx.SendAsync(message);

        if (books)
            Assert.Equal(costa.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
        else
            await AssertNothingHappenedAsync(ctx);
    }

    // A correção chegou, mas o modelo caiu. Ela não pode se perder e deixar valendo a citação anterior.
    [Fact]
    public async Task CorrectionInAFailedMessage_ShouldStillCount()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        var costa = await ctx.AddPatientAsync("João", "Costa");
        ctx.Model.Reply("Qual horário?").Throw(new HttpRequestException("fora do ar"))
            .CallTool("MarcarConsulta", Book(costa.PatientId)).Reply("Reservei.");

        await ctx.SendAsync("É para o João Costa");
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => ctx.SendAsync("Errei, é o João Silva"));
        await ctx.SendAsync("Terça às 9h");

        await AssertNothingHappenedAsync(ctx);
    }

    // A regra do caso de uso não depende de quem leu a conversa: com dois candidatos citados, ninguém está identificado.
    [Fact]
    public async Task TwoCitedCandidates_ShouldBeRefusedByTheUseCase_AndAllowedToStaff()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var silva = await ctx.AddPatientAsync("João", "Silva");
        var costa = await ctx.AddPatientAsync("João", "Costa");
        Guid[] both = [silva.PatientId, costa.PatientId];

        foreach (var patient in new[] { silva, costa })
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ctx.Scheduling.Book.ExecuteAsync(Command(ctx, patient) with { CitedPatients = both }));
            Assert.Equal(PatientIdentity.NotIdentifiedMessage, error.Message);
        }

        await AssertNothingHappenedAsync(ctx);

        // Só a trava impedia: a mesma marcação, escolhida pela equipe, é aceita.
        await ctx.Scheduling.Book.ExecuteAsync(Command(ctx, silva) with { CitedPatients = both, ChosenByStaff = true });
        Assert.Equal(silva.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
    }

    // O nome do pai cabe inteiro no do filho.
    [Theory]
    [InlineData("Marca para o João", null)]
    [InlineData("Marca para o João Pereira", "João")]
    [InlineData("Marca para o João Pedro", "João Pedro")]
    [InlineData("Marca para o João Pedro Pereira", "João Pedro")]
    public async Task ParentAndChildWithSimilarNames_ShouldBeToldApart(string message, string? named)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var patients = new[] { await ctx.AddPatientAsync("João", "Pereira"), await ctx.AddPatientAsync("João Pedro", "Pereira") };

        foreach (var patient in patients.OrderBy(p => p.FirstName == named))
            ctx.Model.CallTool("MarcarConsulta", Book(patient.PatientId, patient.FirstName == named ? 9 : 14));

        ctx.Model.Reply("Certo.");

        await ctx.SendAsync(message);

        Assert.Equal(patients.Where(p => p.FirstName == named).Select(p => p.PatientId),
            (await ctx.AppointmentsAsync()).Select(a => a.PatientId));
    }

    [Theory]
    [InlineData("outro contato")]
    [InlineData("outra clínica")]
    [InlineData("cadastro inativo")]
    public async Task SameNameOutOfReach_ShouldNotBlock(string where)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var s = ctx.Scheduling;
        var joao = await ctx.AddPatientAsync("João", "Pereira");

        if (where == "outro contato")
        {
            await ctx.AddContactWithAppointmentAsync(Tuesday14); // João Pereira, de outro telefone
        }
        else if (where == "outra clínica")
        {
            var clinic = new Clinic("Outra Clínica", "+5511000000001", "Rua B, 200");
            s.Context.Add(clinic);
            await s.Context.SaveChangesAsync();
            await ctx.AddPatientAsync("João", "Pereira", clinic.ClinicId);
        }
        else
        {
            var old = await ctx.AddPatientAsync("João", "Pereira");
            s.Context.Entry(old).Property(p => p.IsActive).CurrentValue = false;
            await s.Context.SaveChangesAsync();
        }

        ctx.Model.CallTool("MarcarConsulta", Book(joao.PatientId)).Reply("Reservei terça às 9h. Confirma?");

        await ctx.SendAsync("Marca para o João terça às 9h");

        Assert.Equal(AppointmentStatus.Pending, (await ctx.AppointmentsAsync()).Single(a => a.PatientId == joao.PatientId).Status);
    }

    // A clínica continua sendo conferida: o id do homônimo de outra clínica não marca nada nesta.
    [Fact]
    public async Task NamesakeOfAnotherClinic_ShouldNotBeBookable()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var clinic = new Clinic("Outra Clínica", "+5511000000001", "Rua B, 200");
        ctx.Scheduling.Context.Add(clinic);
        await ctx.Scheduling.Context.SaveChangesAsync();
        await ctx.AddPatientAsync("João", "Pereira");
        var elsewhere = await ctx.AddPatientAsync("João", "Pereira", clinic.ClinicId);
        ctx.Model.CallTool("MarcarConsulta", Book(elsewhere.PatientId)).Reply("Não consegui.");

        await ctx.SendAsync("Marca para o João Pereira");

        await AssertNothingHappenedAsync(ctx);
    }

    [Theory]
    [InlineData("ConfirmarConsulta", "Pereira")]
    [InlineData("RemarcarConsulta", "Pereira")]
    [InlineData("CancelarConsulta", "Pereira")]
    [InlineData("ConfirmarConsulta", "Costa")]
    [InlineData("RemarcarConsulta", "Costa")]
    [InlineData("CancelarConsulta", "Costa")]
    public async Task ExistingAppointment_OfNamesakes_ShouldStillBeChanged(string tool, string otherLastName)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var a = await ctx.AddPatientAsync("João", "Pereira");
        var b = await ctx.AddPatientAsync("João", otherLastName);
        var untouched = await ctx.BookForAsync(a, Tuesday9);
        var target = await ctx.BookForAsync(b, Tuesday14, confirm: tool != "ConfirmarConsulta");
        var arguments = new Dictionary<string, object?> { ["appointmentId"] = "consulta-2" }; // em ordem de horário

        if (tool == "RemarcarConsulta")
            arguments["novoInicio"] = "2026-12-08T16:00";

        ctx.Model.CallTool(tool, arguments).Reply("Certo.");

        var result = await ctx.SendAsync($"A consulta das 14h, do João {otherLastName}, não a do João Pereira: pode cancelar, remarcar ou confirmar");

        var appointments = await ctx.AppointmentsAsync();
        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.Equal(AppointmentStatus.Confirmed, appointments.Single(x => x.AppointmentId == untouched.AppointmentId).Status);
        Assert.All(appointments.Where(x => x.AppointmentId != untouched.AppointmentId), x => Assert.Equal(b.PatientId, x.PatientId));

        var (expected, events) = tool switch
        {
            "ConfirmarConsulta" => (AppointmentStatus.Confirmed, 2),
            "RemarcarConsulta" => (AppointmentStatus.Rescheduled, 2),
            _ => (AppointmentStatus.Cancelled, 1)
        };
        Assert.Equal(expected, appointments.Single(x => x.AppointmentId == target.AppointmentId).Status);
        Assert.Equal(events, ctx.Scheduling.Calendar.Events.Count);
    }

    // Um caminho novo que esqueça de informar quem identificou o paciente fica bloqueado, não liberado.
    [Fact]
    public async Task BookingWithoutIdentification_ShouldBeRefusedByDefault_AndAllowedToStaff()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var joao = await ctx.AddPatientAsync("João", "Pereira");
        await ctx.AddPatientAsync("João", "Pereira");

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.Scheduling.Book.ExecuteAsync(Command(ctx, joao)));
        await AssertNothingHappenedAsync(ctx);

        await ctx.Scheduling.Book.ExecuteAsync(Command(ctx, joao) with { ChosenByStaff = true });
        Assert.Equal(joao.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
    }
}
