using System.Net.Sockets;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure;
using ClinicAgent.Infrastructure.Services.Email;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MimeKit;

namespace ClinicAgent.Tests.Unit.Infrastructure.Email;

public class GmailEmailServiceTests
{
    private const string Sender = "domingoslucas81@gmail.com";

    private sealed class FakeTransport : ISmtpTransport
    {
        public List<MimeMessage> Sent { get; } = [];
        public Exception? Error { get; set; }

        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
        {
            if (Error is not null)
                throw Error;

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private static (GmailEmailService Service, FakeTransport Transport) Create()
    {
        var transport = new FakeTransport();
        return (new GmailEmailService(Sender, "Clínica Bem Estar", transport), transport);
    }

    [Fact]
    public async Task SendVerificationCode_ShouldSendFromConfiguredAccountWithCode()
    {
        var (service, transport) = Create();

        await service.SendEmailVerificationCodeAsync(Sender, "Lucas", "123456");

        var message = Assert.Single(transport.Sent);
        Assert.Equal(Sender, message.From.Mailboxes.Single().Address);
        Assert.Equal("Clínica Bem Estar", message.From.Mailboxes.Single().Name);
        Assert.Equal(Sender, message.To.Mailboxes.Single().Address);
        Assert.Equal("Código de verificação - Clínica Bem Estar", message.Subject);
        Assert.Contains("123456", message.TextBody);
        Assert.Contains("<h1>123456</h1>", message.HtmlBody);
        Assert.Contains("5 minutos", message.TextBody);
    }

    [Fact]
    public void VerificationMessage_ShouldEscapeHtmlInName()
    {
        var (service, _) = Create();

        var message = service.BuildVerificationMessage(Sender, "<script>x</script>", "123456");

        Assert.DoesNotContain("<script>", message.HtmlBody);
        Assert.Contains("&lt;script&gt;", message.HtmlBody);
    }

    [Fact]
    public async Task SendTestEmail_ShouldSendTestMessage()
    {
        var (service, transport) = Create();

        await service.SendTestEmailAsync(Sender);

        var message = Assert.Single(transport.Sent);
        Assert.StartsWith("Teste de envio", message.Subject);
        Assert.Equal("Gmail", service.ProviderName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sem-arroba")]
    public async Task Send_ToInvalidAddress_ShouldThrowArgumentException(string email)
    {
        var (service, transport) = Create();

        await Assert.ThrowsAsync<ArgumentException>(() => service.SendTestEmailAsync(email));
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task Send_WhenGmailRejectsLogin_ShouldExplainAppPassword()
    {
        var (service, transport) = Create();
        transport.Error = new AuthenticationException("535 5.7.8 Username and Password not accepted");

        var exception = await Assert.ThrowsAsync<EmailDeliveryException>(() => service.SendTestEmailAsync(Sender));

        Assert.Contains("senha de app", exception.Message);
    }

    [Fact]
    public async Task Send_WhenNetworkFails_ShouldThrowEmailDeliveryException()
    {
        var (service, transport) = Create();
        transport.Error = new SocketException();

        await Assert.ThrowsAsync<EmailDeliveryException>(() =>
            service.SendEmailVerificationCodeAsync(Sender, "Lucas", "123456"));
    }

    [Fact]
    public void Constructor_WithoutPassword_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new GmailEmailService(Sender, " ", "Clínica"));
    }

    private static IEmailService Resolve(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new FakeHostEnvironment());
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IEmailService>();
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "ClinicAgent";
        public string ContentRootPath { get; set; } = "/";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public void Registration_WithAddressAndAppPassword_ShouldUseGmail()
    {
        var service = Resolve(new()
        {
            ["BackgroundJobs:Enabled"] = "false",
            ["Email:GmailAddress"] = Sender,
            ["Email:GmailAppPassword"] = "abcd efgh ijkl mnop"
        });

        Assert.IsType<GmailEmailService>(service);
    }

    [Fact]
    public void Registration_WithoutAppPassword_ShouldOnlyLog()
    {
        var service = Resolve(new()
        {
            ["BackgroundJobs:Enabled"] = "false",
            ["Email:GmailAddress"] = Sender
        });

        Assert.IsType<LoggingEmailService>(service);
    }
}
