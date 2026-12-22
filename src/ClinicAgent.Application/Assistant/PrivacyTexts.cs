using System.Text.Json;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Assistant;

// Textos fixos sobre o aviso de privacidade. O modelo não os escreve.
public static partial class PrivacyTexts
{
    public const string Accepted = "Aceite";
    public const string Refused = "Recusa";

    private const string HowToAnswer =
        "Para aceitar, responda \"Li e aceito\". Para recusar, responda \"Não aceito\". " +
        "A resposta não impede você de marcar consultas.";

    public const string AcceptedReply = "Seu aceite do aviso de privacidade foi registrado. Obrigado!";

    public const string RefusedReply =
        "Entendi: você não aceitou o aviso de privacidade, e nenhum aceite foi registrado. " +
        "Isso não impede seu atendimento. Se quiser ver o aviso de novo, é só pedir.";

    public const string NotRecordedReply = "Seu aceite do aviso de privacidade ainda não foi registrado.";

    public const string Reminder = NotRecordedReply + " " + HowToAnswer;

    public static string Present(string clinicName, PrivacyNotice notice, IReadOnlyList<PendingPrivacySubject> subjects)
    {
        var self = subjects.FirstOrDefault(s => s.Relationship == PatientRelationship.Self);
        var dependents = string.Join(", ", subjects
            .Where(s => s.Relationship != PatientRelationship.Self)
            .Select(s => s.Patient.FirstName));

        var scope = (self, dependents) switch
        {
            (not null, "") => $"Sua resposta vale para {self.Patient.FirstName}.",
            (not null, _) => $"Sua resposta vale para {self.Patient.FirstName} e, como responsável, para {dependents}.",
            _ => $"Sua resposta vale, como responsável, para {dependents}."
        };

        return $"{Show(clinicName, notice)}\n\n{scope} {HowToAnswer}";
    }

    public static string Show(string clinicName, PrivacyNotice notice) =>
        $"Aviso de privacidade da {clinicName} (versão {notice.Version}):\n\n{notice.Content}";

    // Lê o resultado gravado da ferramenta, nunca o texto do modelo.
    public static string? Recorded(JsonElement data) =>
        ToolExecutionGuard.TryGet(data, "outcome", out var outcome)
            ? outcome.GetString() switch
            {
                Accepted => AcceptedReply,
                Refused => RefusedReply,
                _ => null
            }
            : null;

    [GeneratedRegex(@"[^.!?\n]+[.!?\n]*")]
    private static partial Regex SentencePattern();

    [GeneratedRegex(@"\b(registrei|registramos|registrad[oa]|gravei|gravad[oa]|salvei|salv[oa]|confirmei|confirmad[oa]|anotei|anotad[oa]|recebi|recebid[oa]|aceitou)\b")]
    private static partial Regex DonePattern();

    [GeneratedRegex(@"\b(aceite|aceitou|concordancia|manifestacao|consentimento|aviso|termos?|privacidade)\b")]
    private static partial Regex AcceptanceSubjectPattern();

    [GeneratedRegex(@"\b(nao|ainda|falta)\b")]
    private static partial Regex NegationPattern();

    // Tira do texto do modelo as frases que dizem que o aceite foi registrado. Usado quando não foi.
    // Claimed diz se havia alguma.
    public static (string Text, bool Claimed) RemoveFalseClaims(string text)
    {
        var claims = SentencePattern().Matches(text).Where(m => IsClaim(m.Value)).Reverse().ToList();

        foreach (var claim in claims)
            text = text.Remove(claim.Index, claim.Length);

        return (text.Trim(), claims.Count > 0);
    }

    private static bool IsClaim(string sentence)
    {
        var normalized = PrivacyAnswerDetector.Normalize(sentence);
        return DonePattern().IsMatch(normalized) &&
               AcceptanceSubjectPattern().IsMatch(normalized) &&
               !NegationPattern().IsMatch(normalized);
    }
}
