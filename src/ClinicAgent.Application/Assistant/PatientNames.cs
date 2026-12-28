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

    // Se dois cadastros têm o nome igual em tudo, os dois ficam com o mesmo nome mínimo: mandar mais não ajudaria.
    public static IReadOnlyDictionary<Guid, string> Minimize(IEnumerable<Patient> patients)
    {
        var forms = patients.DistinctBy(p => p.PatientId).ToDictionary(p => p.PatientId, Forms);

        // A primeira forma que menos pacientes têm em comum.
        return forms.ToDictionary(p => p.Key, p => p.Value
            .Select((form, level) => (Form: form, SharedBy: forms.Values.Count(other => IsSame(other[level], form))))
            .MinBy(option => option.SharedBy).Form);
    }

    // Os pacientes que quem escreve identificou com mais que o primeiro nome, como foram citados ("João Costa"). Entre
    // homônimos vale a mensagem mais nova que cita algum deles. Se o texto serve para mais de um, não identifica ninguém.
    // Diz ao modelo qual homônimo é, sem nada que ele já não leia na conversa, e ao agendamento se dá para marcar.
    public static IReadOnlyDictionary<Guid, string> FindCited(IReadOnlyCollection<Patient> patients, IEnumerable<string> messages)
    {
        var cited = new Dictionary<Guid, string>();
        var newestFirst = messages.Reverse().Select(message => FindCited(patients, message)).ToList();

        foreach (var namesakes in patients.GroupBy(p => PrivacyAnswerDetector.Normalize(First(p.FirstName))))
        {
            foreach (var patient in namesakes)
            {
                var newest = newestFirst.FirstOrDefault(found => namesakes.Any(p => found.ContainsKey(p.PatientId)));

                if (newest is not null && newest.TryGetValue(patient.PatientId, out var name))
                    cited[patient.PatientId] = name;
            }
        }

        return cited;
    }

    private static Dictionary<Guid, string> FindCited(IReadOnlyCollection<Patient> patients, string message)
    {
        var cited = new Dictionary<Guid, string>();
        var words = WordPattern().Matches(message.Normalize(NormalizationForm.FormC)).Select(m => m.Value).ToList();

        for (var i = 0; i < words.Count; i++)
        {
            var rest = words.Skip(i + 1).ToList();
            AddBest(patients.Where(p => IsSame(words[i], First(p.FirstName))).Select(p => (p, ReadNames(p, rest))));
        }

        // A resposta é só o sobrenome: "Costa", "é o Costa". No meio de uma frase não vale: "outros dias" não é o João Dias.
        if (cited.Count == 0)
        {
            var name = words.Where(w => !Fillers.Contains(PrivacyAnswerDetector.Normalize(w)) && !IsParticle(w)).ToList();
            AddBest(patients.Select(p => (p, ReadNames(p, name))).Where(match => match.Item2.Count == name.Count));
        }

        return cited;

        // Quem tem mais nomes citados. No empate, "João Pereira" é quem se chama só assim, e não o João Pedro Pereira.
        void AddBest(IEnumerable<(Patient Patient, List<string> Names)> matches)
        {
            var best = matches.Where(m => m.Names.Count > 0).GroupBy(m => m.Names.Count).MaxBy(g => g.Key)?.ToList();

            if (best is { Count: > 1 })
                best = best.Where(m => m.Names.Count == OtherNames(m.Patient).Count).ToList();

            if (best is [var only])
                cited[only.Patient.PatientId] = $"{First(only.Patient.FirstName)} {string.Join(' ', only.Names)}";
        }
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
