using System.Text;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;
using static ClinicAgent.Application.Services.Scheduling.PatientIdentity;

namespace ClinicAgent.Application.Assistant;

// O nome do paciente como o modelo vai ver: o mínimo que o diferencia dos outros do mesmo contato. Normalmente é só o
// primeiro nome. O sobrenome nunca vai inteiro, só abreviado e só quando há homônimos. Quem identifica o paciente nas
// ferramentas é a referência (ToolReferences); o nome serve para o modelo entender de quem a conversa fala.
public static partial class PatientNames
{
    // Em volta do nome, numa resposta curta: "é para o Costa".
    private static readonly string[] Fillers =
        ["a", "e", "eh", "isso", "o", "para", "pra", "pro", "sim", "paciente", "sobrenome", "nome"];

    [GeneratedRegex(@"[\p{L}\p{Nd}]+\.?")]
    private static partial Regex WordPattern();

    // "C." e "Sil.", como o assistente escreve. Sem o ponto, só uma letra que não seja também uma palavra ("João à tarde").
    [GeneratedRegex(@"^(\p{Lu}\p{L}{0,2}\.|[b-df-np-zB-DF-NP-Z]\.?)$")]
    private static partial Regex AbbreviationPattern();

    // Trechos da mensagem. O ponto só separa depois de uma palavra comprida ou de "não": em "João S." ele abrevia.
    [GeneratedRegex(@"[,;:!?\n()]|(?<=\p{L}{4}|\bn[ãa]o)\.|\bmas\b", RegexOptions.IgnoreCase)]
    private static partial Regex ClausePattern();

    // Sobre texto normalizado. Num trecho que cita o nome, basta para não confiar na citação. O "n" de "não" fica fora daqui
    // porque, normalizado, é igual ao de "João N.".
    [GeneratedRegex(@"\b(nao|nem|nunca|exceto|sem ser|em vez|ao inves|menos (o|a|para|pra|pro))\b")]
    private static partial Regex NegationPattern();

    // Sobre texto normalizado: "para o outro", "o outro filho". "Outro dia" e "tem outro?" falam de horário.
    [GeneratedRegex(@"\b(o|a|ao|do|da|pro|pra) (outro|outra)( (paciente|filho|filha|irmao|irma|menino|menina|crianca|pessoa)\b|$)")]
    private static partial Regex OtherOnePattern();

    // Se dois cadastros têm o nome igual em tudo, os dois ficam com o mesmo nome mínimo: mandar mais não ajudaria.
    public static IReadOnlyDictionary<Guid, string> Minimize(IEnumerable<Patient> patients)
    {
        var forms = patients.DistinctBy(p => p.PatientId).ToDictionary(p => p.PatientId, Forms);

        // A primeira forma que menos pacientes têm em comum.
        return forms.ToDictionary(p => p.Key, p => p.Value
            .Select((form, level) => (Form: form, SharedBy: forms.Values.Count(other => IsSame(other[level], form))))
            .MinBy(option => option.SharedBy).Form);
    }

    // O paciente que quem escreve identificou, um no máximo por grupo de homônimos, como foi citado ("João Costa"). Diz ao
    // modelo qual homônimo é, sem nada que ele já não leia na conversa, e ao agendamento se dá para marcar.
    // Vale a mensagem mais nova que fala de algum deles. Se ela deixa dúvida, ninguém está identificado, nem quem foi citado
    // antes: na dúvida, é melhor perguntar de novo do que marcar para a pessoa errada.
    public static IReadOnlyDictionary<Guid, string> FindCited(IReadOnlyCollection<Patient> patients, IEnumerable<string> messages)
    {
        var cited = new Dictionary<Guid, string>();
        var newestFirst = messages.Reverse().ToList();

        foreach (var namesakes in patients.GroupBy(p => PrivacyAnswerDetector.Normalize(First(p.FirstName))).Where(g => g.Count() > 1))
        {
            var citations = newestFirst.Select(message => ReadCitation(patients, namesakes.ToList(), message)).ToList();
            var last = citations.FindIndex(c => c is not null);

            // Dali em diante, também não pode aparecer o sobrenome de outro deles: "João Silva e o Costa", "quero para o Silva".
            if (last >= 0 && citations[last] is { Patient: { } patient, Name: var name } &&
                !newestFirst.Take(last + 1).SelectMany(ReadWords).Any(word => IsNameOfAnother(word, patient, namesakes)))
                cited[patient.PatientId] = name;
        }

        return cited;
    }

    // O nome citado só serve para cadastros com o nome completo igual: "João", se todos os Joões são João Pereira, ou "João
    // Pereira", se há também um João Costa. Vale a mensagem mais nova que cita alguém.
    public static bool CitesSameName(IReadOnlyCollection<Patient> patients, IEnumerable<string> messages)
    {
        var words = messages.Select(ReadWords).LastOrDefault(m => m.Any(w => patients.Any(p => IsSame(w, First(p.FirstName))))) ?? [];

        return words.Where((word, i) =>
        {
            var rest = words.Skip(i + 1).ToList();
            var best = MostNamed(patients.Where(p => IsSame(word, First(p.FirstName))).Select(p => (p, ReadNames(p, rest))));

            return best.Count > 1 && best.All(m => HasSameFullName(m.Patient, best[0].Patient));
        }).Any();
    }

    private static List<string> ReadWords(string message) =>
        WordPattern().Matches(message.Normalize(NormalizationForm.FormC)).Select(m => m.Value).ToList();

    // Quem tem mais nomes citados. No empate, "João Pereira" é quem se chama só assim, e não o João Pedro Pereira.
    private static List<(Patient Patient, List<string> Names)> MostNamed(IEnumerable<(Patient Patient, List<string> Names)> matches)
    {
        var best = matches.GroupBy(m => m.Names.Count).MaxBy(g => g.Key)?.ToList() ?? [];

        return best.Count > 1 && best[0].Names.Count > 0 && best.Where(m => m.Names.Count == OtherNames(m.Patient).Count).ToList() is { Count: > 0 } exact
            ? exact
            : best;
    }

    private static bool IsNameOfAnother(string word, Patient patient, IEnumerable<Patient> namesakes) =>
        !OtherNames(patient).Any(name => IsSame(name, word)) &&
        namesakes.Any(p => OtherNames(p).Any(name => IsSame(name, word)));

    // Patient nulo: a mensagem fala dos homônimos, mas não diz com certeza qual é.
    private sealed record Citation(Patient? Patient, string Name);

    // Nulo se a mensagem não fala deles. Para identificar alguém, todas as vezes em que o primeiro nome aparece têm de apontar
    // para o mesmo cadastro. Não se tenta entender negação nem contraste: "João Silva, não João Costa" fica como dúvida.
    private static Citation? ReadCitation(IReadOnlyCollection<Patient> patients, IReadOnlyCollection<Patient> namesakes, string message)
    {
        var doubt = new Citation(null, "");
        var found = new List<Citation>();

        foreach (var clause in ClausePattern().Split(message.Normalize(NormalizationForm.FormC)))
        {
            var words = ReadWords(clause);
            var byFirstName = words
                .Select((word, i) => (Word: word, Next: words.Skip(i + 1).ToList()))
                .Where(at => IsSame(at.Word, First(namesakes.First().FirstName)))
                .Select(at => MostNamed(namesakes.Select(p => (p, ReadNames(p, at.Next)))) is [{ Names.Count: > 0 } only] ? Cite(only) : doubt)
                .ToList();
            var normalized = PrivacyAnswerDetector.Normalize(clause);
            var citesAny = byFirstName.Count > 0 || words.Any(word => namesakes.Any(p => OtherNames(p).Any(name => IsSame(name, word))));

            found.AddRange(byFirstName);

            if (OtherOnePattern().IsMatch(normalized) || citesAny && (NegationPattern().IsMatch(normalized) || words.Contains("n")))
                found.Add(doubt);
        }

        if (found.Count > 0)
            return found.Any(c => c.Patient is null || c.Patient != found[0].Patient) ? doubt : found.MaxBy(c => c.Name.Length);

        // A resposta é só o sobrenome: "Costa", "é o Costa". No meio de uma frase não vale: "outros dias" não é o João Dias.
        var answer = ReadWords(message).Where(w => !Fillers.Contains(PrivacyAnswerDetector.Normalize(w)) && !IsParticle(w)).ToList();

        return MostNamed(patients.Select(p => (p, ReadNames(p, answer))).Where(match => match.Item2.Count == answer.Count))
                is [{ Names.Count: > 0 } named] && namesakes.Contains(named.Patient)
            ? Cite(named)
            : null;

        static Citation Cite((Patient Patient, List<string> Names) match) =>
            new(match.Patient, $"{First(match.Patient.FirstName)} {string.Join(' ', match.Names)}");
    }

    // Os outros nomes do paciente que aparecem em sequência no começo do texto. Uma abreviação fica como foi escrita.
    private static List<string> ReadNames(Patient patient, List<string> words)
    {
        var pending = OtherNames(patient);
        var found = new List<string>();

        foreach (var word in words)
        {
            var match = pending.FirstOrDefault(name => IsSame(name, word)) ??
                        (AbbreviationPattern().IsMatch(word)
                            ? pending.FirstOrDefault(name => PrivacyAnswerDetector.Normalize(name)
                                .StartsWith(PrivacyAnswerDetector.Normalize(word), StringComparison.Ordinal))
                            : null);

            if (match is not null)
            {
                pending.Remove(match);
                found.Add(IsSame(match, word) ? match : word);
            }
            else if (!IsParticle(word))
            {
                break;
            }
        }

        return found;
    }

    private static List<string> OtherNames(Patient patient) =>
        Words($"{patient.FirstName} {patient.LastName}").Skip(1).Where(word => !IsParticle(word)).ToList();

    public static string First(string name) => Words(name)[0];

    // Da que expõe menos para a que expõe mais: João; João Pedro; João Pedro S. C.; João Pedro Sil. Cos.
    private static string[] Forms(Patient patient)
    {
        var given = string.Join(' ', Words(patient.FirstName));

        return
        [
            First(patient.FirstName),
            given,
            $"{given} {Abbreviate(patient.LastName, 1)}".Trim(),
            $"{given} {Abbreviate(patient.LastName, 3)}".Trim()
        ];
    }

    private static string Abbreviate(string lastName, int letters) => string.Join(' ', Words(lastName)
        .Where(word => !IsParticle(word))
        .Select(word => $"{word[..Math.Clamp(letters, 1, Math.Max(1, word.Length - 1))]}."));
}
