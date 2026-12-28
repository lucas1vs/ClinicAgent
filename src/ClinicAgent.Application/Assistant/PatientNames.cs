using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Assistant;

// O nome do paciente como o modelo vai ver: o mínimo que o diferencia dos outros do mesmo contato. Normalmente é só o
// primeiro nome. O sobrenome nunca vai inteiro, só abreviado e só quando há homônimos. Quem identifica o paciente nas
// ferramentas é a referência (ToolReferences); o nome serve para o modelo entender de quem a conversa fala.
public static class PatientNames
{
    private static readonly string[] Particles = ["da", "das", "de", "do", "dos", "e"];

    // Se dois cadastros têm o nome igual em tudo, os dois ficam com o mesmo nome mínimo: mandar mais não ajudaria.
    public static IReadOnlyDictionary<Guid, string> Minimize(IEnumerable<Patient> patients)
    {
        var forms = patients.DistinctBy(p => p.PatientId).ToDictionary(p => p.PatientId, Forms);

        // A primeira forma que menos pacientes têm em comum.
        return forms.ToDictionary(p => p.Key, p => p.Value
            .Select((form, level) => (Form: form, SharedBy: forms.Values.Count(other => IsSame(other[level], form))))
            .MinBy(option => option.SharedBy).Form);
    }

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
        .Where(word => !Particles.Contains(word, StringComparer.OrdinalIgnoreCase))
        .Select(word => $"{word[..Math.Clamp(letters, 1, Math.Max(1, word.Length - 1))]}."));

    // "João" e "joao" são o mesmo nome para quem conversa.
    private static bool IsSame(string a, string b) => PrivacyAnswerDetector.Normalize(a) == PrivacyAnswerDetector.Normalize(b);

    private static string[] Words(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
