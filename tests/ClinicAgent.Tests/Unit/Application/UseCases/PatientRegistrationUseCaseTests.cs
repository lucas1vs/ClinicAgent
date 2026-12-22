using ClinicAgent.Application.UseCases.Patients;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Unit.Application.UseCases;

public class PatientRegistrationUseCaseTests
{
    [Fact]
    public async Task Register_ShouldCreatePatientContactAuthorizationAndSendCode()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();

        var result = await ctx.Register.ExecuteAsync(ctx.MariaCommand());

        var patient = await ctx.Context.Patients.SingleAsync();
        Assert.Equal(result.PatientId, patient.PatientId);
        Assert.Equal("maria@email.com", patient.Email);
        Assert.False(patient.IsEmailVerified);
        Assert.NotNull(patient.PrivacyAcceptedAt);
        Assert.DoesNotContain("52998224725", patient.CpfHmac);
        Assert.Equal("52998224725", ctx.CpfProtector.Decrypt(patient.CpfEncrypted));

        var authorization = await ctx.Context.PatientContactAuthorizations.SingleAsync();
        Assert.Equal(AuthorizationStatus.Authorized, authorization.Status);
        Assert.Equal(result.ContactId, authorization.ContactId);

        var (email, code) = Assert.Single(ctx.Email.Sent);
        Assert.Equal("maria@email.com", email);
        var verification = await ctx.Context.EmailVerifications.SingleAsync();
        Assert.NotEqual(code, verification.CodeHash);
    }

    [Fact]
    public async Task Register_WithoutPrivacyAcceptance_ShouldThrow()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Register.ExecuteAsync(ctx.MariaCommand(privacy: false)));

        Assert.Empty(ctx.Email.Sent);
    }

    [Fact]
    public async Task Register_WithInvalidCpf_ShouldThrowArgumentException()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ctx.Register.ExecuteAsync(ctx.MariaCommand(cpf: "529.982.247-24")));
    }

    [Fact]
    public async Task Register_WithExistingCpf_ShouldThrow()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        await ctx.Register.ExecuteAsync(ctx.MariaCommand());

        var other = ctx.MariaCommand() with { PhoneNumber = "+5511888888888", Cpf = "52998224725" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.Register.ExecuteAsync(other));
    }

    [Fact]
    public async Task Register_Minor_ShouldThrow()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var minor = ctx.MariaCommand() with { BirthDate = new DateOnly(2015, 1, 1) };

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.Register.ExecuteAsync(minor));
    }

    [Fact]
    public async Task Verify_WithCorrectCode_ShouldMarkEmailAsVerified()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var result = await ctx.Register.ExecuteAsync(ctx.MariaCommand());

        await ctx.Verify.ExecuteAsync(result.EmailVerificationId, ctx.Email.LastCode);

        var patient = await ctx.Context.Patients.SingleAsync();
        Assert.True(patient.IsEmailVerified);
        Assert.True((await ctx.Context.EmailVerifications.SingleAsync()).IsVerified);
    }

    [Fact]
    public async Task Verify_WithWrongCode_ShouldCountAttempt()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var result = await ctx.Register.ExecuteAsync(ctx.MariaCommand());
        var wrong = ctx.Email.LastCode == "000000" ? "111111" : "000000";

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Verify.ExecuteAsync(result.EmailVerificationId, wrong));

        var verification = await ctx.Context.EmailVerifications.AsNoTracking().SingleAsync();
        Assert.Equal(1, verification.FailedAttempts);
        Assert.False((await ctx.Context.Patients.SingleAsync()).IsEmailVerified);
    }

    [Fact]
    public async Task Verify_AfterExpiration_ShouldThrow()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var result = await ctx.Register.ExecuteAsync(ctx.MariaCommand());

        ctx.Time.Advance(TimeSpan.FromMinutes(6));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Verify.ExecuteAsync(result.EmailVerificationId, ctx.Email.LastCode));
    }

    [Fact]
    public async Task Resend_ShouldSendNewCodeThatWorks()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var result = await ctx.Register.ExecuteAsync(ctx.MariaCommand());

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.Resend.ExecuteAsync(result.EmailVerificationId));

        ctx.Time.Advance(TimeSpan.FromMinutes(6));
        await ctx.Resend.ExecuteAsync(result.EmailVerificationId);

        Assert.Equal(2, ctx.Email.Sent.Count);
        await ctx.Verify.ExecuteAsync(result.EmailVerificationId, ctx.Email.LastCode);
        Assert.True((await ctx.Context.Patients.SingleAsync()).IsEmailVerified);
    }

    [Fact]
    public async Task RegisterDependent_WithVerifiedGuardian_ShouldAuthorizeGuardianContact()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var guardian = await ctx.Register.ExecuteAsync(ctx.MariaCommand());
        await ctx.Verify.ExecuteAsync(guardian.EmailVerificationId, ctx.Email.LastCode);

        var dependentId = await ctx.RegisterDependent.ExecuteAsync(new RegisterDependentCommand(
            ctx.Clinic.ClinicId, guardian.ContactId, "Pedro", "Silva", "111.444.777-35", new DateOnly(2018, 3, 2)));

        var authorization = await ctx.Context.PatientContactAuthorizations
            .SingleAsync(a => a.PatientId == dependentId);
        Assert.Equal(guardian.ContactId, authorization.ContactId);
        Assert.Equal(AuthorizationStatus.Authorized, authorization.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegisterDependent_ShouldOnlyHaveAcceptanceWhenGuardianAccepted(bool guardianAccepted)
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var guardian = await ctx.Register.ExecuteAsync(ctx.MariaCommand());
        await ctx.Verify.ExecuteAsync(guardian.EmailVerificationId, ctx.Email.LastCode);
        if (!guardianAccepted)
        {
            await ctx.Context.Patients.ExecuteUpdateAsync(s => s.SetProperty(p => p.PrivacyAcceptedAt, (DateTime?)null));
            ctx.Context.ChangeTracker.Clear();
        }

        var dependentId = await ctx.RegisterDependent.ExecuteAsync(new RegisterDependentCommand(
            ctx.Clinic.ClinicId, guardian.ContactId, "Pedro", "Silva", "111.444.777-35", new DateOnly(2018, 3, 2)));

        var dependent = await ctx.Context.Patients.SingleAsync(p => p.PatientId == dependentId);
        Assert.Equal(guardianAccepted, dependent.PrivacyAcceptedAt is not null);
    }

    [Fact]
    public async Task RegisterDependent_WithUnverifiedGuardian_ShouldThrow()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var guardian = await ctx.Register.ExecuteAsync(ctx.MariaCommand());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.RegisterDependent.ExecuteAsync(new RegisterDependentCommand(
                ctx.Clinic.ClinicId, guardian.ContactId, "Pedro", "Silva", "111.444.777-35", new DateOnly(2018, 3, 2))));
    }

    [Fact]
    public async Task RegisterDependent_Adult_ShouldThrow()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var guardian = await ctx.Register.ExecuteAsync(ctx.MariaCommand());
        await ctx.Verify.ExecuteAsync(guardian.EmailVerificationId, ctx.Email.LastCode);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.RegisterDependent.ExecuteAsync(new RegisterDependentCommand(
                ctx.Clinic.ClinicId, guardian.ContactId, "João", "Silva", "111.444.777-35", new DateOnly(1995, 3, 2))));
    }

    [Fact]
    public async Task AcceptPrivacyNotice_ShouldRecordTheTimeAndKeepTheFirstOne()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var patient = await ctx.AddPatientWithoutAcceptanceAsync();
        var firstAcceptance = ctx.Time.GetUtcNow().UtcDateTime;

        await ctx.AcceptPrivacyNotice.ExecuteAsync(patient.PatientId, accepted: true);
        ctx.Time.Advance(TimeSpan.FromDays(1));
        await ctx.AcceptPrivacyNotice.ExecuteAsync(patient.PatientId, accepted: true);

        var saved = await ctx.Context.Patients.AsNoTracking().SingleAsync();
        Assert.Equal(firstAcceptance, saved.PrivacyAcceptedAt);
        Assert.Equal(DateTimeKind.Utc, saved.PrivacyAcceptedAt!.Value.Kind);
    }

    [Fact]
    public async Task AcceptPrivacyNotice_WhenNotAccepted_ShouldThrowAndRecordNothing()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        var patient = await ctx.AddPatientWithoutAcceptanceAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.AcceptPrivacyNotice.ExecuteAsync(patient.PatientId, accepted: false));

        Assert.Null((await ctx.Context.Patients.AsNoTracking().SingleAsync()).PrivacyAcceptedAt);
    }

    [Fact]
    public async Task AcceptPrivacyNotice_WithUnknownPatient_ShouldThrowKeyNotFound()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            ctx.AcceptPrivacyNotice.ExecuteAsync(Guid.NewGuid(), accepted: true));
    }

    [Fact]
    public async Task Register_WhenEmailFails_ShouldKeepRegistrationAndAllowResend()
    {
        await using var ctx = await PatientRegistrationTestContext.CreateAsync();
        ctx.Email.Fail = true;

        await Assert.ThrowsAsync<ClinicAgent.Application.Abstractions.Services.EmailDeliveryException>(() =>
            ctx.Register.ExecuteAsync(ctx.MariaCommand()));

        var verification = await ctx.Context.EmailVerifications.SingleAsync();
        ctx.Email.Fail = false;
        ctx.Time.Advance(TimeSpan.FromMinutes(1));

        await ctx.Resend.ExecuteAsync(verification.EmailVerificationId);
        await ctx.Verify.ExecuteAsync(verification.EmailVerificationId, ctx.Email.LastCode);

        Assert.True((await ctx.Context.Patients.SingleAsync()).IsEmailVerified);
    }
}
