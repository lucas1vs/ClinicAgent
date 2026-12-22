using System.Text.Json;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Application.UseCases.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// O aviso de privacidade na conversa, com o agente de verdade e só o modelo falso. A persistência em SQL Server
// está em Integration/SqlServer/PrivacyTests.
public class PrivacyManifestationTests
{
    private const string Tool = PrivacyTools.RegisterToolName;
    private const string NoticeText = "Usamos nome, CPF e e-mail só para o seu atendimento. Dúvidas: dpo@clinica.com ou (11) 98888-7777.";

    private static async Task<AssistantTestContext> CreateAsync(bool publish = true)
    {
        var ctx = await AssistantTestContext.CreateAsync();

        if (publish)
            await PublishAsync(ctx, NoticeText);

        return ctx;
    }

    private static async Task<PrivacyNotice> PublishAsync(AssistantTestContext ctx, string content)
    {
        await using var other = ctx.Scheduling.WithNewContext();
        return await new PublishPrivacyNoticeUseCase(new PrivacyRepository(other.Context), other.Time)
            .ExecuteAsync(ctx.Scheduling.Clinic.ClinicId, content, Guid.NewGuid());
    }

    // Primeira troca de mensagens: o aviso entra na resposta.
    private static async Task PresentAsync(AssistantTestContext ctx)
    {
        ctx.Model.Reply("Olá!");
        await ctx.SendAsync("Oi");
    }

    private static Dictionary<string, object?> Accepts(bool value) => new() { ["aceita"] = value };

    private static async Task<List<PrivacyAcceptance>> AcceptancesAsync(AssistantTestContext ctx)
    {
        ctx.Scheduling.Context.ChangeTracker.Clear();
        return await ctx.Scheduling.Context.PrivacyAcceptances.Include(a => a.Notice).OrderBy(a => a.Notice.Version).ToListAsync();
    }

    private static async Task<List<PrivacyRefusal>> RefusalsAsync(AssistantTestContext ctx)
    {
        ctx.Scheduling.Context.ChangeTracker.Clear();
        return await ctx.Scheduling.Context.PrivacyRefusals.OrderBy(r => r.RefusedAt).ToListAsync();
    }

    private static async Task<List<PrivacyConsentRequest>> RequestsAsync(AssistantTestContext ctx)
    {
        ctx.Scheduling.Context.ChangeTracker.Clear();
        return await ctx.Scheduling.Context.PrivacyConsentRequests.ToListAsync();
    }

    private static async Task<Patient> AddPatientAsync(
        AssistantTestContext ctx, string name, bool ownPhone, bool minor = false, Patient? guardian = null)
    {
        var s = ctx.Scheduling;
        var patient = new Patient(name, "Silva", $"hmac-{name}", "cifrado");
        patient.AssignToClinic(s.Clinic.ClinicId);
        patient.SetBirthDate(minor ? new DateOnly(2018, 3, 2) : new DateOnly(1985, 3, 2), SchedulingTestContext.Monday);
        patient.SetEmail($"{name}@email.com");
        patient.MarkEmailAsVerified();
        var authorization = new PatientContactAuthorization(
            patient.PatientId, s.Contact.ContactId, ownPhone ? null : s.Contact.ContactId);
        authorization.Accept();
        s.Context.AddRange(patient, authorization);

        if (guardian is not null)
            s.Context.Add(new PatientGuardianship(patient, guardian, PatientRelationship.Parent, s.Time.GetUtcNow().UtcDateTime));

        await s.Context.SaveChangesAsync();
        return patient;
    }

    [Fact]
    public async Task FirstReply_ShouldCarryTheOfficialTextUnchanged_AndPersistTheStep()
    {
        await using var ctx = await CreateAsync();
        ctx.Model.Reply("Olá! Como posso ajudar?").Reply("Temos limpeza de pele.");

        var first = await ctx.SendAsync("Oi");
        var second = await ctx.SendAsync("Quais serviços vocês têm?");

        // Nem o filtro de dados pessoais mexe no texto oficial.
        Assert.StartsWith("Olá! Como posso ajudar?", first.Reply);
        Assert.Contains(NoticeText, first.Reply);
        Assert.Contains("versão 1", first.Reply);
        Assert.Contains("Li e aceito", first.Reply);

        // Uma vez só, sem insistir quando o assunto é outro.
        Assert.Equal("Temos limpeza de pele.", second.Reply);

        var request = Assert.Single(await RequestsAsync(ctx));
        Assert.Equal((PrivacyRequestStatus.Awaiting, ctx.Scheduling.Patient.PatientId), (request.Status, request.PatientId));
        Assert.Equal((await ctx.MessagesAsync())[1].MessageId, request.NoticeMessageId);
        Assert.Empty(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task WithoutPublishedNotice_ShouldPresentAndRecordNothing()
    {
        await using var ctx = await CreateAsync(publish: false);
        ctx.Model.Reply("Olá!").CallTool(Tool, Accepts(true)).Reply("Seu aceite foi registrado.");

        var first = await ctx.SendAsync("Oi");
        var second = await ctx.SendAsync("Li e aceito");

        Assert.Equal("Olá!", first.Reply);
        Assert.Equal(PrivacyTexts.NotRecordedReply, second.Reply);
        Assert.Empty(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task ExplicitAcceptance_ShouldRecordWhoWhatWhenAndEvidence()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Scheduling.Time.Advance(TimeSpan.FromMinutes(5));
        ctx.Model.CallTool(Tool, Accepts(true)).Reply("Quer marcar uma consulta?");

        var result = await ctx.SendAsync("Li e aceito.", messageId: "wamid-1");

        Assert.Equal($"{PrivacyTexts.AcceptedReply}\n\nQuer marcar uma consulta?", result.Reply);
        Assert.Contains("\"success\":true", JsonSerializer.Serialize(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result));

        var messages = await ctx.MessagesAsync();
        var acceptance = Assert.Single(await AcceptancesAsync(ctx));
        var patientId = ctx.Scheduling.Patient.PatientId;
        Assert.Equal((ctx.Scheduling.Clinic.ClinicId, patientId, patientId, PatientRelationship.Self),
            (acceptance.ClinicId, acceptance.PatientId, acceptance.DeclarantPatientId, acceptance.Relationship));
        Assert.Equal((1, PrivacyNotice.ComputeHash(NoticeText)), (acceptance.Notice.Version, acceptance.NoticeContentHash));
        Assert.Equal((ctx.Scheduling.Contact.ContactId, ConversationChannel.DevelopmentChat),
            (acceptance.DeclarantContactId, acceptance.Channel));
        Assert.Equal((messages[1].MessageId, messages[2].MessageId, "wamid-1", "Li e aceito"),
            (acceptance.NoticeMessageId, acceptance.EvidenceMessageId, acceptance.EvidenceExternalMessageId, acceptance.EvidenceText));
        Assert.Equal(AssistantTestContext.Fingerprint.Compute("Li e aceito."), acceptance.EvidenceFingerprint);
        Assert.Equal(ctx.Scheduling.Time.GetUtcNow().UtcDateTime, acceptance.AcceptedAt);
        Assert.Equal(DateTimeKind.Utc, acceptance.AcceptedAt.Kind);
    }

    // O modelo esqueceu a ferramenta: a resposta explícita do paciente é registrada mesmo assim, uma vez.
    [Fact]
    public async Task ExplicitAcceptance_WhenModelForgetsTheTool_ShouldStillBeRecorded()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model.Reply("Certo!");

        var result = await ctx.SendAsync("Li e aceito");

        Assert.StartsWith(PrivacyTexts.AcceptedReply, result.Reply);
        Assert.Single(await AcceptancesAsync(ctx));
        Assert.Equal((Tool, ToolExecutionStatus.Succeeded),
            Assert.Single((await ctx.ExecutionsAsync()).Select(e => (e.ToolName, e.Status))));
    }

    [Fact]
    public async Task ExplicitAcceptance_WhenModelIsDown_ShouldBeRecordedAndConfirmedFromTheDatabase()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model.Throw(new HttpRequestException("fora do ar"));

        var result = await ctx.SendAsync("Li e aceito");

        Assert.StartsWith(PrivacyTexts.AcceptedReply, result.Reply);
        Assert.Single(await AcceptancesAsync(ctx));
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("entendi")]
    [InlineData("talvez")]
    [InlineData("sim")]
    public async Task AmbiguousAnswer_ShouldNeverRecord_EvenIfModelInsists(string message)
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model.CallTool(Tool, Accepts(true)).Reply("Pronto, seu aceite foi registrado!");

        var result = await ctx.SendAsync(message);

        // A afirmação falsa do modelo sai, e o sistema diz o que falta.
        Assert.Equal(PrivacyTexts.Reminder, result.Reply);
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Contains(RegisterPrivacyManifestationUseCase.UnclearMessage, Assert.Single(await ctx.ExecutionsAsync()).Error);

        // Depois do lembrete, uma resposta clara vale.
        ctx.Model.Reply("Obrigado.");
        await ctx.SendAsync("aceito");
        Assert.Single(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task ToolCall_WithoutAnyManifestation_ShouldRecordNothing()
    {
        await using var ctx = await CreateAsync();
        ctx.Model
            .CallTool(Tool, Accepts(true)).Reply("Seu aceite foi registrado. Qual serviço?")
            .CallTool(Tool, Accepts(true)).Reply("Seu aceite foi registrado. Que dia?");

        // Antes de o aviso ser mostrado, nem um "li e aceito" vale.
        var before = await ctx.SendAsync("Li e aceito");
        var after = await ctx.SendAsync("Quero marcar uma limpeza");

        Assert.DoesNotContain("foi registrado. Qual", before.Reply);
        Assert.StartsWith("Qual serviço?", before.Reply);
        Assert.StartsWith("Que dia?", after.Reply);
        Assert.EndsWith(PrivacyTexts.Reminder, after.Reply);
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.All(await ctx.ExecutionsAsync(), e => Assert.Equal(ToolExecutionStatus.Failed, e.Status));
    }

    [Fact]
    public async Task Refusal_ShouldRecordNoAcceptance_AndStopAsking_UntilThePatientAsks()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model
            .CallTool(Tool, Accepts(false)).Reply("Posso ajudar em algo mais?")
            .Reply("Temos horário na terça.")
            .CallTool("ApresentarAvisoPrivacidade").Reply("Claro, segue o aviso.")
            .Reply("Obrigado.");

        var refused = await ctx.SendAsync("Não aceito");
        var next = await ctx.SendAsync("Tem horário na terça?");

        Assert.StartsWith(PrivacyTexts.RefusedReply, refused.Reply);
        Assert.Equal("Temos horário na terça.", next.Reply);
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Equal(PrivacyRequestStatus.Refused, Assert.Single(await RequestsAsync(ctx)).Status);

        var again = await ctx.SendAsync("Quero ver o aviso de novo");
        await ctx.SendAsync("Li e aceito");

        Assert.Contains(NoticeText, again.Reply);
        Assert.Single(await AcceptancesAsync(ctx));
        var request = Assert.Single(await RequestsAsync(ctx));
        Assert.Equal(PrivacyRequestStatus.Accepted, request.Status);

        // Os dois eventos ficam no histórico, cada um com a própria evidência.
        var refusal = Assert.Single(await RefusalsAsync(ctx));
        Assert.Equal(("Não aceito", (await ctx.MessagesAsync())[2].MessageId), (refusal.EvidenceText, refusal.EvidenceMessageId));
    }

    [Fact]
    public async Task InterruptedConversation_ShouldResumeFromThePersistedStep()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Scheduling.Time.Advance(TimeSpan.FromDays(3));
        ctx.Model.CallTool(Tool, Accepts(true)).Reply("Obrigado.");

        // Outra requisição, sem nada em memória.
        await using var other = ctx.Scheduling.WithNewContext();
        await ctx.CreateUseCase(other).ExecuteAsync(ctx.Session, "Li e aceito");

        Assert.Single(await AcceptancesAsync(ctx));
    }

    // A requisição caiu depois de gravar o aceite e antes de responder. Reenviar confirma pelo banco, sem repetir.
    [Fact]
    public async Task CrashAfterRecording_ShouldConfirmFromTheDatabase_WithoutDuplicating()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        using var request = new CancellationTokenSource();
        ctx.Model.CallTool(Tool, Accepts(true)).Run(async () =>
        {
            await request.CancelAsync();
            request.Token.ThrowIfCancellationRequested();
        }, "");
        await using (var other = ctx.Scheduling.WithNewContext())
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ctx.CreateUseCase(other).ExecuteAsync(ctx.Session, "Li e aceito", "m1", request.Token));
        }

        await ctx.Scheduling.Context.ToolExecutions.ExecuteUpdateAsync(
            set => set.SetProperty(e => e.Status, ToolExecutionStatus.Started));
        ctx.Scheduling.Context.ChangeTracker.Clear();
        ctx.Scheduling.Time.Advance(ctx.Options.TurnLease + TimeSpan.FromSeconds(1));
        var modelCalls = ctx.Model.Calls.Count;

        var result = await ctx.SendAsync("Li e aceito", messageId: "m1");

        Assert.StartsWith(PrivacyTexts.AcceptedReply, result.Reply);
        Assert.Equal(modelCalls, ctx.Model.Calls.Count);
        Assert.Single(await AcceptancesAsync(ctx));
        Assert.Equal(ToolExecutionStatus.Succeeded, Assert.Single(await ctx.ExecutionsAsync()).Status);
    }

    [Fact]
    public async Task SameMessageAgain_ShouldNotDuplicateTheAcceptance()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model
            .CallTools((Tool, Accepts(true)), (Tool, Accepts(true))).Reply("Obrigado.")
            .CallTool(Tool, Accepts(true)).Reply("Seu aceite já está registrado.");

        var first = await ctx.SendAsync("Li e aceito", messageId: "m1");
        var repeated = await ctx.SendAsync("Li e aceito", messageId: "m1");
        var newMessage = await ctx.SendAsync("Li e aceito", messageId: "m2");

        Assert.True(repeated.Duplicate);
        Assert.Equal(first.Reply, repeated.Reply);
        Assert.Equal("Seu aceite já está registrado.", newMessage.Reply); // verdade: já estava
        Assert.Single(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task AcceptingAppointment_ShouldNotCountAsPrivacyAcceptance()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model
            .Reply("Tenho terça às 9h. Pode ser?")
            .CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");

        await ctx.SendAsync("Quero marcar uma limpeza");
        await ctx.SendAsync("Aceito");

        // Marcou sem aceite, e marcar não criou um.
        Assert.Single(await ctx.AppointmentsAsync());
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Equal(PrivacyRequestStatus.Awaiting, Assert.Single(await RequestsAsync(ctx)).Status);
    }

    [Fact]
    public async Task NewVersion_ShouldBePresentedAgain_AndKeepTheOldAcceptance()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model.Reply("Obrigado.").Reply("Oi de novo!").Reply("Obrigado.");
        await ctx.SendAsync("Li e aceito");

        await PublishAsync(ctx, "Texto novo do aviso.");
        var next = await ctx.SendAsync("Oi");

        Assert.Contains("Texto novo do aviso.", next.Reply);
        Assert.Contains("versão 2", next.Reply);
        Assert.Single(await AcceptancesAsync(ctx));

        await ctx.SendAsync("Li e aceito");
        Assert.Equal([1, 2], (await AcceptancesAsync(ctx)).Select(a => a.Notice.Version));
    }

    // A clínica publicou outra versão entre mostrar o aviso e o paciente responder.
    [Fact]
    public async Task AnswerToAReplacedVersion_ShouldNotBeRecorded_AndShowTheNewOne()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        await PublishAsync(ctx, "Texto novo do aviso.");
        ctx.Model.CallTool(Tool, Accepts(true)).Reply("Seu aceite foi registrado.");

        var result = await ctx.SendAsync("Li e aceito");

        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.DoesNotContain("aceite foi registrado", result.Reply);
        Assert.Contains("Texto novo do aviso.", result.Reply);
    }

    [Fact]
    public async Task TamperedNotice_ShouldNotBePresentedNorAccepted()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        await ctx.Scheduling.Context.Database.ExecuteSqlRawAsync("UPDATE PrivacyNotices SET Content = 'Texto trocado'");
        ctx.Scheduling.Context.ChangeTracker.Clear();
        ctx.Model.CallTool(Tool, Accepts(true)).Reply("Certo.");

        var result = await ctx.SendAsync("Li e aceito");

        Assert.Equal("Certo.", result.Reply);
        Assert.Empty(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task Guardian_ShouldAnswerForSelfAndOwnDependent_WithSeparateRecords()
    {
        await using var ctx = await CreateAsync();
        var maria = ctx.Scheduling.Patient;
        var pedro = await AddPatientAsync(ctx, "Pedro", ownPhone: false, minor: true, guardian: maria);
        ctx.Model.Reply("Olá!").Reply("Obrigado.");

        var presented = await ctx.SendAsync("Oi");
        await ctx.SendAsync("Li e aceito");

        Assert.Contains("vale para Maria e, como responsável, para Pedro", presented.Reply);
        var acceptances = await AcceptancesAsync(ctx);
        Assert.Equal(2, acceptances.Count);
        Assert.All(acceptances, a => Assert.Equal(maria.PatientId, a.DeclarantPatientId));
        Assert.Equal(PatientRelationship.Parent, acceptances.Single(a => a.PatientId == pedro.PatientId).Relationship);
    }

    // Lucas é menor e usa o telefone de Maria, mas ninguém disse que ela é a responsável legal.
    [Fact]
    public async Task DependentWithoutKnownGuardian_ShouldStayPending()
    {
        await using var ctx = await CreateAsync();
        var lucas = await AddPatientAsync(ctx, "Lucas", ownPhone: false, minor: true);
        ctx.Model.Reply("Olá!").Reply("Obrigado.");

        await ctx.SendAsync("Oi");
        await ctx.SendAsync("Li e aceito");

        Assert.Equal(ctx.Scheduling.Patient.PatientId, Assert.Single(await AcceptancesAsync(ctx)).PatientId);
        Assert.DoesNotContain(await RequestsAsync(ctx), r => r.PatientId == lucas.PatientId);
    }

    // Cada recusa é um registro novo; a apresentação seguinte só muda o estado da solicitação.
    [Fact]
    public async Task RefusingAgain_AfterANewPresentation_ShouldKeepBothRefusals()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model.Reply("Certo.").CallTool("ApresentarAvisoPrivacidade").Reply("Segue.").Reply("Certo.").Reply("Certo.");

        await ctx.SendAsync("Não aceito", messageId: "m1");
        await ctx.SendAsync("Não aceito", messageId: "m1");
        var first = Assert.Single(await RefusalsAsync(ctx));
        Assert.Equal((ctx.Scheduling.Patient.PatientId, PatientRelationship.Self, ConversationChannel.DevelopmentChat, "m1"),
            (first.DeclarantPatientId, first.Relationship, first.Channel, first.EvidenceExternalMessageId));
        Assert.Equal((ctx.Scheduling.Clinic.ClinicId, PrivacyNotice.ComputeHash(NoticeText), DateTimeKind.Utc),
            (first.ClinicId, first.NoticeContentHash, first.RefusedAt.Kind));

        ctx.Scheduling.Time.Advance(TimeSpan.FromMinutes(1));
        await ctx.SendAsync("Quero ver o aviso de novo");

        Assert.Equal(PrivacyRequestStatus.Awaiting, Assert.Single(await RequestsAsync(ctx)).Status);
        Assert.Equal(first.PrivacyRefusalId, Assert.Single(await RefusalsAsync(ctx)).PrivacyRefusalId);

        ctx.Scheduling.Time.Advance(TimeSpan.FromMinutes(1));
        await ctx.SendAsync("Não aceito");

        var refusals = await RefusalsAsync(ctx);
        Assert.Equal(2, refusals.Count);
        Assert.Equal((first.PrivacyRefusalId, first.RefusedAt, first.NoticeMessageId),
            (refusals[0].PrivacyRefusalId, refusals[0].RefusedAt, refusals[0].NoticeMessageId));
        Assert.True(refusals[1].RefusedAt > first.RefusedAt);
        Assert.NotEqual(first.NoticeMessageId, refusals[1].NoticeMessageId);

        // Sem uma nova apresentação, repetir "não aceito" não responde a nada.
        await ctx.SendAsync("Não aceito o aviso");
        Assert.Equal(2, (await RefusalsAsync(ctx)).Count);
        Assert.Empty(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task GuardianRefusal_ShouldBeRecordedForEachPerson()
    {
        await using var ctx = await CreateAsync();
        var maria = ctx.Scheduling.Patient;
        var pedro = await AddPatientAsync(ctx, "Pedro", ownPhone: false, minor: true, guardian: maria);
        await PresentAsync(ctx);
        ctx.Model.Reply("Certo.");

        await ctx.SendAsync("Não aceito");

        var refusals = await RefusalsAsync(ctx);
        Assert.Equal(2, refusals.Count);
        Assert.All(refusals, r => Assert.Equal(maria.PatientId, r.DeclarantPatientId));
        Assert.Equal(PatientRelationship.Parent, refusals.Single(r => r.PatientId == pedro.PatientId).Relationship);
    }

    // Dois adultos com o mesmo número: não dá para saber quem respondeu, então ninguém é presumido. O paciente é
    // avisado uma vez, sem nome nenhum, e continua podendo marcar.
    [Fact]
    public async Task TwoAdultsOnTheSamePhone_ShouldExplainOnce_AndHandOffTheAnswer()
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "Pedro", ownPhone: false, minor: true, guardian: ctx.Scheduling.Patient);
        await AddPatientAsync(ctx, "João", ownPhone: true);
        ctx.Model.Reply("Olá!")
            .CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");

        var first = await ctx.SendAsync("Oi");
        var booking = await ctx.SendAsync("Quero marcar uma limpeza terça às 9h");

        Assert.Equal($"Olá!\n\n{PrivacyTexts.IdentityUnclearReply}", first.Reply);
        Assert.Equal(ConversationStatus.Assistant, first.Status);
        Assert.All(new[] { "Maria", "João", "Pedro", NoticeText }, text => Assert.DoesNotContain(text, first.Reply));
        Assert.Equal("Reservei terça às 9h. Confirma?", booking.Reply);
        Assert.Single(await ctx.AppointmentsAsync());

        var modelCalls = ctx.Model.Calls.Count;
        var answer = await ctx.SendAsync("Li e aceito");

        // A resposta não vale para ninguém: vai para a clínica, sem passar pelo modelo.
        Assert.Equal((PrivacyTexts.IdentityHandoffReply, ConversationStatus.Human, true),
            (answer.Reply, answer.Status, answer.HandedOffNow));
        Assert.Equal(modelCalls, ctx.Model.Calls.Count);
        Assert.Equal(PrivacyTexts.IdentityHandoffReason, (await ctx.ConversationAsync()).HandoffReason);
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Empty(await RefusalsAsync(ctx));
        Assert.Empty(await RequestsAsync(ctx));
    }

    [Fact]
    public async Task UnclearIdentity_AskingForTheNoticeOrForHelp_ShouldHandOff()
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        ctx.Model.Reply("Olá!").CallTool("ApresentarAvisoPrivacidade").Reply("Segue o aviso.");
        await ctx.SendAsync("Oi");

        // Um pedido que o código não reconhece, mas o modelo sim.
        var asked = await ctx.SendAsync("Qual é o texto sobre os meus dados?");

        Assert.Equal((PrivacyTexts.IdentityHandoffReply, ConversationStatus.Human), (asked.Reply, asked.Status));
        Assert.Empty(await RequestsAsync(ctx));

        // A frase que a explicação sugere também leva à equipe.
        Assert.Contains("Falar com atendente", PrivacyTexts.IdentityUnclearReply);
        Assert.NotNull(HandoffDetector.Detect("Falar com atendente"));
    }

    // Nada foi gravado sobre o aviso e nenhum cadastro mudou.
    private static async Task AssertNothingRecordedAsync(AssistantTestContext ctx, string patientsBefore)
    {
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Empty(await RefusalsAsync(ctx));
        Assert.Empty(await RequestsAsync(ctx));
        Assert.Equal(patientsBefore, await PatientsAsync(ctx));
    }

    // Todas as colunas de todos os pacientes e vínculos de telefone.
    private static async Task<string> PatientsAsync(AssistantTestContext ctx)
    {
        var db = ctx.Scheduling.Context;
        db.ChangeTracker.Clear();
        var rows = (await db.Patients.OrderBy(p => p.PatientId).ToListAsync()).Cast<object>()
            .Concat(await db.PatientContactAuthorizations.OrderBy(a => a.PatientId).ToListAsync());
        return string.Join("\n", rows.Select(row => string.Join("|", db.Entry(row).Properties.Select(p => p.CurrentValue))));
    }

    // Depois da explicação, a resposta ou o pedido vai para a equipe, mesmo que o modelo não chame nenhuma ferramenta.
    [Theory]
    [InlineData("Li e aceito")]
    [InlineData("Aceito")]
    [InlineData("Não aceito")]
    [InlineData("Aceito o aviso")]
    [InlineData("Não aceito o aviso")]
    [InlineData("Quero ver o aviso")]
    [InlineData("Falar com atendente")]
    public async Task UnclearIdentity_AnswerAfterTheExplanation_ShouldHandOff_WithoutRecording(string message)
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);
        ctx.Model.Reply("Olá! Como posso ajudar?");
        var first = await ctx.SendAsync("Oi");
        Assert.EndsWith(PrivacyTexts.IdentityUnclearReply, first.Reply);
        Assert.Equal((ConversationStatus.Assistant, false), (first.Status, first.HandedOffNow));

        var result = await ctx.SendAsync(message, messageId: "m1");
        var repeated = await ctx.SendAsync(message, messageId: "m1");

        Assert.Equal((ConversationStatus.Human, true), (result.Status, result.HandedOffNow));
        Assert.Equal(message == "Falar com atendente" ? HandleChatMessageUseCase.HandoffReply : PrivacyTexts.IdentityHandoffReply, result.Reply);
        Assert.Equal((true, result.Reply), (repeated.Duplicate, repeated.Reply));
        Assert.All(new[] { "Maria", "João" }, name => Assert.DoesNotContain(name, first.Reply + result.Reply));
        Assert.Single(ctx.Model.Calls);
        await AssertNothingRecordedAsync(ctx, patients);
    }

    // Uma resposta que cita o aviso vale em qualquer ponto depois da explicação, não só na mensagem seguinte.
    [Theory]
    [InlineData("Li e aceito")]
    [InlineData("Não aceito o aviso")]
    public async Task UnclearIdentity_AnswerLaterInTheConversation_ShouldHandOff(string message)
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);
        ctx.Model.Reply("Olá!").Reply("Temos limpeza de pele.");
        await ctx.SendAsync("Oi");
        await ctx.SendAsync("Quais serviços vocês têm?");

        Assert.Equal(PrivacyTexts.IdentityHandoffReply, (await ctx.SendAsync(message)).Reply);
        await AssertNothingRecordedAsync(ctx, patients);
    }

    [Theory]
    [InlineData("Ok")]
    [InlineData("Talvez")]
    [InlineData("Entendi")]
    [InlineData("Aceito esse horário")]
    [InlineData("Não aceito esse horário")]
    [InlineData("Me manda um aviso antes da consulta")]
    public async Task UnclearIdentity_VagueOrUnrelatedMessage_ShouldStayWithTheAssistant(string message)
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);
        ctx.Model.Reply("Olá!").Reply("Certo.");
        await ctx.SendAsync("Oi");

        var result = await ctx.SendAsync(message);

        // A explicação não se repete.
        Assert.Equal(("Certo.", ConversationStatus.Assistant), (result.Reply, result.Status));
        await AssertNothingRecordedAsync(ctx, patients);
    }

    public static TheoryData<string, string> OffersAndAnswers()
    {
        var data = new TheoryData<string, string>();

        foreach (var offer in new[]
                 {
                     "Tenho terça às 9h. Pode ser?",
                     "Temos disponibilidade na terça-feira. Gostaria de reservar?",
                     "Podemos agendar sua consulta para amanhã?",
                     "Essa opção de horário funciona para você?",
                     "Olá! Posso deixar a manhã de terça separada, é só dizer que aceita."
                 })
        {
            foreach (var answer in new[] { "Aceito", "Não aceito", "Esse horário funciona para mim" })
                data.Add(offer, answer);
        }

        return data;
    }

    // A oferta veio numa mensagem própria: a resposta é sobre ela, e o aviso nem aparece.
    [Theory]
    [MemberData(nameof(OffersAndAnswers))]
    public async Task UnclearIdentity_AnswerToAnOffer_ShouldFollowTheNormalFlow(string offer, string answer)
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);
        ctx.Model.Reply("Olá!").Reply(offer).Reply("Certo.");
        await ctx.SendAsync("Oi");
        await ctx.SendAsync("Quero marcar uma limpeza");

        var result = await ctx.SendAsync(answer);

        Assert.Equal(("Certo.", ConversationStatus.Assistant), (result.Reply, result.Status));
        await AssertNothingRecordedAsync(ctx, patients);
    }

    // A oferta e a explicação vieram juntas: na dúvida não encaminha, e diz como responder ao aviso.
    [Theory]
    [MemberData(nameof(OffersAndAnswers))]
    public async Task UnclearIdentity_AnswerToOfferAndExplanationTogether_ShouldAskInsteadOfGuessing(string offer, string answer)
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);
        ctx.Model.Reply(offer).Reply("Certo.");
        var first = await ctx.SendAsync("Quero marcar uma limpeza");
        Assert.Equal($"{offer}\n\n{PrivacyTexts.IdentityUnclearReply}", first.Reply);

        var result = await ctx.SendAsync(answer);

        var expected = answer.EndsWith("ceito") ? $"Certo.\n\n{PrivacyTexts.IdentityClarifyReply}" : "Certo.";
        Assert.Equal((expected, ConversationStatus.Assistant), (result.Reply, result.Status));

        // Esclarecendo, vai para a equipe.
        Assert.Equal(PrivacyTexts.IdentityHandoffReply, (await ctx.SendAsync("Não aceito o aviso")).Reply);
        await AssertNothingRecordedAsync(ctx, patients);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnclearIdentity_AcceptingAnOfferedTime_ShouldBookNormally(bool offerWithExplanation)
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);

        if (!offerWithExplanation)
        {
            ctx.Model.Reply("Olá!");
            await ctx.SendAsync("Oi");
        }

        ctx.Model.Reply("Temos disponibilidade na terça-feira. Gostaria de reservar?")
            .CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");
        await ctx.SendAsync("Quero marcar uma limpeza");
        var result = await ctx.SendAsync("Aceito");

        Assert.Equal(("Reservei terça às 9h. Confirma?", ConversationStatus.Assistant), (result.Reply, result.Status));
        Assert.Single(await ctx.AppointmentsAsync());
        await AssertNothingRecordedAsync(ctx, patients);
    }

    // O aviso foi mostrado junto com uma oferta, e só depois outro adulto apareceu no mesmo telefone.
    [Theory]
    [InlineData("Li e aceito", true)]
    [InlineData("Aceito", false)]
    public async Task IdentityBecomingUnclear_AfterOfferAndNoticeTogether_ShouldOnlyHandOffAClearAnswer(string answer, bool handsOff)
    {
        await using var ctx = await CreateAsync();
        ctx.Model.Reply("Podemos agendar sua consulta para amanhã?").Reply("Certo.");
        Assert.Contains(NoticeText, (await ctx.SendAsync("Quero marcar")).Reply);
        await AddPatientAsync(ctx, "João", ownPhone: true);

        var result = await ctx.SendAsync(answer);

        Assert.Equal(handsOff, result.HandedOffNow);
        Assert.Equal(PrivacyRequestStatus.Awaiting, Assert.Single(await RequestsAsync(ctx)).Status);
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Empty(await RefusalsAsync(ctx));
    }

    // Antes da explicação não há a que responder: a primeira mensagem nunca encaminha só pela identidade.
    [Fact]
    public async Task UnclearIdentity_FirstMessage_ShouldExplain_EvenIfItLooksLikeAnAnswer()
    {
        await using var ctx = await CreateAsync();
        await AddPatientAsync(ctx, "João", ownPhone: true);
        var patients = await PatientsAsync(ctx);
        ctx.Model.Reply("Olá!");

        var result = await ctx.SendAsync("Li e aceito");

        Assert.Equal(($"Olá!\n\n{PrivacyTexts.IdentityUnclearReply}", ConversationStatus.Assistant), (result.Reply, result.Status));
        await AssertNothingRecordedAsync(ctx, patients);
    }

    // O aviso veio junto com uma oferta: um "aceito" sozinho pode ser sobre o horário, então nada é gravado.
    [Theory]
    [InlineData("Aceito", 0, 0)]
    [InlineData("Não aceito", 0, 0)]
    [InlineData("Li e aceito", 1, 0)]
    [InlineData("Não aceito o aviso", 0, 1)]
    public async Task SingleIdentity_NoticeWithAnOffer_ShouldOnlyRecordAClearAnswer(string message, int acceptances, int refusals)
    {
        await using var ctx = await CreateAsync();
        ctx.Model.Reply("Temos disponibilidade na terça-feira. Gostaria de reservar?")
            .CallTool(Tool, Accepts(!message.StartsWith("Não"))).Reply("Certo.").Reply("Certo.");
        Assert.Contains(NoticeText, (await ctx.SendAsync("Quero marcar uma limpeza")).Reply);

        var result = await ctx.SendAsync(message);

        Assert.Equal(acceptances, (await AcceptancesAsync(ctx)).Count);
        Assert.Equal(refusals, (await RefusalsAsync(ctx)).Count);

        if (acceptances + refusals > 0)
            return;

        // O lembrete trata só do aviso: agora a mesma resposta vale.
        Assert.Equal($"Certo.\n\n{PrivacyTexts.Reminder}", result.Reply);
        await ctx.SendAsync(message);
        Assert.Equal(1, (await AcceptancesAsync(ctx)).Count + (await RefusalsAsync(ctx)).Count);
    }

    [Fact]
    public async Task SingleIdentity_AcceptingTheOfferedTime_ShouldBookWithoutRecordingOrReminding()
    {
        await using var ctx = await CreateAsync();
        ctx.Model.Reply("Podemos agendar sua consulta para terça?")
            .CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");
        await ctx.SendAsync("Quero marcar uma limpeza");

        var result = await ctx.SendAsync("Aceito");

        Assert.Equal("Reservei terça às 9h. Confirma?", result.Reply);
        Assert.Single(await ctx.AppointmentsAsync());
        Assert.Empty(await AcceptancesAsync(ctx));
        Assert.Equal(PrivacyRequestStatus.Awaiting, Assert.Single(await RequestsAsync(ctx)).Status);
    }

    // As frases que o próprio aviso ensina valem sempre, mesmo que o modelo tenha escrito mais alguma coisa.
    [Theory]
    [InlineData("Li e aceito")]
    [InlineData("Não aceito o aviso")]
    public void PhrasesTaughtByTheNotice_ShouldNotDependOnContext(string phrase)
    {
        Assert.Contains($"\"{phrase}\"", PrivacyTexts.Reminder);
        Assert.True(PrivacyAnswerDetector.Detect(phrase, answersPrompt: false).IsExplicit);
    }

    // As mesmas mensagens, com um adulto só no telefone, seguem o fluxo normal.
    [Theory]
    [InlineData("Li e aceito", 1, 0)]
    [InlineData("Aceito o aviso", 1, 0)]
    [InlineData("Não aceito", 0, 1)]
    [InlineData("Não aceito o aviso", 0, 1)]
    [InlineData("Ok", 0, 0)]
    [InlineData("Aceito esse horário", 0, 0)]
    public async Task SingleIdentity_ShouldKeepTheNormalFlow(string message, int acceptances, int refusals)
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        ctx.Model.Reply("Certo.");

        var result = await ctx.SendAsync(message);

        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.Equal(acceptances, (await AcceptancesAsync(ctx)).Count);
        Assert.Equal(refusals, (await RefusalsAsync(ctx)).Count);
    }

    // O aviso foi mostrado a Maria, e só depois outro adulto foi cadastrado com o mesmo telefone.
    [Fact]
    public async Task IdentityBecomingUnclear_ShouldNotRecordTheAnswer_NorChangeTheRequest()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        var before = Assert.Single(await RequestsAsync(ctx));
        await AddPatientAsync(ctx, "João", ownPhone: true);

        var result = await ctx.SendAsync("Aceito");

        Assert.Equal(PrivacyTexts.IdentityHandoffReply, result.Reply);
        var after = Assert.Single(await RequestsAsync(ctx));
        Assert.Equal((PrivacyRequestStatus.Awaiting, before.PresentedAt, before.PromptMessageId),
            (after.Status, after.PresentedAt, after.PromptMessageId));
        Assert.Empty(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task ConversationWithClinic_ShouldNotRecordAcceptance()
    {
        await using var ctx = await CreateAsync();
        await PresentAsync(ctx);
        await ctx.SendAsync("Quero falar com um atendente");

        var result = await ctx.SendAsync("Li e aceito");

        Assert.Null(result.Reply);
        Assert.Empty(await AcceptancesAsync(ctx));
    }

    [Fact]
    public async Task LongestNotice_ShouldFitWithoutBeingCut()
    {
        await using var ctx = await CreateAsync(publish: false);
        var content = new string('x', PrivacyNotice.MaxContentLength - 4) + " fim";
        await PublishAsync(ctx, content);
        ctx.Model.Reply(new string('y', 5000));

        var result = await ctx.SendAsync("Oi");

        Assert.Equal(ConversationMessage.MaxContentLength, result.Reply!.Length);
        Assert.Contains(content, result.Reply);
        Assert.Contains("Não aceito", result.Reply);
    }
}
