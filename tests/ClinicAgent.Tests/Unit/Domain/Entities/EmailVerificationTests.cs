using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class EmailVerificationTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private static EmailVerification Create() =>
        new(Guid.NewGuid(), " Maria@Email.com ", "hash", Now);

    [Fact]
    public void Constructor_ShouldNormalizeEmailAndSetExpiration()
    {
        var verification = Create();

        Assert.Equal("maria@email.com", verification.Email);
        Assert.Equal(Now.AddMinutes(5), verification.ExpiresAt);
        Assert.False(verification.IsVerified);
    }

    [Fact]
    public void CanAttemptVerification_AfterExpiration_ShouldBeFalse()
    {
        var verification = Create();

        Assert.True(verification.CanAttemptVerification(Now.AddMinutes(4)));
        Assert.False(verification.CanAttemptVerification(Now.AddMinutes(5)));
    }

    [Fact]
    public void RegisterFailedAttempt_AfterLimit_ShouldBlockVerification()
    {
        var verification = Create();

        for (var i = 0; i < EmailVerification.MaxFailedAttempts; i++)
            verification.RegisterFailedAttempt();

        Assert.False(verification.CanAttemptVerification(Now));
        Assert.Throws<InvalidOperationException>(verification.RegisterFailedAttempt);
        Assert.Throws<InvalidOperationException>(() => verification.MarkAsVerified(Now));
    }

    [Fact]
    public void MarkAsVerified_ShouldBlockNewAttempts()
    {
        var verification = Create();

        verification.MarkAsVerified(Now);

        Assert.True(verification.IsVerified);
        Assert.False(verification.CanAttemptVerification(Now));
    }

    [Fact]
    public void Renew_BeforeCooldown_ShouldThrowInvalidOperationException()
    {
        var verification = Create();

        Assert.Throws<InvalidOperationException>(() => verification.Renew("new", Now.AddSeconds(30)));
    }

    [Fact]
    public void Renew_AfterCooldown_ShouldResetAttemptsAndExpiration()
    {
        var verification = Create();
        verification.RegisterFailedAttempt();

        verification.Renew("new", Now.AddMinutes(2));

        Assert.Equal("new", verification.CodeHash);
        Assert.Equal(0, verification.FailedAttempts);
        Assert.Equal(1, verification.ResendCount);
        Assert.Equal(Now.AddMinutes(7), verification.ExpiresAt);
    }

    [Fact]
    public void Renew_AfterLimit_ShouldThrowInvalidOperationException()
    {
        var verification = Create();
        var time = Now;

        for (var i = 0; i < EmailVerification.MaxResends; i++)
        {
            time = time.AddMinutes(2);
            verification.Renew("new", time);
        }

        Assert.Throws<InvalidOperationException>(() => verification.Renew("new", time.AddMinutes(2)));
    }
}
