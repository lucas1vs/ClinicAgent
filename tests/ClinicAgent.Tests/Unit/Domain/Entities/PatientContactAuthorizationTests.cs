using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class PatientContactAuthorizationTests
{
    private static PatientContactAuthorization CreateAuthorization() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void Constructor_ShouldCreatePendingAuthorization()
    {
        var authorization = CreateAuthorization();

        Assert.NotEqual(Guid.Empty, authorization.PatientContactAuthorizationId);
        Assert.Equal(AuthorizationStatus.Pending, authorization.Status);
        Assert.Null(authorization.RespondedAt);
        Assert.Null(authorization.RevokedAt);
    }

    [Fact]
    public void Accept_WhenPending_ShouldAuthorize()
    {
        var authorization = CreateAuthorization();

        authorization.Accept();

        Assert.Equal(AuthorizationStatus.Authorized, authorization.Status);
        Assert.NotNull(authorization.RespondedAt);
    }

    [Fact]
    public void Reject_WhenPending_ShouldReject()
    {
        var authorization = CreateAuthorization();

        authorization.Reject();

        Assert.Equal(AuthorizationStatus.Rejected, authorization.Status);
        Assert.NotNull(authorization.RespondedAt);
    }

    [Fact]
    public void Accept_WhenNotPending_ShouldThrowInvalidOperationException()
    {
        var authorization = CreateAuthorization();
        authorization.Reject();

        Assert.Throws<InvalidOperationException>(authorization.Accept);
    }

    [Fact]
    public void Reject_WhenNotPending_ShouldThrowInvalidOperationException()
    {
        var authorization = CreateAuthorization();
        authorization.Accept();

        Assert.Throws<InvalidOperationException>(authorization.Reject);
    }

    [Fact]
    public void Revoke_WhenAuthorized_ShouldRevoke()
    {
        var authorization = CreateAuthorization();
        authorization.Accept();

        authorization.Revoke();

        Assert.Equal(AuthorizationStatus.Revoked, authorization.Status);
        Assert.NotNull(authorization.RevokedAt);
    }

    [Fact]
    public void Revoke_WhenPending_ShouldThrowInvalidOperationException()
    {
        var authorization = CreateAuthorization();

        Assert.Throws<InvalidOperationException>(authorization.Revoke);
    }
}
