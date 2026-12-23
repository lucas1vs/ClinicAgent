using System.Globalization;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Services.Privacy;

namespace ClinicAgent.Application.Assistant;

// "Quarta-feira" e "amanhã" viram datas no código, não no modelo: modelos pequenos erram essa conta mesmo com o
// calendário no prompt, e uma data errada vira uma consulta no dia errado.
public static partial class DateMentions
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly string[] Weekdays = ["domingo", "segunda", "terca", "quarta", "quinta", "sexta", "sabado"];

    [GeneratedRegex(@"\b(?:(?<after>depois de amanha)|(?<tomorrow>amanha)|(?<today>hoje)|(?<day>domingo|segunda|terca|quarta|quinta|sexta|sabado)(?: feira)?)\b")]
    private static partial Regex MentionPattern();

    // Uma linha por data citada. today: dia em que o paciente escreveu, no horário da clínica.
    public static IEnumerable<string> Describe(string message, DateOnly today) => MentionPattern()
        .Matches(PrivacyAnswerDetector.Normalize(message))
        .Select(match => Describe(match, today))
        .Distinct();

    // Dias da semana citados num texto.
    public static IReadOnlyList<DayOfWeek> WeekdaysIn(string text) => MentionPattern()
        .Matches(PrivacyAnswerDetector.Normalize(text))
        .Where(match => match.Groups["day"].Success)
        .Select(ReadWeekday)
        .ToList();

    private static string Describe(Match match, DateOnly today)
    {
        if (match.Groups["today"].Success)
            return Line("hoje", today);

        if (match.Groups["tomorrow"].Success)
            return Line("amanhã", today.AddDays(1));

        if (match.Groups["after"].Success)
            return Line("depois de amanhã", today.AddDays(2));

        var days = ((int)ReadWeekday(match) - (int)today.DayOfWeek + 7) % 7;
        var date = today.AddDays(days);
        var name = date.ToString("dddd", PtBr);

        // Dito numa quarta, "quarta" pode ser hoje ou a próxima: o assistente pergunta.
        return days == 0
            ? $"{name} = {date:yyyy-MM-dd} (hoje) ou {date.AddDays(7):yyyy-MM-dd}; na dúvida, pergunte"
            : Line(name, date);
    }

    private static DayOfWeek ReadWeekday(Match match) =>
        (DayOfWeek)Array.IndexOf(Weekdays, match.Groups["day"].Value);

    private static string Line(string name, DateOnly date) =>
        $"{name} = {date:yyyy-MM-dd} ({date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})";
}
