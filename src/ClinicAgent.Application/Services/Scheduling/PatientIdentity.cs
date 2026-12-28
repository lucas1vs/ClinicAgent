using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Services.Scheduling;

// Um id de paciente válido prova que o cadastro existe e é deste contato, não que é o da pessoa certa: quem escolhe o id
// numa conversa é o modelo. Com homônimos no mesmo contato, a consulta nova só é criada se a identificação não depender dele.
public static class PatientIdentity
{
    public const string IndistinguishableMessage =
        "Nada foi reservado: este contato tem mais de um cadastro com o mesmo nome, e só a recepção pode identificar o certo. " +
        "Explique que a recepção vai ajudar e não escolha um deles.";

    public const string NotIdentifiedMessage =
        "Nada foi reservado: há mais de um paciente com este primeiro nome, e quem escreve não disse de qual deles está falando. " +
        "Peça o nome e o sobrenome do paciente e não escolha um deles.";

    private static readonly string[] Particles = ["da", "das", "de", "do", "dos", "e"];

    // contactPatients: pacientes que o contato pode agendar. citedPatients: os que quem escreve identificou pelo nome,
    // segundo o servidor, nunca segundo o modelo.
    public static void EnsureIdentified(
        Patient patient, IEnumerable<Patient> contactPatients, IReadOnlyCollection<Guid> citedPatients)
    {
        // Cadastro inativo não pode ser agendado, então não gera dúvida; o de outra clínica não existe para esta.
        var namesakes = contactPatients
            .Where(p => p.PatientId != patient.PatientId && p.IsActive && p.ClinicId == patient.ClinicId && IsNamesake(p, patient))
            .ToList();

        // Nenhum texto separa dois nomes iguais.
        if (namesakes.Any(p => HasSameFullName(p, patient)))
            throw new InvalidOperationException(IndistinguishableMessage);

        if (namesakes.Count > 0 && !citedPatients.Contains(patient.PatientId))
            throw new InvalidOperationException(NotIdentifiedMessage);
    }

    public static bool IsNamesake(Patient a, Patient b) => IsSame(Words(a.FirstName)[0], Words(b.FirstName)[0]);

    // "João da Silva" e "JOAO  SILVA" são o mesmo nome, mesmo que a divisão entre nome e sobrenome seja outra.
    private static bool HasSameFullName(Patient a, Patient b) =>
        FullName(a).SequenceEqual(FullName(b), StringComparer.Ordinal);

    private static IEnumerable<string> FullName(Patient patient) => Words($"{patient.FirstName} {patient.LastName}")
        .Where(word => !IsParticle(word))
        .Select(PrivacyAnswerDetector.Normalize);

    // Maiúsculas e acentos não diferenciam ninguém.
    internal static bool IsSame(string a, string b) => PrivacyAnswerDetector.Normalize(a) == PrivacyAnswerDetector.Normalize(b);

    internal static bool IsParticle(string word) => Particles.Contains(word, StringComparer.OrdinalIgnoreCase);

    internal static string[] Words(string name) => name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
