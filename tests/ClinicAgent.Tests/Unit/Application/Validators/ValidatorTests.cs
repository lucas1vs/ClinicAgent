using ClinicAgent.Application.Validators;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Application.Validators;

public class ValidatorTests
{
    [Fact]
    public void ContactValidator_WithPhoneLongerThan20_ShouldFail()
    {
        var contact = new Contact(new string('9', 21));

        var result = new ContactValidator().Validate(contact);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ContactValidator_WithValidPhone_ShouldPass()
    {
        var result = new ContactValidator().Validate(new Contact("+5511999999999"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ProfessionalValidator_WithInvalidEmail_ShouldFail()
    {
        var professional = new Professional(Guid.NewGuid(), "Ana", "Souza", "Dermatologia", "email-invalido");

        var result = new ProfessionalValidator().Validate(professional);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(Professional.Email));
    }

    [Fact]
    public void PatientValidator_WithNameLongerThan100_ShouldFail()
    {
        var patient = new Patient(new string('a', 101), "Silva", "hmac", "encrypted");

        var result = new PatientValidator().Validate(patient);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void AppointmentValidator_WithValidAppointment_ShouldPass()
    {
        var start = new DateTime(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);
        var appointment = new Appointment(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), start, start.AddMinutes(30));

        var result = new AppointmentValidator().Validate(appointment);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void PatientContactAuthorizationValidator_WithEmptyRequester_ShouldFail()
    {
        var authorization = new PatientContactAuthorization(
            Guid.NewGuid(), Guid.NewGuid(), Guid.Empty);

        var result = new PatientContactAuthorizationValidator().Validate(authorization);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ClinicValidator_WithInvalidTimeZone_ShouldFail()
    {
        var clinic = new Clinic("Clínica Bem Estar", "+5511999999999", "Rua A, 100", "Fuso/Inexistente");

        var result = new ClinicValidator().Validate(clinic);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(Clinic.TimeZoneId));
    }

    [Fact]
    public void ClinicValidator_WithValidClinic_ShouldPass()
    {
        var clinic = new Clinic("Clínica Bem Estar", "+5511999999999", "Rua A, 100");

        var result = new ClinicValidator().Validate(clinic);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ServiceValidator_WithValidService_ShouldPass()
    {
        var service = new Service(Guid.NewGuid(), "Limpeza de pele", 40, 150m);

        var result = new ServiceValidator().Validate(service);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void PatientValidator_WithInvalidEmail_ShouldFail()
    {
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        patient.SetEmail("email-invalido");

        var result = new PatientValidator().Validate(patient);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ScheduleBlockValidator_WithValidBlock_ShouldPass()
    {
        var start = new DateTime(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);
        var block = new ScheduleBlock(Guid.NewGuid(), start, start.AddHours(10), "Imprevisto");

        var result = new ScheduleBlockValidator().Validate(block);

        Assert.True(result.IsValid);
    }
}
