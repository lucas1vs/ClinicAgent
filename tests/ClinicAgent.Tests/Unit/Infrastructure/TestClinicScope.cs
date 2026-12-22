using ClinicAgent.Application.Abstractions.Security;

namespace ClinicAgent.Tests.Unit.Infrastructure;

// Alcance fixo, para testes que criam o AppDbContext à mão.
public sealed class TestClinicScope : IClinicScope
{
    // Para testes de repositório e de caso de uso, que não são sobre isolamento.
    public static readonly TestClinicScope AllClinics = new() { SeesAllClinics = true };

    public static TestClinicScope Only(Guid clinicId) => new() { ClinicId = clinicId };

    public bool SeesAllClinics { get; private init; }

    public Guid ClinicId { get; private init; }
}
