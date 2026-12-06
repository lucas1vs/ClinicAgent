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
        var professional = new Professional("Ana", "Souza", "Dermatologia", "email-invalido");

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
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), start, start.AddMinutes(30));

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
}
