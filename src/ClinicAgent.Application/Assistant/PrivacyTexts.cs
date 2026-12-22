using System.Text.Json;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Assistant;

public enum PrivacyPromptContext
{
    // A mensagem não tratou do aviso de privacidade.
    None,

    // Só do aviso, ou da identificação para ele: um "aceito" sozinho é sobre isso.
    OnlyPrivacy,

    // Disso e de outra coisa, como um horário: um "aceito" sozinho não diz sobre o quê.
    Mixed
}

// Textos fixos sobre o aviso de privacidade. O modelo não os escreve.
public static partial class PrivacyTexts
{
    public const string Accepted = "Aceite";
    public const string Refused = "Recusa";

    private const string NoticeHeader = "Aviso de privacidade da ";

    private const string HowToAnswer =
        "Para aceitar, responda \"Li e aceito\". Para recusar, responda \"Não aceito o aviso\". " +
        "A resposta não impede você de marcar consultas.";

    public const string AcceptedReply = "Seu aceite do aviso de privacidade foi registrado. Obrigado!";

    public const string RefusedReply =
        "Entendi: você não aceitou o aviso de privacidade, e nenhum aceite foi registrado. " +
        "Isso não impede seu atendimento. Se quiser ver o aviso de novo, é só pedir.";

    public const string NotRecordedReply = "Seu aceite do aviso de privacidade ainda não foi registrado.";

    public const string Reminder = NotRecordedReply + " " + HowToAnswer;

    // Não dá para saber quem está falando. Não diz de quem são os cadastros nem que há mais de um.
    private const string IdentityUnclear =
        "Para continuar com o aviso de privacidade, precisamos confirmar a qual cadastro este atendimento pertence.";

    public const string IdentityUnclearReply = IdentityUnclear +
        " Isso não impede você de marcar consultas. Para a equipe da clínica ajudar com isso, responda \"Falar com atendente\".";

    public const string IdentityHandoffReply = IdentityUnclear +
        " Vou encaminhar você para a equipe da clínica ajudar com isso.";

    public const string IdentityHandoffReason = "Confirmar de quem é o telefone, para o aviso de privacidade";

    // A mensagem do assistente pedia uma resposta ao aviso? O texto oficial é sempre o fim da mensagem.
    private static bool AsksForAnswer(string assistantMessage) =>
        assistantMessage.EndsWith(HowToAnswer, StringComparison.Ordinal);

    // O paciente disse só "aceito" ou "não aceito" a uma mensagem que tratava do aviso e também de outra coisa.
    public const string IdentityClarifyReply =
        "Se a sua resposta foi sobre o aviso de privacidade, e não sobre a consulta, responda \"Aceito o aviso\" ou " +
        "\"Não aceito o aviso\", e a equipe da clínica ajuda você a continuar.";

    // O que a última mensagem do assistente deixou para o paciente responder.
    public static PrivacyPromptContext ReadPromptContext(string? assistantMessage)
    {
        if (assistantMessage is null)
            return PrivacyPromptContext.None;

        // Os textos do sistema são fixos e vêm sempre depois do texto do modelo.
        var start = AsksForAnswer(assistantMessage)
            ? FirstIndexOf(assistantMessage, NoticeHeader, NotRecordedReply)
            : FirstIndexOf(assistantMessage, IdentityUnclear);

        if (start < 0)
            return PrivacyPromptContext.None;

        // Não tenta adivinhar se o modelo ofereceu um horário: qualquer frase que não seja só um cumprimento já deixa
        // dúvida sobre o que o "aceito" responde.
        return SentencePattern().Matches(assistantMessage[..start])
            .Select(sentence => PrivacyAnswerDetector.Normalize(sentence.Value))
            .All(sentence => sentence.Length == 0 || CourtesyPattern().IsMatch(sentence))
            ? PrivacyPromptContext.OnlyPrivacy
            : PrivacyPromptContext.Mixed;
    }

    private static int FirstIndexOf(string text, params string[] markers) => markers
        .Select(marker => text.IndexOf(marker, StringComparison.Ordinal))
        .Where(index => index >= 0)
        .DefaultIfEmpty(-1)
        .Min();

    // Lista fechada, e a frase tem que ser só isto.
    [GeneratedRegex("^((ola|oi|bom dia|boa tarde|boa noite|tudo bem|seja bem vind[oa]|certo|claro|obrigad[oa]|de nada) ?)+$|" +
                    "^((claro|certo) )?(segue|aqui esta)( o aviso( de privacidade)?)?$|" +
                    "^(como|em que|no que) (eu )?posso (te |lhe )?ajudar( voce)?( hoje)?$")]
    private static partial Regex CourtesyPattern();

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
        $"{NoticeHeader}{clinicName} (versão {notice.Version}):\n\n{notice.Content}";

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
