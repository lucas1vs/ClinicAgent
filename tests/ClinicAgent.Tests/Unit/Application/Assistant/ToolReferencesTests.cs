using System.Text.Json;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// O modelo só vê referências curtas; o servidor é quem sabe a que id cada uma corresponde.
public class ToolReferencesTests
{
    private static Dictionary<string, object?> Book(string patient, string service = "servico-1") => new()
    {
        ["patientId"] = patient, ["professionalId"] = "profissional-1", ["serviceId"] = service, ["inicio"] = "2026-12-08T09:00"
    };

    private static string LastResult(AssistantTestContext ctx) =>
        JsonSerializer.Serialize(ctx.Model.ToolResultsInLastCall().Last().Result, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

    [Fact]
    public async Task Model_ShouldNeverSeeDatabaseIds()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("ListarPacientes").CallTool("MarcarConsulta", Book("paciente-1"))
            .CallTool("ListarMinhasConsultas").Reply("Reservei terça às 9h.");

        await ctx.SendAsync("Quero terça às 9h");

        var appointment = Assert.Single(await ctx.AppointmentsAsync());
        Assert.Equal(ctx.Scheduling.Patient.PatientId, appointment.PatientId);

        var seen = JsonSerializer.Serialize(ctx.Model.Calls[^1].Messages, AIJsonUtilities.DefaultOptions) +
            string.Concat(ctx.Model.Calls[0].Options!.Tools!.OfType<AIFunction>().Select(t => t.JsonSchema.GetRawText()));
        Assert.Contains("consulta-1", seen);
        Assert.DoesNotMatch("[0-9a-f]{8}-[0-9a-f]{4}-", seen);
        Assert.DoesNotContain("uuid", seen);

        // O registro interno guarda o id de verdade.
        Assert.Contains(appointment.AppointmentId.ToString(), Assert.Single(await ctx.ExecutionsAsync()).ResultJson);
    }

    [Theory]
    [InlineData("servico-1")] // de outro tipo
    [InlineData("paciente-9")] // não existe
    [InlineData("paciente-maria-silva")] // inventado
    public async Task UnknownReference_ShouldBeRefused_ShowingTheOnesThatExist(string patient)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", Book(patient)).Reply("Um momento.");

        await ctx.SendAsync("Quero terça às 9h");

        Assert.Contains("paciente-1 (Maria)", LastResult(ctx));
        Assert.Empty(await ctx.AppointmentsAsync());
        Assert.Empty(await ctx.ExecutionsAsync());
    }

    [Fact]
    public async Task Options_ShouldOnlyShowWhatBelongsToTheContact()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.Scheduling.BookAndConfirmAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));
        var (stranger, _) = await ctx.AddContactWithAppointmentAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 14));
        ctx.Model.CallTool("CancelarConsulta", new() { ["appointmentId"] = "consulta-2" }).Reply("Não encontrei.");

        await ctx.SendAsync("Cancela a consulta 2", ctx.Session with { ContactId = stranger.ContactId });

        Assert.Contains("consulta-1 (Limpeza de pele, paciente-1 = João, 2026-12-08T14:00", LastResult(ctx));
        Assert.DoesNotContain("T09:00", LastResult(ctx));
        Assert.DoesNotContain("Maria", LastResult(ctx));
        Assert.DoesNotContain("Pereira", LastResult(ctx));
        Assert.All(await ctx.AppointmentsAsync(), a => Assert.Equal(AppointmentStatus.Confirmed, a.Status));
    }

    [Fact]
    public async Task SameService_ShouldKeepItsReference_FromThePromptToTheTool()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Scheduling.Context.Add(new Service(ctx.Scheduling.Clinic.ClinicId, "Avaliação", 30, 80m));
        await ctx.Scheduling.Context.SaveChangesAsync();
        ctx.Model.CallTool("ListarServicos").Reply("Temos dois serviços.");

        await ctx.SendAsync("Quais serviços?");

        Assert.Contains("servico-2: Limpeza de pele", ctx.Model.Calls[0].Messages[0].Text);
        Assert.Contains("\"serviceId\":\"servico-2\",\"name\":\"Limpeza de pele\"", LastResult(ctx));
    }

    [Fact]
    public async Task ReferenceInTheReply_ShouldNotReachThePatient()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Temos Limpeza de pele (servico-1) com a Ana Souza.");

        Assert.Equal("Temos Limpeza de pele com a Ana Souza.", (await ctx.SendAsync("O que vocês fazem?")).Reply);
    }

    [Fact]
    public async Task OnlyTheLastTextOfTheModel_ShouldBeTheReply()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallToolSaying("Vou verificar os horários...", "ListarServicos").Reply("Temos Limpeza de pele.");

        Assert.Equal("Temos Limpeza de pele.", (await ctx.SendAsync("O que vocês fazem?")).Reply);
    }

    [Fact]
    public async Task Prompt_ShouldSpellOutTheComingDates()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.Reply("Olá!");

        await ctx.SendAsync("Oi");

        var prompt = ctx.Model.Calls[0].Messages[0].Text;
        Assert.Contains("- hoje, segunda-feira, 07/12/2026: 2026-12-07", prompt);
        Assert.Contains("- amanhã, terça-feira, 08/12/2026: 2026-12-08", prompt);
    }

    [Theory]
    [InlineData("Pode ser quarta-feira às 14h?", "quarta-feira = 2026-12-09 (09/12/2026)")]
    [InlineData("QUINTA de manhã", "quinta-feira = 2026-12-10 (10/12/2026)")]
    [InlineData("tem horário amanhã?", "amanhã = 2026-12-08 (08/12/2026)")]
    [InlineData("depois de amanhã eu posso", "depois de amanhã = 2026-12-09 (09/12/2026)")]
    [InlineData("na segunda", "segunda-feira = 2026-12-07 (hoje) ou 2026-12-14")]
    public async Task DaysMentionedByThePatient_ShouldBeResolvedByTheServer(string message, string expected)
    {
        await using var ctx = await AssistantTestContext.CreateAsync(); // "agora" é segunda, 07/12/2026
        ctx.Model.Reply("Certo.").Reply("Certo.");

        await ctx.SendAsync(message);
        Assert.Contains($"- {expected}", ctx.Model.Calls[0].Messages[0].Text);

        // Continua valendo com a data de quando foi dito.
        ctx.Scheduling.Time.Advance(TimeSpan.FromDays(1));
        await ctx.SendAsync("Isso mesmo");
        Assert.Contains($"- {expected}", ctx.Model.Calls[1].Messages[0].Text);
    }

    [Fact]
    public async Task Prompt_ShouldBringTheReferencesTheModelNeeds_WithoutPatientNames()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?");
        await ctx.SendAsync("Pode marcar");
        ctx.Model.CallTool("ConfirmarConsulta", new() { ["appointmentId"] = "consulta-1" }).Reply("Certo.");

        await ctx.SendAsync("Confirmo");

        var prompt = ctx.Model.Calls[2].Messages[0].Text;
        Assert.Contains("Paciente desta conversa: paciente-1. As consultas", prompt);
        Assert.Contains("consulta-1 (Limpeza de pele, 2026-12-08T09:00)", prompt);
        Assert.DoesNotContain(ctx.Scheduling.Patient.FirstName, prompt);
        Assert.Equal(AppointmentStatus.Confirmed, Assert.Single(await ctx.AppointmentsAsync()).Status);

        // Confirmada, deixa de ir para o modelo.
        ctx.Model.Reply("Certo.");
        await ctx.SendAsync("Obrigada");
        Assert.DoesNotContain("consulta-1", ctx.Model.Calls[^1].Messages[0].Text);
    }

    [Fact]
    public async Task PatientsAlreadyMentioned_ShouldKeepTheirReference_OnlyByFirstName()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var s = ctx.Scheduling;
        var pedro = new Patient("Pedro", "Oliveira", "hmac-pedro", "cifrado");
        pedro.AssignToClinic(s.Clinic.ClinicId);
        pedro.SetBirthDate(new DateOnly(2018, 3, 2), SchedulingTestContext.Monday);
        pedro.SetEmail("pedro@email.com");
        pedro.MarkEmailAsVerified();
        var authorization = new PatientContactAuthorization(pedro.PatientId, s.Contact.ContactId, s.Contact.ContactId);
        authorization.Accept();
        s.Context.AddRange(pedro, authorization);
        await s.Context.SaveChangesAsync();
        ctx.Model.Reply("Claro.").Reply("Qual horário?").Reply("Certo.");

        await ctx.SendAsync("Quero marcar uma consulta");
        await ctx.SendAsync("É para o Pedro");
        await ctx.SendAsync("Às 9h");

        // Ninguém foi citado: nenhum nome vai para o modelo.
        Assert.DoesNotContain("Pedro", ctx.Model.Calls[0].Messages[0].Text);

        foreach (var call in ctx.Model.Calls.Skip(1))
        {
            Assert.Matches("Paciente já citado: paciente-1 = Pedro", call.Messages[0].Text);
            Assert.DoesNotContain("Oliveira", call.Messages[0].Text);
            Assert.DoesNotContain(s.Patient.FirstName, call.Messages[0].Text);
        }
    }

    [Theory]
    [InlineData("Quais serviços vocês fazem?", false)]
    [InlineData("Preciso remarcar", true)]
    [InlineData("Quero cancelar a consulta", true)]
    public async Task ConfirmedAppointments_ShouldGoToTheModel_OnlyToBeChanged(string message, bool expected)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h. Confirma?")
            .CallTool("ConfirmarConsulta", new() { ["appointmentId"] = "consulta-1" }).Reply("Certo.").Reply("Certo.");
        await ctx.SendAsync("Pode marcar");
        await ctx.SendAsync("Confirmo");

        await ctx.SendAsync(message);

        Assert.Equal(expected, ctx.Model.Calls[^1].Messages[0].Text
            .Contains("Consulta confirmada: consulta-1 (Limpeza de pele, 2026-12-08T09:00)."));
    }

    [Fact]
    public async Task OnlyPatient_WhenAlreadyNamed_ShouldNotLookLikeAnotherPerson()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var name = ctx.Scheduling.Patient.FirstName;
        ctx.Model.Reply("Certo.");

        await ctx.SendAsync($"Oi, aqui é {name}");

        Assert.Contains($"Paciente desta conversa: paciente-1, {name}. As consultas", ctx.Model.Calls[0].Messages[0].Text);
    }
}
