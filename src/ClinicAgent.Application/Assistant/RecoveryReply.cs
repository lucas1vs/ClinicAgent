using System.Globalization;
using System.Text;
using System.Text.Json;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Assistant;

// Resposta montada pelo código quando o modelo não conseguiu responder depois de uma operação concluída.
// Usa SOMENTE o resultado gravado em ToolExecution (Succeeded); nada é inventado sobre o agendamento.
public static class RecoveryReply
{
    public const string Closing =
        "Tive um problema para continuar a conversa. Se precisar de mais alguma coisa, é só mandar outra mensagem.";

    // Devolve null quando não há operação concluída para relatar.
    public static string? Build(IEnumerable<ToolExecution> executions)
    {
        var lines = Describe(executions);

        if (lines.Count == 0)
            return null;

        var reply = new StringBuilder();

        foreach (var line in lines)
            reply.AppendLine(line);

        reply.Append(Closing);
        return reply.ToString();
    }

    // Uma frase por operação concluída, na ordem em que aconteceram.
    public static IReadOnlyList<string> Describe(IEnumerable<ToolExecution> executions) => executions
        .Where(e => e.Status == ToolExecutionStatus.Succeeded && e.ResultJson is not null)
        .OrderBy(e => e.StartedAt)
        .Select(Describe)
        .OfType<string>()
        .ToList();

    // Início gravado da consulta, no horário da clínica. Null quando a operação não guarda horário.
    public static DateTime? ReadStart(ToolExecution execution)
    {
        if (execution.ResultJson is null)
            return null;

        using var document = JsonDocument.Parse(execution.ResultJson);
        return ToolExecutionGuard.TryGet(document.RootElement, "data", out var data) ? ReadStart(data) : null;
    }

    // Confirmação do aceite ou da recusa, se foi gravada nesta mensagem.
    public static string? DescribePrivacy(IEnumerable<ToolExecution> executions) => executions
        .Where(e => e is { ToolName: PrivacyTools.RegisterToolName, Status: ToolExecutionStatus.Succeeded, ResultJson: not null })
        .Select(Describe)
        .FirstOrDefault();

    private static string? Describe(ToolExecution execution)
    {
        using var document = JsonDocument.Parse(execution.ResultJson!);

        if (!ToolExecutionGuard.TryGet(document.RootElement, "data", out var data))
            return null;

        var start = ReadStart(data)?.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture);

        return execution.ToolName switch
        {
            "MarcarConsulta" when start is not null =>
                $"Reservei o horário de {start}. {SchedulingClaims.HoldReminder}",
            "ConfirmarConsulta" when start is not null => $"Sua consulta de {start} está confirmada.",
            "RemarcarConsulta" when start is not null => $"Sua consulta foi remarcada para {start}.",
            "CancelarConsulta" => "Sua consulta foi cancelada.",
            PrivacyTools.RegisterToolName => PrivacyTexts.Recorded(data),
            _ => null
        };
    }

    private static DateTime? ReadStart(JsonElement data)
    {
        if (!ToolExecutionGuard.TryGet(data, "start", out var start) || start.ValueKind != JsonValueKind.String)
            return null;

        return DateTime.TryParseExact(start.GetString(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var local)
            ? local
            : null;
    }
}
