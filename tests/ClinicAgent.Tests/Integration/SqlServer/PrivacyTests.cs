using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.DTOs.Patients;
using ClinicAgent.API.DTOs.Privacy;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.DTOs.Services;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Tests.Integration.Api;
using ClinicAgent.Tests.Unit.Application.Assistant;
using ClinicAgent.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicAgent.Tests.Integration.SqlServer;

// API completa, com o chat de demonstração ligado e só o modelo falso, sobre um SQL Server real.
public sealed class PrivacyApiFactory : SqlServerApiFactory
{
    public ScriptedChatClient Model { get; } = new();
    public FailOnNewAcceptance Failure { get; } = new();

    protected override string EnvironmentName => "Development";

    protected override void ConfigureDatabase(DbContextOptionsBuilder options)
    {
        base.ConfigureDatabase(options);
        options.AddInterceptors(Failure);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:Enabled", "true");
        builder.UseSetting("Ai:Model", "modelo-de-teste");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IChatClient>(new FunctionInvokingChatClient(Model));
        });
    }

    public sealed class FailOnNewAcceptance : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Enabled && eventData.Context!.ChangeTracker.Entries<PrivacyAcceptance>().Any(e => e.State == EntityState.Added)
                ? throw new TimeoutException("Banco não respondeu (teste).")
                : ValueTask.FromResult(result);
    }
}

public class PrivacyTests(PrivacyApiFactory factory) : IClassFixture<PrivacyApiFactory>
{
    private const string Cpf = "123.456.789-09";
    private const string ChildCpf = "111.444.777-35";

    private static int _phones;

    private static string NewPhone() => $"+55619{Interlocked.Increment(ref _phones):D8}";

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<PrivacyNoticeResponse> PublishAsync(StaffLogin admin, string content) =>
        await ReadAsync<PrivacyNoticeResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/privacy-notices", new { content }));

    private async Task<RegisterPatientResponse> RegisterAsync(StaffLogin staff, string phone, string cpf = Cpf, string name = "Maria")
    {
        // Um cliente antigo ainda pode mandar privacyNoticeAccepted: o campo não existe mais e é ignorado.
        var patient = await ReadAsync<RegisterPatientResponse>(await staff.Client.PostAsJsonAsync("/api/patients/register", new
        {
            phoneNumber = phone, firstName = name, lastName = "Silva", cpf, email = "pessoa@email.com",
            birthDate = "1990-05-10", privacyNoticeAccepted = true
        }));
        (await staff.Client.PostAsJsonAsync("/api/patients/verify-email", new
        {
            emailVerificationId = patient.EmailVerificationId, code = factory.Email.LastCode
        })).EnsureSuccessStatusCode();
        return patient;
    }

    private static Task<PatientPrivacyResponse?> PrivacyAsync(StaffLogin staff, Guid patientId) =>
        staff.Client.GetFromJsonAsync<PatientPrivacyResponse>($"/api/patients/{patientId}/privacy");

    private static async Task<List<Guid>> PendingAsync(StaffLogin staff) =>
        (await staff.Client.GetFromJsonAsync<List<PendingPrivacyResponse>>($"/api/clinics/{staff.ClinicId}/privacy-pending"))!
            .Select(p => p.PatientId).ToList();

    // O paciente escreve para a clínica, do telefone dado.
    private async Task<string> ChatAsync(StaffLogin clinic, string phone, string message, string? messageId = null)
    {
        var options = factory.Services.GetRequiredService<AssistantOptions>();
        options.ClinicId = clinic.ClinicId;
        options.DemoContactPhone = phone;
        var body = await ReadAsync<JsonElement>(await factory.CreateClient().PostAsJsonAsync("/api/dev/chat", new { message, messageId }));
        return body.GetProperty("reply").GetString()!;
    }

    private async Task AcceptAsync(StaffLogin clinic, string phone, bool present = true) =>
        Assert.StartsWith(PrivacyTexts.AcceptedReply, await AnswerAsync(clinic, phone, "Li e aceito", present));

    private async Task RefuseAsync(StaffLogin clinic, string phone, bool present = true) =>
        Assert.StartsWith(PrivacyTexts.RefusedReply, await AnswerAsync(clinic, phone, "Não aceito", present));

    // present: antes manda um "Oi", para o aviso ser mostrado.
    private async Task<string> AnswerAsync(StaffLogin clinic, string phone, string answer, bool present)
    {
        if (present)
        {
            factory.Model.Reply("Olá!");
            await ChatAsync(clinic, phone, "Oi");
        }

        factory.Model.Reply("Certo.");
        return await ChatAsync(clinic, phone, answer);
    }

    private async Task ShowAgainAsync(StaffLogin clinic, string phone)
    {
        factory.Model.CallTool("ApresentarAvisoPrivacidade").Reply("Segue.");
        Assert.Contains("Aviso de privacidade da", await ChatAsync(clinic, phone, "Quero ver o aviso de novo"));
    }

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var db = factory.Database.CreateContext();
        return await query(db);
    }

    [SqlServerFact]
    public async Task PatientAcceptance_ShouldBeVisibleToStaff_WithVersionPersonAndEvidence()
    {
        var admin = await factory.CreateClinicAsync();
        var staff = await factory.AddUserAsync(admin);
        var notice = await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var patient = await RegisterAsync(staff, phone);

        var before = await PrivacyAsync(staff, patient.PatientId);
        Assert.Equal(("Pending", 1), (before!.Status, before.CurrentNoticeVersion));
        Assert.Empty(before.History);
        Assert.Null(before.UnprovenLegacyRecordAt);
        Assert.Null(before.LastRequest);
        Assert.Equal([patient.PatientId], await PendingAsync(staff));

        await AcceptAsync(admin, phone);

        var after = await PrivacyAsync(staff, patient.PatientId);
        Assert.Equal("Accepted", after!.Status);
        Assert.Equal((1, "Accepted"), (after.LastRequest!.NoticeVersion, after.LastRequest.Status));
        var acceptance = Assert.Single(after.History);
        Assert.Equal("Acceptance", acceptance.Type);
        Assert.Equal((1, notice.ContentHash, patient.PatientId, "Maria Silva", "Self", "DevelopmentChat", "Li e aceito"),
            (acceptance.NoticeVersion, acceptance.NoticeContentHash, acceptance.DeclarantPatientId, acceptance.DeclarantName,
                acceptance.Relationship, acceptance.Channel, acceptance.EvidenceText));
        Assert.Empty(await PendingAsync(staff));
    }

    // Nenhuma rota da equipe produz aceite, para nenhum papel.
    [SqlServerFact]
    public async Task Staff_ShouldHaveNoWayToRecordAcceptance()
    {
        var admin = await factory.CreateClinicAsync();
        var receptionist = await factory.AddUserAsync(admin);
        await PublishAsync(admin, "Aviso da clínica.");
        var patient = await RegisterAsync(receptionist, NewPhone());

        foreach (var staff in new[] { admin, receptionist })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await staff.Client.PostAsJsonAsync(
                $"/api/patients/{patient.PatientId}/privacy-acceptance", new { accepted = true })).StatusCode);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await staff.Client.PostAsJsonAsync(
                $"/api/patients/{patient.PatientId}/privacy", new { accepted = true })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await receptionist.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/privacy-notices", new { content = "Outro" })).StatusCode);
        Assert.Equal("Pending", (await PrivacyAsync(admin, patient.PatientId))!.Status);
        Assert.Equal(0, await QueryAsync(db => db.PrivacyAcceptances.CountAsync(a => a.PatientId == patient.PatientId)));
    }

    [SqlServerFact]
    public async Task Versions_ShouldBeIndependentPerClinic_AndNewVersionShouldReopenThePendency()
    {
        var a = await factory.CreateClinicAsync();
        var b = await factory.CreateClinicAsync();
        await PublishAsync(a, "Aviso de A.");
        await PublishAsync(b, "Aviso de B.");
        var phone = NewPhone();
        var inA = await RegisterAsync(a, phone);
        var inB = await RegisterAsync(b, phone);
        await AcceptAsync(a, phone);

        // A mesma pessoa, com o mesmo telefone: o aceite dado a A não vale para B.
        Assert.Equal("Accepted", (await PrivacyAsync(a, inA.PatientId))!.Status);
        Assert.Equal("Pending", (await PrivacyAsync(b, inB.PatientId))!.Status);

        Assert.Equal(HttpStatusCode.Conflict, (await a.Client.PostAsJsonAsync(
            $"/api/clinics/{a.ClinicId}/privacy-notices", new { content = " Aviso de A. " })).StatusCode);
        Assert.Equal(2, (await PublishAsync(a, "Aviso de A, revisado.")).Version);

        var reopened = await PrivacyAsync(a, inA.PatientId);
        Assert.Equal(("Pending", 2), (reopened!.Status, reopened.CurrentNoticeVersion));
        Assert.Equal(1, Assert.Single(reopened.History).NoticeVersion);

        var notices = await a.Client.GetFromJsonAsync<List<PrivacyNoticeResponse>>($"/api/clinics/{a.ClinicId}/privacy-notices");
        Assert.Equal([(2, true, true), (1, false, true)], notices!.Select(n => (n.Version, n.IsCurrent, n.ContentIntact)));
        Assert.Equal("Aviso de A.", notices![1].Content);

        await AcceptAsync(a, phone);
        Assert.Equal([1, 2], (await PrivacyAsync(a, inA.PatientId))!.History.Select(h => h.NoticeVersion));
    }

    // As duas leem a versão 1 antes de qualquer uma gravar.
    [SqlServerFact]
    public async Task ConcurrentPublications_ShouldLeaveOneCurrentVersion()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso 1.");

        factory.Barrier.Arm<PrivacyNotice>(participants: 2);
        var responses = await Task.WhenAll(new[] { "Aviso 2a.", "Aviso 2b." }.Select(content =>
            admin.Client.PostAsJsonAsync($"/api/clinics/{admin.ClinicId}/privacy-notices", new { content })));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var notices = await QueryAsync(db => db.PrivacyNotices.Where(n => n.ClinicId == admin.ClinicId).OrderBy(n => n.Version).ToListAsync());
        Assert.Equal([(1, false), (2, true)], notices.Select(n => (n.Version, n.IsCurrent)));
    }

    [SqlServerFact]
    public async Task Database_ShouldRefuseSecondCurrentVersion_AndEditsToPublishedContent()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso 1.");

        await using var db = factory.Database.CreateContext();
        db.Add(new PrivacyNotice(admin.ClinicId, 2, "Aviso 2.", admin.UserId, DateTime.UtcNow));
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2601, Assert.IsType<SqlException>(duplicate.InnerException).Number);
        db.ChangeTracker.Clear();

        var notice = await db.PrivacyNotices.SingleAsync(n => n.ClinicId == admin.ClinicId);
        db.Entry(notice).Property(n => n.Content).CurrentValue = "Texto trocado.";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        // Alterado por fora do sistema: o hash denuncia.
        await db.Database.ExecuteSqlAsync($"UPDATE PrivacyNotices SET Content = 'Texto trocado.' WHERE ClinicId = {admin.ClinicId}");
        var notices = await admin.Client.GetFromJsonAsync<List<PrivacyNoticeResponse>>($"/api/clinics/{admin.ClinicId}/privacy-notices");
        Assert.False(Assert.Single(notices!).ContentIntact);
    }

    [SqlServerFact]
    public async Task PersistenceFailure_ShouldRecordNothing_AndNotClaimSuccess()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var patient = await RegisterAsync(admin, phone);
        factory.Model.Reply("Olá!");
        await ChatAsync(admin, phone, "Oi");

        factory.Failure.Enabled = true;
        string failed;
        try
        {
            factory.Model.CallTool(PrivacyTools.RegisterToolName, new() { ["aceita"] = true }).Reply("Seu aceite foi registrado!");
            failed = await ChatAsync(admin, phone, "Li e aceito", "m1");
        }
        finally
        {
            factory.Failure.Enabled = false;
        }

        Assert.Equal(PrivacyTexts.Reminder, failed);
        Assert.Equal("Pending", (await PrivacyAsync(admin, patient.PatientId))!.Status);

        // O pedido continua em espera, e responder de novo funciona. Repetir a mesma mensagem não duplica.
        factory.Model.Reply("Certo.");
        var accepted = await ChatAsync(admin, phone, "Li e aceito", "m2");
        Assert.StartsWith(PrivacyTexts.AcceptedReply, accepted);
        Assert.Equal(accepted, await ChatAsync(admin, phone, "Li e aceito", "m2"));
        Assert.Single((await PrivacyAsync(admin, patient.PatientId))!.History);
    }

    [SqlServerFact]
    public async Task Dependent_ShouldBeAnsweredOnlyByTheRegisteredGuardian()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var (mariaPhone, joaoPhone) = (NewPhone(), NewPhone());
        var maria = await RegisterAsync(admin, mariaPhone);
        var joao = await RegisterAsync(admin, joaoPhone, "529.982.247-25", "João");

        object Child(Guid guardianPatientId) => new
        {
            guardianPatientId, guardianContactId = maria.ContactId, relationship = "Parent",
            firstName = "Pedro", lastName = "Silva", cpf = ChildCpf, birthDate = "2018-03-02"
        };
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.Client.PostAsJsonAsync("/api/patients/dependents", Child(joao.PatientId))).StatusCode);
        var pedro = await ReadAsync<PatientResponse>(
            await admin.Client.PostAsJsonAsync("/api/patients/dependents", Child(maria.PatientId)));

        // João também pode marcar para Pedro, mas não é o responsável legal: o aceite dele é só dele.
        await QueryAsync(async db =>
        {
            var authorization = new PatientContactAuthorization(pedro.PatientId, joao.ContactId, maria.ContactId);
            authorization.Accept();
            db.Add(authorization);
            return await db.SaveChangesAsync();
        });
        await AcceptAsync(admin, joaoPhone);
        Assert.Equal("Accepted", (await PrivacyAsync(admin, joao.PatientId))!.Status);
        Assert.Equal("Pending", (await PrivacyAsync(admin, pedro.PatientId))!.Status);

        await AcceptAsync(admin, mariaPhone);
        var privacy = await PrivacyAsync(admin, pedro.PatientId);
        Assert.Equal(("Accepted", maria.PatientId), (privacy!.Status, privacy.Guardian!.PatientId));
        var acceptance = Assert.Single(privacy.History);
        Assert.Equal((maria.PatientId, "Maria Silva", "Parent"),
            (acceptance.DeclarantPatientId, acceptance.DeclarantName, acceptance.Relationship));
    }

    [SqlServerFact]
    public async Task Booking_ShouldNotDependOnAcceptance_NorProduceOne()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var service = await ReadAsync<ServiceResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/services", new { name = "Limpeza", durationMinutes = 60, price = 100m }));
        var professional = await ReadAsync<ProfessionalResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/professionals",
            new { firstName = "Ana", lastName = "Souza", specialty = "Estética", email = "ana@clinica.com" }));
        (await admin.Client.PutAsJsonAsync($"/api/professionals/{professional.ProfessionalId}/working-hours",
            Enum.GetValues<DayOfWeek>().Select(d => new { dayOfWeek = d, startTime = "08:00", endTime = "18:00" })))
            .EnsureSuccessStatusCode();
        var phone = NewPhone();
        var patient = await RegisterAsync(admin, phone);
        var day = DateTime.UtcNow.Date.AddDays(3);

        Task<HttpResponseMessage> BookAsync(int hour) => admin.Client.PostAsJsonAsync("/api/appointments", new
        {
            patientId = patient.PatientId, contactId = patient.ContactId, professionalId = professional.ProfessionalId,
            serviceId = service.ServiceId, startAt = DateTime.SpecifyKind(day.AddHours(hour), DateTimeKind.Utc)
        });

        // Pendente: marca, e a pendência continua.
        await ReadAsync<AppointmentResponse>(await BookAsync(13));
        Assert.Equal("Pending", (await PrivacyAsync(admin, patient.PatientId))!.Status);
        Assert.Equal([patient.PatientId], await PendingAsync(admin));

        // Com aceite: marca igual, e as outras regras continuam valendo.
        await AcceptAsync(admin, phone);
        await ReadAsync<AppointmentResponse>(await BookAsync(15));
        Assert.Equal(HttpStatusCode.Conflict, (await BookAsync(15)).StatusCode);
        Assert.Single((await PrivacyAsync(admin, patient.PatientId))!.History);
    }

    [SqlServerFact]
    public async Task OtherClinic_ShouldNotSeePatientsNoticesOrAcceptances()
    {
        var a = await factory.CreateClinicAsync();
        var b = await factory.CreateClinicAsync();
        await PublishAsync(b, "Aviso de B.");
        var phone = NewPhone();
        var patient = await RegisterAsync(b, phone);
        await RefuseAsync(b, phone);
        await ShowAgainAsync(b, phone);
        await AcceptAsync(b, phone);

        foreach (var url in new[]
                 {
                     $"/api/patients/{patient.PatientId}/privacy", $"/api/clinics/{b.ClinicId}/privacy-notices",
                     $"/api/clinics/{b.ClinicId}/privacy-pending"
                 })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await a.Client.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await b.Client.GetAsync(url)).StatusCode);
        }

        // E o filtro do banco, sem passar pela API.
        Assert.NotEmpty(await QueryAsync(x => x.PrivacyRefusals.Where(r => r.ClinicId == b.ClinicId).ToListAsync()));
        await using var db = factory.Database.CreateContext(TestClinicScope.Only(a.ClinicId));
        Assert.Empty(await db.PrivacyNotices.ToListAsync());
        Assert.Empty(await db.PrivacyConsentRequests.ToListAsync());
        Assert.Empty(await db.PrivacyAcceptances.ToListAsync());
        Assert.Empty(await db.PrivacyRefusals.ToListAsync());
        Assert.Empty(await db.PatientGuardianships.ToListAsync());
    }

    // Data deixada pelo modelo antigo: aparece como registro sem prova, e o paciente continua pendente.
    [SqlServerFact]
    public async Task LegacyDate_ShouldNotCountAsAcceptance()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var patient = await RegisterAsync(admin, NewPhone());
        var legacy = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await QueryAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE Patients SET PrivacyAcceptedAt = {legacy} WHERE PatientId = {patient.PatientId}"));

        var privacy = await PrivacyAsync(admin, patient.PatientId);

        Assert.Equal(("Pending", legacy), (privacy!.Status, privacy.UnprovenLegacyRecordAt));
        Assert.Empty(privacy.History);
        Assert.Equal([patient.PatientId], await PendingAsync(admin));
    }

    // Estado atual, última solicitação e histórico são coisas diferentes, e o histórico nunca perde um evento.
    [SqlServerFact]
    public async Task Refusals_ShouldStayInTheHistory_ApartFromTheCurrentState()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var patient = await RegisterAsync(admin, phone);

        await RefuseAsync(admin, phone);
        var refused = await PrivacyAsync(admin, patient.PatientId);
        Assert.Equal(("Pending", "Refused", 1), (refused!.Status, refused.LastRequest!.Status, refused.LastRequest.NoticeVersion));
        var first = Assert.Single(refused.History);
        Assert.Equal(("Refusal", "Não aceito", "Self", patient.PatientId, 1),
            (first.Type, first.EvidenceText, first.Relationship, first.DeclarantPatientId, first.NoticeVersion));

        // Apresentado de novo: espera resposta, e a recusa anterior continua igual.
        await ShowAgainAsync(admin, phone);
        var shown = await PrivacyAsync(admin, patient.PatientId);
        Assert.Equal(("Pending", "Awaiting"), (shown!.Status, shown.LastRequest!.Status));
        Assert.True(shown.LastRequest.PresentedAt > refused.LastRequest.PresentedAt);
        Assert.Equal(first, Assert.Single(shown.History));

        await RefuseAsync(admin, phone, present: false);
        await ShowAgainAsync(admin, phone);
        await AcceptAsync(admin, phone, present: false);

        var accepted = await PrivacyAsync(admin, patient.PatientId);
        Assert.Equal(("Accepted", "Accepted"), (accepted!.Status, accepted.LastRequest!.Status));
        Assert.Equal(["Refusal", "Refusal", "Acceptance"], accepted.History.Select(h => h.Type));
        Assert.Equal(first, accepted.History[0]);
        Assert.Equal(accepted.History.Select(h => h.OccurredAt).Order(), accepted.History.Select(h => h.OccurredAt));

        // Versão nova: a última solicitação ainda é a da versão 1, e isso fica claro.
        await PublishAsync(admin, "Aviso da clínica, revisado.");
        var reopened = await PrivacyAsync(admin, patient.PatientId);
        Assert.Equal(("Pending", 2, 1), (reopened!.Status, reopened.CurrentNoticeVersion, reopened.LastRequest!.NoticeVersion));
        Assert.Equal(3, reopened.History.Count);
    }

    // A mesma mensagem não gera duas recusas, nem se algo furar o controle da aplicação. E nenhuma pode ser editada.
    [SqlServerFact]
    public async Task Database_ShouldRefuseDuplicatedAndEditedRefusals()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var patient = await RegisterAsync(admin, phone);
        await RefuseAsync(admin, phone);

        await using var db = factory.Database.CreateContext();
        var refusal = await db.PrivacyRefusals.SingleAsync(r => r.PatientId == patient.PatientId);
        var columns = string.Join(", ", db.Entry(refusal).Metadata.GetProperties()
            .Select(p => p.Name).Where(name => name != nameof(PrivacyRefusal.PrivacyRefusalId)));
#pragma warning disable EF1002 // Nomes de colunas do próprio modelo.
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO PrivacyRefusals (PrivacyRefusalId, {columns}) SELECT NEWID(), {columns} FROM PrivacyRefusals WHERE PrivacyRefusalId = '{refusal.PrivacyRefusalId}'"));
#pragma warning restore EF1002
        Assert.Equal(2601, duplicate.Number);

        db.Entry(refusal).Property(r => r.RefusedAt).CurrentValue = DateTime.UtcNow;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    // O texto foi trocado direto no banco: é problema do aviso, não uma resposta do paciente.
    [SqlServerFact]
    public async Task TamperedNotice_ShouldNotBeShownAsAccepted_AndKeepTheHistory()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var accepted = await RegisterAsync(admin, phone);
        var pending = await RegisterAsync(admin, NewPhone(), "529.982.247-25", "João");
        await AcceptAsync(admin, phone);
        Assert.Equal("Accepted", (await PrivacyAsync(admin, accepted.PatientId))!.Status);
        Assert.Equal("Pending", (await PrivacyAsync(admin, pending.PatientId))!.Status);

        await QueryAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE PrivacyNotices SET Content = 'Texto trocado.' WHERE ClinicId = {admin.ClinicId}"));

        var compromised = await PrivacyAsync(admin, accepted.PatientId);
        Assert.Equal(("NoticeCompromised", "Accepted"), (compromised!.Status, compromised.LastRequest!.Status));
        Assert.Equal("Acceptance", Assert.Single(compromised.History).Type);
        var other = await PrivacyAsync(admin, pending.PatientId);
        Assert.Equal("NoticeCompromised", other!.Status);
        Assert.Empty(other.History);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.Client.GetAsync($"/api/clinics/{admin.ClinicId}/privacy-pending")).StatusCode);
        Assert.Equal(1, await QueryAsync(db => db.PrivacyAcceptances.CountAsync(a => a.ClinicId == admin.ClinicId)));

        // Publicar de novo resolve: o paciente volta a ficar pendente, com o aceite antigo no histórico.
        await PublishAsync(admin, "Aviso da clínica.");
        var republished = await PrivacyAsync(admin, accepted.PatientId);
        Assert.Equal("Pending", republished!.Status);
        Assert.Single(republished.History);
        Assert.Equal(2, (await PendingAsync(admin)).Count);
    }

    [SqlServerTheory]
    [InlineData("Li e aceito")]
    [InlineData("Não aceito")]
    [InlineData("Quero ver o aviso")]
    public async Task SharedPhone_ShouldHandOff_WithoutTouchingAnyPatient(string answer)
    {
        // Outra clínica, com o mesmo telefone e um adulto só: nada do que acontece aqui chega lá.
        var other = await factory.CreateClinicAsync();
        await PublishAsync(other, "Aviso da outra clínica.");
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var maria = await RegisterAsync(admin, phone);
        var joao = await RegisterAsync(admin, phone, "529.982.247-25", "João");
        var inOther = await RegisterAsync(other, phone);
        Task<List<Patient>> PatientsAsync() => QueryAsync(db => db.Patients.AsNoTracking()
            .Where(p => p.ClinicId == admin.ClinicId).OrderBy(p => p.PatientId).ToListAsync());
        var before = await PatientsAsync();
        factory.Model.Reply("Olá!");

        Assert.EndsWith(PrivacyTexts.IdentityUnclearReply, await ChatAsync(admin, phone, "Oi"));
        Assert.Equal(PrivacyTexts.IdentityHandoffReply, await ChatAsync(admin, phone, answer, "m1"));
        Assert.Equal(PrivacyTexts.IdentityHandoffReply, await ChatAsync(admin, phone, answer, "m1"));
        Assert.Equivalent(before, await PatientsAsync(), strict: true);

        foreach (var patientId in new[] { maria.PatientId, joao.PatientId })
        {
            var privacy = await PrivacyAsync(admin, patientId);
            Assert.Equal("Pending", privacy!.Status);
            Assert.Null(privacy.LastRequest);
            Assert.Empty(privacy.History);
        }

        var waiting = await admin.Client.GetStringAsync("/api/dev/conversations/human");
        Assert.Contains("Confirmar de quem", waiting);

        await AcceptAsync(other, phone);
        Assert.Equal("Accepted", (await PrivacyAsync(other, inOther.PatientId))!.Status);
        Assert.Equal(0, await QueryAsync(db => db.PrivacyAcceptances.CountAsync(a => a.ClinicId == admin.ClinicId)));
        Assert.Equal(0, await QueryAsync(db => db.PrivacyRefusals.CountAsync(x => x.ClinicId == admin.ClinicId)));
    }

    // Bancos que já rodaram a primeira migration desta funcionalidade guardavam só a última recusa.
    [SqlServerFact]
    public async Task Migration_ShouldMoveExistingRefusalToTheHistory()
    {
        using var old = new SqlServerApiFactory();
        await old.Database.MigrateAsync("20261222151016_AddPrivacyNoticesAndAcceptances");
        var clinic = new Clinic("Clínica", "+5511911110000", "Rua A, 100");
        var contact = new Contact("+5511955554444");
        var patient = new Patient("Maria", "Silva", "hmac", "cifrado");
        patient.AssignToClinic(clinic.ClinicId);
        var notice = new PrivacyNotice(clinic.ClinicId, 1, "Aviso.", Guid.NewGuid(), DateTime.UtcNow);
        var (conversation, shown, refusal) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var at = new DateTime(2026, 12, 22, 16, 0, 0);

        await using (var db = old.Database.CreateContext())
        {
            db.AddRange(clinic, contact, patient, notice);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO Conversations (ConversationId, ClinicId, ContactId, Status, CreatedAt, LastMessageAt, Version)
                VALUES ({conversation}, {clinic.ClinicId}, {contact.ContactId}, 1, {at}, {at}, NEWID());
                INSERT INTO ConversationMessages (MessageId, ConversationId, Sequence, Role, Content, CreatedAt)
                VALUES ({shown}, {conversation}, 1, {MessageRole.Assistant}, 'Aviso.', {at}),
                       ({refusal}, {conversation}, 2, {MessageRole.Patient}, N'Não aceito', {at});
                INSERT INTO PrivacyConsentRequests (PrivacyConsentRequestId, ClinicId, PatientId, PrivacyNoticeId,
                    DeclarantPatientId, ConversationId, NoticeMessageId, PromptMessageId, Status, PresentedAt, RefusedAt, RefusalMessageId)
                VALUES (NEWID(), {clinic.ClinicId}, {patient.PatientId}, {notice.PrivacyNoticeId}, {patient.PatientId},
                    {conversation}, {shown}, {shown}, {PrivacyRequestStatus.Refused}, {at}, {at}, {refusal});
                """);
        }

        await old.Database.MigrateAsync();

        await using var migrated = old.Database.CreateContext();
        var moved = await migrated.PrivacyRefusals.SingleAsync();
        Assert.Equal((patient.PatientId, patient.PatientId, PatientRelationship.Self, contact.ContactId, at),
            (moved.PatientId, moved.DeclarantPatientId, moved.Relationship, moved.DeclarantContactId, moved.RefusedAt));
        Assert.Equal((shown, refusal, "Não aceito", notice.ContentHash),
            (moved.NoticeMessageId, moved.EvidenceMessageId, moved.EvidenceText, moved.NoticeContentHash));
        Assert.Equal(PrivacyRequestStatus.Refused, (await migrated.PrivacyConsentRequests.SingleAsync()).Status);
    }

    // Apagar a conversa (a pedido ou pela retenção) não apaga a prova das respostas.
    [SqlServerFact]
    public async Task DeletingTheConversation_ShouldKeepTheEvidence()
    {
        var admin = await factory.CreateClinicAsync();
        await PublishAsync(admin, "Aviso da clínica.");
        var phone = NewPhone();
        var patient = await RegisterAsync(admin, phone);
        await RefuseAsync(admin, phone);
        await ShowAgainAsync(admin, phone);
        await AcceptAsync(admin, phone, present: false);
        var conversationId = await QueryAsync(db => db.Conversations
            .Where(c => c.ClinicId == admin.ClinicId).Select(c => c.ConversationId).SingleAsync());

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.Client.DeleteAsync($"/api/dev/conversations/{conversationId}")).StatusCode);

        var privacy = await PrivacyAsync(admin, patient.PatientId);
        Assert.Equal("Accepted", privacy!.Status);
        Assert.Equal(["Não aceito", "Li e aceito"], privacy.History.Select(h => h.EvidenceText));
    }
}
