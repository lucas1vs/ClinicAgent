using System.Text.Json;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Tests.Unit.Application.Scheduling;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

public class ToolArgumentValidatorTests
{
    // Como o Ollama entrega os argumentos: valores JSON.
    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);

    [Theory]
    [InlineData("MarcarConsulta", "patientId", "1")]
    [InlineData("MarcarConsulta", "patientId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("MarcarConsulta", "inicio", "amanhã às 9h")]
    [InlineData("MarcarConsulta", "serviceId", null)]
    [InlineData("ConfirmarConsulta", "appointmentId", "id da consulta")]
    [InlineData("CancelarConsulta", "appointmentId", "")]
    public async Task MalformedArgument_ShouldBeExplainedToTheModel_WithoutRecordOrHandoff(string tool, string argument, string? value)
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var booking = tool == "MarcarConsulta";

        // Confirmar e cancelar só são oferecidos quando existe uma reserva.
        if (!booking)
            await ctx.Scheduling.BookAsync(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9));

        var arguments = booking ? ctx.BookArguments() : [];
        arguments[argument] = Json(value);
        ctx.Model.CallTool(tool, arguments).Reply("Pode me dizer de novo?");

        var result = await ctx.SendAsync("Pode ser");

        var error = Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result).GetRawText();
        Assert.Contains(argument, error);
        Assert.Contains("Nada foi feito", error);
        Assert.Equal(ConversationStatus.Assistant, result.Status);
        Assert.Empty(await ctx.ExecutionsAsync());
        Assert.Equal(booking ? [] : [AppointmentStatus.Pending], (await ctx.AppointmentsAsync()).Select(a => a.Status));
    }

    [Fact]
    public async Task ModelMayCorrectTheArgument_InTheSameMessage()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        var wrong = ctx.BookArguments();
        wrong["patientId"] = "Maria";
        ctx.Model.CallTool("MarcarConsulta", wrong).CallTool("MarcarConsulta", ctx.BookArguments()).Reply("Reservei terça às 9h.");

        await ctx.SendAsync("Quero terça às 9h");

        Assert.Equal(SchedulingTestContext.Local(SchedulingTestContext.Tuesday, 9), Assert.Single(await ctx.AppointmentsAsync()).StartAt);
        Assert.Equal(ToolExecutionStatus.Succeeded, Assert.Single(await ctx.ExecutionsAsync()).Status);
    }

    [Fact]
    public async Task OptionalArgument_ExplicitNull_ShouldUseTheDefault()
    {
        await using var ctx = await AssistantTestContext.CreateAsync();
        ctx.Model.CallTool("ListarHorariosLivres", new()
        {
            ["professionalId"] = Json(ctx.Scheduling.Professional.ProfessionalId),
            ["serviceId"] = Json(ctx.Scheduling.Service.ServiceId),
            ["data"] = Json("2026-12-08"),
            ["dias"] = Json(null)
        }).Reply("Temos às 8h.");

        await ctx.SendAsync("Quais horários amanhã?");

        Assert.Contains("2026-12-08T08:00", Json(Assert.Single(ctx.Model.ToolResultsInLastCall()).Result).GetRawText());
    }
}
