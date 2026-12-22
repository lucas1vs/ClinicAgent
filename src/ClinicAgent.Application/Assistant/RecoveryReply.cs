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
        var lines = executions
            .Where(e => e.Status == ToolExecutionStatus.Succeeded && e.ResultJson is not null)
            .OrderBy(e => e.StartedAt)
            .Select(Describe)
            .Where(line => line is not null)
            .ToList();

        if (lines.Count == 0)
            return null;

        var reply = new StringBuilder();

        foreach (var line in lines)
            reply.AppendLine(line);

        reply.Append(Closing);
        return reply.ToString();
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

        var start = ReadStart(data);

        return execution.ToolName switch
        {
            "MarcarConsulta" when start is not null =>
                $"Reservei o horário de {start}. A reserva vale por 30 minutos: responda \"confirmo\" para confirmar.",
            "ConfirmarConsulta" when start is not null => $"Sua consulta de {start} está confirmada.",
            "RemarcarConsulta" when start is not null => $"Sua consulta foi remarcada para {start}.",
            "CancelarConsulta" => "Sua consulta foi cancelada.",
            PrivacyTools.RegisterToolName => PrivacyTexts.Recorded(data),
            _ => null
        };
    }

    private static string? ReadStart(JsonElement data)
    {
        if (!ToolExecutionGuard.TryGet(data, "start", out var start) || start.ValueKind != JsonValueKind.String)
            return null;

        return DateTime.TryParseExact(start.GetString(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var local)
            ? local.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture)
            : null;
    }
}
