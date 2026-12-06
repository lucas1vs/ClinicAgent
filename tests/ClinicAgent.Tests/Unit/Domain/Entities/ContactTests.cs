using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ContactTests
{
    [Fact]
    public void Constructor_WithValidPhone_ShouldCreateActiveContact()
    {
        var contact = new Contact("+5511999999999");

        Assert.NotEqual(Guid.Empty, contact.ContactId);
        Assert.Equal("+5511999999999", contact.PhoneNumber);
        Assert.True(contact.IsActive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithEmptyPhone_ShouldThrowArgumentException(string phone)
    {
        Assert.Throws<ArgumentException>(() => new Contact(phone));
    }
}
