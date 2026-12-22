using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class PrivacyTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid ClinicId = Guid.NewGuid();

    private static PrivacyNotice Notice(string content = "Texto do aviso.", int version = 1) =>
        new(ClinicId, version, content, Guid.NewGuid(), Now);

    private static Patient Person(string birthDate, bool verified = true, Guid? clinicId = null)
    {
        var patient = new Patient("Pessoa", "Silva", Guid.NewGuid().ToString("N"), "cifrado");
        patient.AssignToClinic(clinicId ?? ClinicId);
        patient.SetBirthDate(DateOnly.Parse(birthDate), DateOnly.FromDateTime(Now));
        if (verified)
        {
            patient.SetEmail("pessoa@email.com");
            patient.MarkEmailAsVerified();
        }

        return patient;
    }

    [Fact]
    public void Notice_ShouldHashItsContent_AndDetectAChange()
    {
        var notice = Notice("  Linha 1\r\nLinha 2  ");

        Assert.Equal("Linha 1\nLinha 2", notice.Content);
        Assert.Equal(PrivacyNotice.ComputeHash("Linha 1\nLinha 2"), notice.ContentHash);
        Assert.True(notice.HasIntactContent);

        typeof(PrivacyNotice).GetProperty(nameof(PrivacyNotice.Content))!.SetValue(notice, "Outro texto");
        Assert.False(notice.HasIntactContent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Notice_WithoutContent_ShouldThrow(string? content) =>
        Assert.Throws<ArgumentException>(() => Notice(content!));

    [Fact]
    public void Notice_TooLong_ShouldThrow() =>
        Assert.Throws<ArgumentException>(() => Notice(new string('a', PrivacyNotice.MaxContentLength + 1)));

    [Fact]
    public void Acceptance_ShouldRequireAwaitingRequestCurrentNoticeAndPatientMessage()
    {
        var notice = Notice();
        var patientId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        var request = new PrivacyConsentRequest(patientId, notice, patientId, conversationId, Guid.NewGuid(), Now);
        var evidence = new ConversationMessage(conversationId, 3, MessageRole.Patient, "Li e aceito", Now);

        PrivacyAcceptance Accept(
            ConversationMessage message, PatientRelationship relationship = PatientRelationship.Self) => new(
            request, notice, relationship, Guid.NewGuid(), ConversationChannel.WhatsApp, message, "Li e aceito", Now);

        Assert.True(Accept(evidence).Covers(notice));
        Assert.False(Accept(evidence).Covers(Notice(version: 2)));

        // Mensagem do assistente, de outra conversa, ou relação que não bate com quem respondeu.
        Assert.Throws<InvalidOperationException>(() =>
            Accept(new ConversationMessage(conversationId, 4, MessageRole.Assistant, "Li e aceito", Now)));
        Assert.Throws<InvalidOperationException>(() =>
            Accept(new ConversationMessage(Guid.NewGuid(), 3, MessageRole.Patient, "Li e aceito", Now)));
        Assert.Throws<InvalidOperationException>(() => Accept(evidence, PatientRelationship.Parent));

        notice.Supersede(Now);
        Assert.Throws<InvalidOperationException>(() => Accept(evidence));
    }

    [Fact]
    public void Guardianship_ShouldValidateBothPeople()
    {
        var child = Person("2018-03-02", verified: false);
        var mother = Person("1990-05-10");

        void Create(Patient dependent, Patient guardian, PatientRelationship relationship = PatientRelationship.Parent) =>
            _ = new PatientGuardianship(dependent, guardian, relationship, Now);

        Create(child, mother);
        Assert.Throws<ArgumentException>(() => Create(child, mother, PatientRelationship.Self));
        Assert.Throws<InvalidOperationException>(() => Create(child, child));
        Assert.Throws<InvalidOperationException>(() => Create(mother, Person("1980-01-01")));
        Assert.Throws<InvalidOperationException>(() => Create(child, Person("2012-01-01")));
        Assert.Throws<InvalidOperationException>(() => Create(child, Person("1980-01-01", verified: false)));
        Assert.Throws<InvalidOperationException>(() => Create(child, Person("1980-01-01", clinicId: Guid.NewGuid())));
    }
}
