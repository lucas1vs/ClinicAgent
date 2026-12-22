using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClinicAgent.Application.Services.Privacy;

public enum PrivacyAnswerKind
{
    // A mensagem não é uma resposta ao aviso.
    None,

    // Parece uma resposta, mas não é inequívoca ("ok", "entendi", "talvez", "aceito?").
    Unclear,
    Accept,
    Refuse
}

// Phrase: a frase exata do paciente que vale como manifestação (só em Accept e Refuse).
public sealed record PrivacyAnswer(PrivacyAnswerKind Kind, string? Phrase = null)
{
    public static readonly PrivacyAnswer None = new(PrivacyAnswerKind.None);
    public static readonly PrivacyAnswer Unclear = new(PrivacyAnswerKind.Unclear);

    public bool IsExplicit => Kind is PrivacyAnswerKind.Accept or PrivacyAnswerKind.Refuse;
}

// Decide no código, sem o modelo, se a mensagem do paciente aceita ou recusa o aviso. É uma lista fechada de
// frases: na dúvida o resultado é Unclear, nunca Accept.
public static partial class PrivacyAnswerDetector
{
    private const int MaxPhraseLength = 200;
    private const int ShortReplyLength = 60;

    private const string Notice = "(?<notice> (com )?(o |a |os )?(aviso( de privacidade)?|termos?( de privacidade)?|politica de privacidade)( da clinica)?)?";
    private const string Ending = "( obrigad[oa])?$";

    [GeneratedRegex("^(sim )?(eu )?(?<read>li( e entendi)? e )?(aceito|concordo|estou de acordo)" + Notice + Ending)]
    private static partial Regex AcceptPattern();

    [GeneratedRegex("^(eu )?(li( e entendi)? e )?(nao (aceito|concordo|autorizo)|(me )?recuso|discordo)" + Notice + Ending)]
    private static partial Regex RefusePattern();

    // Numa outra frase da mesma mensagem, qualquer uma destas palavras tira a certeza da resposta.
    [GeneratedRegex(@"\b(nao|nunca|mas|porem|so|se|exceto|menos|talvez|depois|aceit\w*|concord\w*|acordo|recus\w*|discord\w*|privacidade|aviso|dados|brinca\w*|mentira)\b")]
    private static partial Regex DoubtPattern();

    [GeneratedRegex(@"\b(aceit\w*|concord\w*|recus\w*|discord\w*|de acordo)\b")]
    private static partial Regex MentionsAnswerPattern();

    [GeneratedRegex(@"\b(sim|nao|ok|okay|okey|entendi|entendido|ciente|certo|claro|talvez|beleza|blz|tudo bem|ta bom|pode ser|acho|confirmo|show|joia)\b")]
    private static partial Regex ShortReplyPattern();

    [GeneratedRegex(@"\b(ver|rever|ler|reler|mostr\w*|mand\w*|envi\w*|apresent\w*)\b( \w+){0,2} (o|a|esse|este) (texto d[oa] )?(aviso|politica de privacidade|termo de privacidade)( de privacidade)?( da clinica)?( de novo| novamente| por favor| agora)*$")]
    private static partial Regex NoticeRequestPattern();

    [GeneratedRegex(@"\bnao\b")]
    private static partial Regex NegationPattern();

    // O paciente pede para ver o aviso ("quero ver o aviso"). "Me manda um aviso antes da consulta" não é isso.
    public static bool AsksForNotice(string message)
    {
        var text = Normalize(message);
        return NoticeRequestPattern().IsMatch(text) && !NegationPattern().IsMatch(text);
    }

    // answersPrompt: a última mensagem do assistente foi a que pediu a resposta, e tratou só disso. Um "aceito" sozinho só vale
    // aí; em outro ponto da conversa pode ser sobre um horário. "Li e aceito" e "aceito o aviso" valem sempre.
    public static PrivacyAnswer Detect(string message, bool answersPrompt)
    {
        var sentences = message
            .Split(['.', '!', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(original => (Original: original, Text: Normalize(original)))
            .Where(s => s.Text.Length > 0)
            .ToList();

        var explicitOnes = message.Contains('?')
            ? []
            : sentences.Select(s => (s.Original, Accept: AcceptPattern().Match(s.Text), Refuse: RefusePattern().Match(s.Text)))
                .Where(s => s.Accept.Success || s.Refuse.Success)
                .ToList();

        if (explicitOnes is [var answer] &&
            answer.Original.Length <= MaxPhraseLength &&
            sentences.Where(s => s.Original != answer.Original).All(s => !DoubtPattern().IsMatch(s.Text)))
        {
            var match = answer.Accept.Success ? answer.Accept : answer.Refuse;
            var mentionsNotice = match.Groups["notice"].Success || match.Groups["read"].Success;

            if (answersPrompt || mentionsNotice)
                return new PrivacyAnswer(
                    answer.Accept.Success ? PrivacyAnswerKind.Accept : PrivacyAnswerKind.Refuse, answer.Original);
        }

        if (!answersPrompt)
            return PrivacyAnswer.None;

        var whole = Normalize(message);
        var looksLikeAnswer = MentionsAnswerPattern().IsMatch(whole) ||
                              (whole.Length <= ShortReplyLength && ShortReplyPattern().IsMatch(whole));

        return looksLikeAnswer ? PrivacyAnswer.Unclear : PrivacyAnswer.None;
    }

    // Minúsculas, sem acento e só com letras, números e espaços simples.
    internal static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
                builder.Append(c);
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark &&
                     builder.Length > 0 && builder[^1] != ' ')
                builder.Append(' ');
        }

        return builder.ToString().Trim();
    }
}
