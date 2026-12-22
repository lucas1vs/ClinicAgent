using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ClinicAccessTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Membership_ShouldStartActive_AndReactivateWithNewRole()
    {
        var membership = new ClinicMembership(Guid.NewGuid(), Guid.NewGuid(), ClinicRole.ClinicAdmin, Now);
        Assert.True(membership.IsActive);
        Assert.Equal(Now, membership.CreatedAt);

        membership.Deactivate();
        Assert.False(membership.IsActive);

        membership.Reactivate(ClinicRole.Receptionist);
        Assert.True(membership.IsActive);
        Assert.Equal(ClinicRole.Receptionist, membership.Role);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void Membership_WithUnknownRole_ShouldThrow(int role)
    {
        Assert.Throws<ArgumentException>(() =>
            new ClinicMembership(Guid.NewGuid(), Guid.NewGuid(), (ClinicRole)role, Now));
    }

    [Fact]
    public void Session_ShouldEndByDeadlineOrRevocation()
    {
        var session = new UserSession(Guid.NewGuid(), Guid.NewGuid(), Now, TimeSpan.FromDays(7));

        Assert.True(session.IsActive(Now.AddDays(7).AddSeconds(-1)));
        Assert.False(session.IsActive(Now.AddDays(7)));

        session.Revoke(Now.AddHours(1));
        session.Revoke(Now.AddHours(2));
        Assert.False(session.IsActive(Now.AddHours(3)));
        Assert.Equal(Now.AddHours(1), session.RevokedAt);
    }

    [Fact]
    public void RefreshToken_ShouldBeUsedOnlyOnce()
    {
        var token = new RefreshToken(Guid.NewGuid(), "hash", Now);
        token.MarkUsed(Now);

        Assert.Throws<InvalidOperationException>(() => token.MarkUsed(Now));
    }

    [Fact]
    public void Patient_ShouldNotMoveToAnotherClinic()
    {
        var clinicId = Guid.NewGuid();
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        patient.AssignToClinic(clinicId);
        patient.AssignToClinic(clinicId);

        Assert.Throws<InvalidOperationException>(() => patient.AssignToClinic(Guid.NewGuid()));
        Assert.Equal(clinicId, patient.ClinicId);
    }
}
