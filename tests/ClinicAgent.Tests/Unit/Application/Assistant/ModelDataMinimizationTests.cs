using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// O que chega de verdade ao IChatClient: prompt, histórico, chamadas, resultados e esquema das ferramentas.
// Confere o que foi enviado, não o que as ferramentas devolvem por dentro.
public class ModelDataMinimizationTests
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly DateTime Tuesday9 = SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9);
    private static readonly DateTime Tuesday14 = SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 14);

    private static string Json(object? value) => JsonSerializer.Serialize(value, Readable);

    // Tudo o que saiu para o modelo, em todas as chamadas.
    private static string Sent(AssistantTestContext ctx) => string.Join("\n", ctx.Model.Calls.SelectMany(call =>
        call.Messages.SelectMany(m => m.Contents).Select(content => content switch
        {
            TextContent text => text.Text,
            FunctionCallContent called => $"{called.Name} {Json(called.Arguments)}",
            FunctionResultContent result => Json(result.Result),
            _ => throw new InvalidOperationException($"Conteúdo não previsto: {content.GetType().Name}")
        })
        .Concat(call.Options!.Tools!.OfType<AIFunction>().Select(t => $"{t.Name} {t.Description} {t.JsonSchema.GetRawText()}"))));

    private static string LastResult(AssistantTestContext ctx) => Json(ctx.Model.ToolResultsInLastCall().Last().Result);

    private static List<JsonElement> LastList(AssistantTestContext ctx)
    {
        using var document = JsonDocument.Parse(LastResult(ctx));
        return document.RootElement.GetProperty("data").EnumerateArray().Select(item => item.Clone()).ToList();
    }

    private static void AssertNoInternalData(string sent, params Patient[] patients)
    {
        Assert.DoesNotMatch(new Regex("[0-9a-f]{8}-?([0-9a-f]{4}-?){3}[0-9a-f]{12}", RegexOptions.IgnoreCase), sent);

        foreach (var patient in patients)
        {
            Assert.DoesNotContain(patient.LastName, sent, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(patient.CpfHmac, sent);
            Assert.DoesNotContain(patient.CpfEncrypted, sent);
            Assert.DoesNotContain(patient.Email!, sent);
        }
    }

    private static async Task ListPatientsAsync(AssistantTestContext ctx, string message = "Para quem eu posso marcar?")
    {
        ctx.Model.CallTool("ListarPacientes").Reply("Para quem é a consulta?");
        await ctx.SendAsync(message);
    }

    [Fact]
    public async Task SimpleName_ShouldSendOnlyTheFirstName()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();

        await ListPatientsAsync(ctx);

        Assert.Contains("[{\"patientId\":\"paciente-1\",\"name\":\"Maria\"}]", LastResult(ctx));
        AssertNoInternalData(Sent(ctx), ctx.Scheduling.Patient);
    }

    [Fact]
    public async Task CompoundName_ShouldNotSendMoreThanTheFirstName()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var patient = await ctx.AddPatientAsync("João Pedro", "Almeida da Costa");

        await ListPatientsAsync(ctx, "É para o João");

        Assert.Equal(["João", "Maria"], LastList(ctx).Select(p => p.GetProperty("name").GetString()!).Order());
        var sent = Sent(ctx);
        AssertNoInternalData(sent, ctx.Scheduling.Patient, patient);
        Assert.DoesNotContain("Pedro", sent);
        Assert.DoesNotContain("Almeida", sent);
        Assert.DoesNotContain("Costa", sent);
    }

    [Theory]
    [InlineData("João", "Silva", "João", "Costa", "João S.", "João C.")]
    [InlineData("João", "da Silva", "JOAO", "dos Santos Lima", "João S.", "JOAO S. L.")]
    [InlineData("João", "Silva", "João", "Soares", "João Sil.", "João Soa.")] // mesma inicial
    [InlineData("Ana Paula", "Lima", "Ana Clara", "Lima", "Ana Paula", "Ana Clara")] // o nome já basta
    [InlineData("João", "Lima", "João Pedro", "Lima", "João", "João Pedro")] // paciente e dependente
    [InlineData("Li", "Xá", "Li", "Xé", "Li", "Li")] // abreviar não diferencia: não manda nada a mais
    public async Task SameFirstName_ShouldBeToldApart_WithTheLeastPossible(
        string firstA, string lastA, string firstB, string lastB, string expectedA, string expectedB)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var a = await ctx.AddPatientAsync(firstA, lastA);
        var b = await ctx.AddPatientAsync(firstB, lastB);

        await ListPatientsAsync(ctx, $"É para {firstA.Split(' ')[0]}");

        var listed = LastList(ctx);
        Assert.Equal(3, listed.Select(p => p.GetProperty("patientId").GetString()).Distinct().Count());
        Assert.Equal(new[] { expectedA, expectedB, "Maria" }.Order(), listed.Select(p => p.GetProperty("name").GetString()!).Order());
        AssertNoInternalData(Sent(ctx), a, b);
    }

    [Fact]
    public async Task SameFirstName_ShouldBookForTheChosenPatient()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        var chosen = await ctx.AddPatientAsync("João", "Costa");
        ctx.Model.Reply("Terça às 9h?");
        await ctx.SendAsync("É para o João C.");
        var reference = Regex.Match(ctx.Model.Calls[0].Messages[0].Text, @"(paciente-\d) = João C\.").Groups[1].Value;
        ctx.Model
            .CallTool("ListarPacientes")
            .CallTool("MarcarConsulta", new()
            {
                ["patientId"] = reference, ["professionalId"] = "profissional-1", ["serviceId"] = "servico-1",
                ["inicio"] = "2026-12-08T09:00"
            })
            .Reply("Reservei terça às 9h. Confirma?");

        await ctx.SendAsync("Isso, terça às 9h");

        // A referência é a mesma no prompt e na lista de pacientes, e leva ao paciente certo.
        Assert.Contains($"Paciente já citado: {reference} = João C.", ctx.Model.Calls[^1].Messages[0].Text);
        Assert.Contains($"{{\"patientId\":\"{reference}\",\"name\":\"João C.\"}}", Sent(ctx));
        Assert.Equal(chosen.PatientId, Assert.Single(await ctx.AppointmentsAsync()).PatientId);
        AssertNoInternalData(Sent(ctx), chosen);
    }

    [Theory]
    [InlineData("Marca para o João Costa às 9h", "João C.", "João Costa", 1)]
    [InlineData("é pro joao da costa", "João C.", "João Costa", 1)] // o próprio paciente escreveu; o cadastro não acrescenta nada
    [InlineData("João Costa Lima, por favor", "João C. L.", "João Costa Lima", 1)]
    [InlineData("Marca para o João cedo", null, null, 2)] // "cedo" não é sobrenome
    [InlineData("Marca para o João Pereira", null, null, 2)] // sobrenome que ninguém tem
    public async Task LastNameWrittenByThePatient_ShouldTellWhichNamesakeItIs(
        string message, string? minimal, string? cited, int listed)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.AddPatientAsync("João", "Silva");
        await ctx.AddPatientAsync("João", minimal == "João C. L." ? "Costa Lima" : "Costa");
        ctx.Model.Reply("Certo.");

        await ctx.SendAsync(message);

        var prompt = ctx.Model.Calls[0].Messages[0].Text;
        Assert.Equal(listed, Regex.Count(prompt, "- Paciente já citado: "));
        Assert.DoesNotContain("Silva", Sent(ctx));

        if (minimal is null)
            Assert.DoesNotContain("Costa", Sent(ctx));
        else
            Assert.Contains($"= {minimal}, o mesmo que \"{cited}\" nesta conversa.", prompt);
    }

    [Fact]
    public async Task PatientAndDependentWithSimilarNames_ShouldKeepTheirOwnAppointments()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var parent = await ctx.AddPatientAsync("João", "Pereira");
        var child = await ctx.AddPatientAsync("João Pedro", "Pereira");
        await ctx.BookForAsync(parent, Tuesday9);
        await ctx.BookForAsync(child, Tuesday14);
        ctx.Model.CallTool("ListarPacientes").CallTool("ListarMinhasConsultas").Reply("Vocês têm duas consultas.");

        await ctx.SendAsync("Quais são as nossas consultas?");

        var results = ctx.Model.Calls[^1].Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
            .Select(r => JsonDocument.Parse(Json(r.Result)).RootElement.GetProperty("data").EnumerateArray().ToList()).ToList();
        var references = results[0].ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("patientId").GetString());

        Assert.Equal(
            [("2026-12-08T09:00", references["João"], "João"), ("2026-12-08T14:00", references["João Pedro"], "João Pedro")],
            results[1].Select(a => (a.GetProperty("start").GetString(), a.GetProperty("patientId").GetString(),
                a.GetProperty("patientName").GetString())));
        AssertNoInternalData(Sent(ctx), parent, child);
    }

    [Fact]
    public async Task Appointments_ShouldKeepWhatTheModelNeeds_WithoutLastNames()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        await ctx.Scheduling.BookAndConfirmAsync(Tuesday9);
        ctx.Model.CallTool("ListarMinhasConsultas").Reply("Você tem uma consulta.");

        await ctx.SendAsync("Quais são as minhas consultas?");

        Assert.Equal(
            "{\"success\":true,\"data\":[{\"appointmentId\":\"consulta-1\",\"status\":\"Confirmed\",\"start\":\"2026-12-08T09:00\"," +
            "\"end\":\"2026-12-08T10:00\",\"patientId\":\"paciente-1\",\"patientName\":\"Maria\",\"serviceName\":\"Limpeza de pele\"," +
            "\"professionalName\":\"Ana Souza\"}]}",
            LastResult(ctx));
        AssertNoInternalData(Sent(ctx), ctx.Scheduling.Patient);
    }

    [Theory]
    [InlineData("CancelarConsulta")]
    [InlineData("RemarcarConsulta")]
    public async Task ChangingTheAppointmentOfOneOfTwoJoaos_ShouldNotTouchTheOther(string tool)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var other = await ctx.AddPatientAsync("João", "Silva");
        var chosen = await ctx.AddPatientAsync("João", "Costa");
        var untouched = await ctx.BookForAsync(other, Tuesday9);
        var changed = await ctx.BookForAsync(chosen, Tuesday14);
        ctx.Model.CallTool("ListarMinhasConsultas").Reply("Qual delas?");
        await ctx.SendAsync("Preciso mudar uma consulta do João");
        var reference = LastList(ctx).Single(a => a.GetProperty("patientName").GetString() == "João C.")
            .GetProperty("appointmentId").GetString();
        var arguments = new Dictionary<string, object?> { ["appointmentId"] = reference };

        if (tool == "RemarcarConsulta")
            arguments["novoInicio"] = "2026-12-08T16:00";

        ctx.Model.CallTool(tool, arguments).Reply("Certo.");

        await ctx.SendAsync("A das 14h");

        // O prompt repete as consultas com as mesmas referências.
        Assert.Matches($@"{reference} \(Limpeza de pele, 2026-12-08T14:00, paciente-\d = João C\.\)", ctx.Model.Calls[^1].Messages[0].Text);
        var appointments = await ctx.AppointmentsAsync();
        Assert.Equal(AppointmentStatus.Confirmed, appointments.Single(a => a.AppointmentId == untouched.AppointmentId).Status);
        Assert.NotEqual(AppointmentStatus.Confirmed, appointments.Single(a => a.AppointmentId == changed.AppointmentId).Status);
        Assert.All(appointments.Where(a => a.AppointmentId != untouched.AppointmentId), a => Assert.Equal(chosen.PatientId, a.PatientId));
        Assert.Equal(tool == "RemarcarConsulta" ? 3 : 2, appointments.Count);
        AssertNoInternalData(Sent(ctx), other, chosen);
    }

    [Fact]
    public async Task IdenticalNames_ShouldNotSendMoreData_AndTellTheModelNotToChoose()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var a = await ctx.AddPatientAsync("João", "Pereira");
        var b = await ctx.AddPatientAsync("João", "Pereira");

        await ListPatientsAsync(ctx, "É para o João");

        Assert.Equal(["João", "João", "Maria"], LastList(ctx).Select(p => p.GetProperty("name").GetString()!).Order());
        Assert.Matches(@"paciente-\d e paciente-\d têm o mesmo nome", ctx.Model.Calls[0].Messages[0].Text);
        AssertNoInternalData(Sent(ctx), a, b);
    }

    [Fact]
    public async Task HomonymOfAnotherClinic_ShouldNotChangeWhatIsSent()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var otherClinic = new Clinic("Outra Clínica", "+5511000000001", "Rua B, 200");
        ctx.Scheduling.Context.Add(otherClinic);
        await ctx.Scheduling.Context.SaveChangesAsync();
        await ctx.AddPatientAsync("Maria", "Pereira", otherClinic.ClinicId);

        await ListPatientsAsync(ctx);

        Assert.Equal("Maria", Assert.Single(LastList(ctx)).GetProperty("name").GetString());
    }

    // Todas as ferramentas de agenda, com sucesso, com argumento recusado e com a segunda chance do backend.
    [Fact]
    public async Task EveryTool_ShouldNotAddInternalIdsOrPersonalData()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var child = await ctx.AddPatientAsync("Pedro", "Oliveira");
        var slot = new Dictionary<string, object?> { ["professionalId"] = "profissional-1", ["serviceId"] = "servico-1", ["data"] = "2026-12-08" };
        Dictionary<string, object?> Book(string patient) => new()
        {
            ["patientId"] = patient, ["professionalId"] = "profissional-1", ["serviceId"] = "servico-1", ["inicio"] = "2026-12-08T09:00"
        };

        ctx.Model.CallTool("ListarServicos").CallTool("ListarProfissionais").CallTool("ListarPacientes")
            .CallTool("ListarHorariosLivres", slot).CallTool("MarcarConsulta", Book("pedro-123")).Reply("Um momento.")
            .CallTool("MarcarConsulta", Book("paciente-1")).Reply("Reservei terça às 9h. Confirma?");
        await ctx.SendAsync("Quero marcar para o Pedro, terça às 9h");
        ctx.Model.CallTool("ConfirmarConsulta", new() { ["appointmentId"] = "consulta-9" })
            .CallTool("ConfirmarConsulta", new() { ["appointmentId"] = "consulta-1" }).Reply("Confirmada.");
        await ctx.SendAsync("Confirmo");
        ctx.Model.CallTool("ListarMinhasConsultas")
            .CallTool("RemarcarConsulta", new() { ["appointmentId"] = "consulta-1", ["novoInicio"] = "2026-12-08T15:00" }).Reply("Remarcada.");
        await ctx.SendAsync("Preciso remarcar para as 15h");
        ctx.Model.CallTool("CancelarConsulta", new() { ["appointmentId"] = "consulta-1" }).Reply("Cancelada.");
        await ctx.SendAsync("Melhor cancelar");

        // Cada caminho aconteceu mesmo.
        var sent = Sent(ctx);
        Assert.Contains("Valores que existem: ", sent);
        Assert.Contains(HandleChatMessageUseCase.CorrectionMessage, sent);
        Assert.Equal(
            ["CancelarConsulta", "ConfirmarConsulta", "MarcarConsulta", "RemarcarConsulta"],
            (await ctx.ExecutionsAsync()).Where(e => e.Status == ToolExecutionStatus.Succeeded).Select(e => e.ToolName).Order());

        AssertNoInternalData(sent, ctx.Scheduling.Patient, child);
        Assert.DoesNotContain(ctx.Scheduling.Contact.PhoneNumber, sent);
    }
}
