using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.UseCases.Patients;
using ClinicAgent.Application.Validators;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Infrastructure.Services.Security;
using ClinicAgent.Tests.Unit.Infrastructure.Persistence;
using ClinicAgent.Tests.Unit.Infrastructure.Security;
using Microsoft.Extensions.Time.Testing;

namespace ClinicAgent.Tests.Unit.Application.UseCases;

public sealed class FakeEmailService : IEmailService
{
    public List<(string Email, string Code)> Sent { get; } = new();

    public string LastCode => Sent[^1].Code;

    public List<string> TestEmails { get; } = new();

    public string ProviderName => "Fake";

    public Task SendTestEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        TestEmails.Add(email);
        return Task.CompletedTask;
    }

    // Simula o Gmail fora do ar.
    public bool Fail { get; set; }

    public Task SendEmailVerificationCodeAsync(
        string email, string patientFirstName, string verificationCode, CancellationToken cancellationToken = default)
    {
        if (Fail)
            throw new EmailDeliveryException("Gmail fora do ar (teste).");

        Sent.Add((email, verificationCode));
        return Task.CompletedTask;
    }
}

public sealed class PatientRegistrationTestContext : IAsyncDisposable
{
    private readonly SqliteTestDatabase _database;

    public AppDbContext Context => _database.Context;
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    public FakeEmailService Email { get; } = new();
    public CpfProtector CpfProtector { get; } = new(SecurityServicesTests.NewKey(), SecurityServicesTests.NewKey());
    public VerificationCodeService Codes { get; } = new(new string('s', 32));

    private PatientRegistrationTestContext(SqliteTestDatabase database)
    {
        _database = database;
    }

    public Clinic Clinic { get; } = new("Clínica Bem Estar", "+5511000000000", "Rua A, 100");

    public static async Task<PatientRegistrationTestContext> CreateAsync()
    {
        var context = new PatientRegistrationTestContext(await SqliteTestDatabase.CreateAsync());
        context.Context.Add(context.Clinic);
        await context.Context.SaveChangesAsync();
        return context;
    }

    public RegisterPatientUseCase Register => new(
        new PatientRepository(Context),
        new ContactRepository(Context),
        new PatientContactAuthorizationRepository(Context),
        new EmailVerificationRepository(Context),
        CpfProtector,
        Codes,
        Email,
        new PatientValidator(),
        Time);

    public VerifyPatientEmailUseCase Verify => new(
        new EmailVerificationRepository(Context),
        new PatientRepository(Context),
        Codes,
        Time);

    public ResendPatientEmailCodeUseCase Resend => new(
        new EmailVerificationRepository(Context),
        new PatientRepository(Context),
        Codes,
        Email,
        Time);

    public RegisterDependentUseCase RegisterDependent => new(
        new PatientRepository(Context),
        new ContactRepository(Context),
        new PatientContactAuthorizationRepository(Context),
        CpfProtector,
        new PatientValidator(),
        Time);

    public AcceptPrivacyNoticeUseCase AcceptPrivacyNotice => new(new PatientRepository(Context), Time);

    // Cadastro que existe sem aceite, como o que a migration cria na outra clínica.
    public async Task<Patient> AddPatientWithoutAcceptanceAsync()
    {
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        patient.AssignToClinic(Clinic.ClinicId);
        Context.Add(patient);
        await Context.SaveChangesAsync();
        return patient;
    }

    public RegisterPatientCommand MariaCommand(bool privacy = true, string cpf = "529.982.247-25") => new(
        Clinic.ClinicId,
        "+5511999999999", "Maria", "Silva", cpf, "Maria@Email.com", new DateOnly(1990, 5, 10), privacy);

    public ValueTask DisposeAsync() => _database.DisposeAsync();
}
