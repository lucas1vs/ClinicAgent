using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;

namespace ClinicAgent.Tests.Unit.Infrastructure.Persistence;

// Cria e salva o cadastro mínimo (clínica, profissional, serviço, paciente e contato).
public sealed record TestData(
    Clinic Clinic,
    Professional Professional,
    Service Service,
    Patient Patient,
    Contact Contact)
{
    public static async Task<TestData> SeedAsync(AppDbContext context)
    {
        var clinic = new Clinic("Clínica Bem Estar", "+5511000000000", "Rua A, 100");
        var professional = new Professional(clinic.ClinicId, "Ana", "Souza", "Dermatologia", "ana@clinica.com");
        var service = new Service(clinic.ClinicId, "Limpeza de pele", 40, 150m);
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        var contact = new Contact("+5511999999999");

        context.AddRange(clinic, professional, service, patient, contact);
        await context.SaveChangesAsync();

        return new TestData(clinic, professional, service, patient, contact);
    }
}
