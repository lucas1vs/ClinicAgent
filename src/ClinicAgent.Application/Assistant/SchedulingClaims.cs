using System.Globalization;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Assistant;

// O modelo pode escrever "sua consulta está confirmada" sem ter chamado a ferramenta, ou com o horário errado.
// Aqui o código confere cada frase que afirma uma operação de agenda com o que foi gravado: as operações concluídas
// nesta mensagem e as consultas ativas no banco. A frase sem lastro sai da resposta, e entra um texto do sistema.
// Usa padrões de linguagem: reduz muito o risco, mas não entende qualquer frase possível (ver docs/assistente.md).
public static partial class SchedulingClaims
{
    public const string NothingDone = "Nesta mensagem, nenhuma consulta foi marcada, confirmada, remarcada ou cancelada.";
    public const string HoldReminder = "A reserva vale por 30 minutos: responda \"confirmo\" para confirmar.";
    public const string NoAppointments = "Você não tem consultas ativas no momento.";

    private const string ActiveAppointments = "Suas consultas ativas:";

    private const int MaxListedAppointments = 5;

    private static readonly IReadOnlySet<string> SchedulingOperations = new HashSet<string>(StringComparer.Ordinal)
    {
        "MarcarConsulta", "ConfirmarConsulta", "RemarcarConsulta", "CancelarConsulta"
    };

    [Flags]
    private enum Claim
    {
        None = 0,
        Booked = 1,
        Confirmed = 2,
        Rescheduled = 4,
        Cancelled = 8
    }

    private static readonly Regex FactsPattern = new(
        $@"{Regex.Escape(NothingDone)}|{Regex.Escape(NoAppointments)}|{Regex.Escape(ActiveAppointments)}(\s*\n- [^\n]*)*",
        RegexOptions.Compiled);

    [GeneratedRegex(@"[^.!?\n]+[.!?\n]*")]
    private static partial Regex SentencePattern();

    // Primeira pessoa ("reservei") vale sozinha.
    [GeneratedRegex(@"\b(?<b>(?:marquei|agendei|reservei))\b|\b(?<c>confirmei)\b|\b(?<r>(?:remarquei|reagendei))\b|\b(?<x>(?:cancelei|desmarquei))\b")]
    private static partial Regex DonePattern();

    // Particípio ("confirmada") só vale numa frase sobre a consulta, ou quando é a frase inteira ("Reservado!").
    [GeneratedRegex(@"\b(?<b>(?:marcad|agendad|reservad)[oa]s?)\b|\b(?<c>confirmad[oa]s?)\b|\b(?<r>(?:remarcad|reagendad)[oa]s?)\b|\b(?<x>(?:cancelad|desmarcad)[oa]s?)\b")]
    private static partial Regex ParticiplePattern();

    [GeneratedRegex(@"\b(consultas?|horarios?|reservas?|agendamentos?|atendimentos?|sessao|marcacao|remarcacao|cancelamento|voce (ja )?tem)\b")]
    private static partial Regex SubjectPattern();

    // "A Dra. Ana está confirmada": sem a palavra consulta, o verbo antes do particípio também conta.
    [GeneratedRegex(@"\b(foi|foram|esta|estao|ficou|ficaram) (\w+ )?(marcad|agendad|reservad|confirmad|remarcad|reagendad|cancelad|desmarcad)[oa]s?\b")]
    private static partial Regex PassivePattern();

    // Aviso de privacidade, e-mail ou horário ocupado por outra pessoa: não é uma consulta deste paciente.
    [GeneratedRegex(@"\b(aceite|aviso|privacidade|e mail|email|outr[oa] (pessoa|paciente))\b")]
    private static partial Regex OtherSubjectPattern();

    [GeneratedRegex(@"^(pronto |certo |ok |perfeito |tudo certo )?(marcad|agendad|reservad|confirmad|remarcad|reagendad|cancelad|desmarcad)[oa]s?( com sucesso)?$")]
    private static partial Regex WholeSentencePattern();

    // Negação, condição, pedido ou futuro: a frase não afirma que já foi feito.
    [GeneratedRegex(@"\b(nao|nenhuma?|sem|se|quando|caso|assim que|apos|antes de|precisa\w*|sera|serao|vou|vamos|posso|quer|deseja|gostaria|ser|ficara|so (fica|vale|esta))\b")]
    private static partial Regex NotAssertedPattern();

    [GeneratedRegex(@"\b(?<h>[01]?\d|2[0-3])\s?(?:(?::|h)(?<m>[0-5]\d)|h(?:oras?)?\b)", RegexOptions.IgnoreCase)]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"\b(?<d>[0-3]?\d)/(?<m>[01]?\d)\b")]
    private static partial Regex DatePattern();

    // Instrução sobre como confirmar, não uma pergunta ("Confirma?").
    [GeneratedRegex(@"\bconfirm[^.!?\n]*(?:[.!\n]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ConfirmLaterPattern();

    [GeneratedRegex(@"\b30\s?min", RegexOptions.IgnoreCase)]
    private static partial Regex HoldTimePattern();

    public static bool HasClaim(string text) =>
        SentencePattern().Matches(text).Any(sentence => Read(sentence.Value) != Claim.None);

    // Alguma frase afirma o que o banco não confirma. Para uma mensagem em que nenhuma operação foi concluída.
    public static bool HasFalseClaim(string text, IReadOnlyList<MyAppointmentInfo> active) =>
        SentencePattern().Matches(RemoveFacts(text)).Any(sentence =>
            Read(sentence.Value) is var claim and not Claim.None &&
            !IsSupported(sentence.Value, claim, [], active));

    // Tira o texto de Facts.
    public static string RemoveFacts(string text) => FactsPattern.Replace(text, "").Trim();

    // executions: operações desta mensagem. active: consultas ativas do contato, lidas agora do banco.
    public static string Verify(
        string text, IReadOnlyList<ToolExecution> executions, IReadOnlyList<MyAppointmentInfo> active)
    {
        var succeeded = executions
            .Where(e => e.Status == ToolExecutionStatus.Succeeded && SchedulingOperations.Contains(e.ToolName))
            .ToList();
        var removed = false;
        var stated = Claim.None;

        foreach (var sentence in SentencePattern().Matches(text).Reverse())
        {
            var claim = Read(sentence.Value);

            if (claim == Claim.None)
                continue;

            if (IsSupported(sentence.Value, claim, succeeded, active))
            {
                stated |= claim;
                continue;
            }

            text = text.Remove(sentence.Index, sentence.Length);
            removed = true;
        }

        // Uma operação concluída que o texto não contou, ou contou errado, é contada pelo sistema. Com duas do mesmo tipo
        // na mesma mensagem não dá para saber qual o texto contou: o sistema conta as duas.
        var untold = succeeded
            .GroupBy(e => ClaimOf(e.ToolName))
            .Where(operations => (stated & operations.Key) == 0 || operations.Count() > 1)
            .SelectMany(operations => operations)
            .ToList();

        if (untold.Count > 0)
            return Join(string.Join("\n", RecoveryReply.Describe(untold)), text);

        // Sem o prazo, "confirme quando chegar à clínica" faria o paciente perder a reserva.
        if (succeeded.Any(e => ClaimOf(e.ToolName) == Claim.Booked) &&
            ConfirmLaterPattern().IsMatch(text) && !HoldTimePattern().IsMatch(text))
            return Join(text, HoldReminder);

        return removed && succeeded.Count == 0 ? Join(text, Facts(active)) : text.Trim();
    }

    // O que é verdade agora, sem depender do modelo.
    private static string Facts(IReadOnlyList<MyAppointmentInfo> active)
    {
        if (active.Count == 0)
            return $"{NothingDone} {NoAppointments}";

        var lines = active.Take(MaxListedAppointments).Select(a =>
            $"- {a.ServiceName}, {FormatStart(a.Start)}: " +
            (IsConfirmed(a) ? "confirmada." : "reservada, falta confirmar. Responda \"confirmo\" para confirmar."));

        return $"{NothingDone} {ActiveAppointments}\n{string.Join("\n", lines)}";
    }

    private static Claim Read(string sentence)
    {
        if (sentence.Contains('?'))
            return Claim.None;

        var normalized = PrivacyAnswerDetector.Normalize(sentence);

        if (OtherSubjectPattern().IsMatch(normalized) || NotAssertedPattern().IsMatch(BeforeVerb(normalized)))
            return Claim.None;

        var claim = Collect(DonePattern(), normalized);

        if (SubjectPattern().IsMatch(normalized) || PassivePattern().IsMatch(normalized) ||
            WholeSentencePattern().IsMatch(normalized))
            claim |= Collect(ParticiplePattern(), normalized);

        return claim;
    }

    // Só o que vem antes do verbo muda o sentido: "não foi marcada" nega; "foi marcada para terça" não.
    private static string BeforeVerb(string normalized)
    {
        var first = new[] { DonePattern().Match(normalized), ParticiplePattern().Match(normalized) }
            .Where(m => m.Success).Select(m => m.Index).DefaultIfEmpty(0).Min();
        return normalized[..first];
    }

    private static Claim Collect(Regex pattern, string text)
    {
        var claim = Claim.None;

        foreach (Match match in pattern.Matches(text))
        {
            claim |= match.Groups["b"].Success ? Claim.Booked
                : match.Groups["c"].Success ? Claim.Confirmed
                : match.Groups["r"].Success ? Claim.Rescheduled
                : Claim.Cancelled;
        }

        return claim;
    }

    private static Claim ClaimOf(string toolName) => toolName switch
    {
        "MarcarConsulta" => Claim.Booked,
        "ConfirmarConsulta" => Claim.Confirmed,
        "RemarcarConsulta" => Claim.Rescheduled,
        _ => Claim.Cancelled
    };

    // Todas as operações afirmadas na frase precisam de lastro, com o mesmo dia e horário quando ela os cita.
    private static bool IsSupported(
        string sentence, Claim claim, IReadOnlyList<ToolExecution> succeeded, IReadOnlyList<MyAppointmentInfo> active) =>
        Enum.GetValues<Claim>().Where(c => c != Claim.None && claim.HasFlag(c)).All(c =>
            succeeded.Any(e => ClaimOf(e.ToolName) == c && Matches(sentence, RecoveryReply.ReadStart(e))) ||
            c switch
            {
                Claim.Booked => active.Any(a => Matches(sentence, ParseStart(a.Start))),
                Claim.Confirmed => active.Any(a => IsConfirmed(a) && Matches(sentence, ParseStart(a.Start))),
                _ => false
            });

    // start nulo: a operação não tem horário gravado (cancelamento).
    private static bool Matches(string sentence, DateTime? start)
    {
        if (start is not { } value)
            return true;

        var times = TimePattern().Matches(sentence);
        var dates = DatePattern().Matches(sentence);
        var weekdays = DateMentions.WeekdaysIn(sentence);

        return (times.Count == 0 || times.Any(t =>
                   Number(t, "h") == value.Hour && (t.Groups["m"].Success ? Number(t, "m") : 0) == value.Minute)) &&
               (dates.Count == 0 || dates.Any(d => Number(d, "d") == value.Day && Number(d, "m") == value.Month)) &&
               (weekdays.Count == 0 || weekdays.Contains(value.DayOfWeek));
    }

    private static int Number(Match match, string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    private static bool IsConfirmed(MyAppointmentInfo appointment) =>
        appointment.Status == nameof(AppointmentStatus.Confirmed);

    private static DateTime? ParseStart(string start) =>
        DateTime.TryParseExact(start, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : null;

    private static string FormatStart(string start) =>
        ParseStart(start)?.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture) ?? start;

    private static string Join(string first, string second) =>
        string.Join("\n\n", new[] { first.Trim(), second.Trim() }.Where(t => t.Length > 0));
}
