using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.Services.Privacy;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

public class PrivacyAnswerDetectorTests
{
    [Theory]
    [InlineData("Li e aceito")]
    [InlineData("li e aceito.")]
    [InlineData("Eu li, e aceito!")]
    [InlineData("ACEITO")]
    [InlineData("Sim, aceito")]
    [InlineData("Concordo com o aviso de privacidade")]
    [InlineData("Li e concordo com os termos, obrigada")]
    [InlineData("Li e aceito. Quero marcar para terça às 9h.")]
    public void ExplicitAcceptance_ShouldBeAccepted(string message)
    {
        var answer = PrivacyAnswerDetector.Detect(message, answersPrompt: true);

        Assert.Equal(PrivacyAnswerKind.Accept, answer.Kind);
        Assert.DoesNotContain("terça", answer.Phrase);
    }

    [Theory]
    [InlineData("Não aceito")]
    [InlineData("nao concordo com o aviso")]
    [InlineData("Li e não aceito")]
    [InlineData("Recuso")]
    public void ExplicitRefusal_ShouldBeRefused(string message) =>
        Assert.Equal(PrivacyAnswerKind.Refuse, PrivacyAnswerDetector.Detect(message, answersPrompt: true).Kind);

    [Theory]
    [InlineData("ok")]
    [InlineData("Entendi")]
    [InlineData("talvez")]
    [InlineData("sim")]
    [InlineData("👍 beleza")]
    [InlineData("pode ser")]
    [InlineData("não")]
    [InlineData("Aceito?")]
    [InlineData("acho que aceito")]
    [InlineData("aceito, mas não quero receber mensagens")]
    [InlineData("Aceito. Mas só se apagarem meus dados depois.")]
    [InlineData("Aceito. Não aceito.")]
    [InlineData("Se eu disser que aceito, o que acontece")]
    [InlineData("minha mãe falou que aceita")]
    [InlineData("Aceito o horário de terça")]
    public void AmbiguousAnswer_ShouldBeUnclear(string message) =>
        Assert.Equal(PrivacyAnswerKind.Unclear, PrivacyAnswerDetector.Detect(message, answersPrompt: true).Kind);

    // Fora do pedido, "aceito" pode ser sobre um horário. Só vale o que cita o aviso ou a leitura.
    [Theory]
    [InlineData("aceito", PrivacyAnswerKind.None)]
    [InlineData("ok", PrivacyAnswerKind.None)]
    [InlineData("não aceito", PrivacyAnswerKind.None)]
    [InlineData("Li e aceito", PrivacyAnswerKind.Accept)]
    [InlineData("aceito o aviso de privacidade", PrivacyAnswerKind.Accept)]
    public void LaterInTheConversation_ShouldNeedToMentionTheNotice(string message, PrivacyAnswerKind expected) =>
        Assert.Equal(expected, PrivacyAnswerDetector.Detect(message, answersPrompt: false).Kind);

    [Fact]
    public void UnrelatedMessage_ShouldNotBeAnAnswer() =>
        Assert.Equal(PrivacyAnswerKind.None,
            PrivacyAnswerDetector.Detect("Quero marcar uma limpeza de pele para terça", answersPrompt: true).Kind);

    [Theory]
    [InlineData("Seu aceite foi registrado! Qual horário prefere?", "Qual horário prefere?", true)]
    [InlineData("Registrei sua concordância com o aviso.", "", true)]
    [InlineData("Seu aceite ainda não foi registrado.", "Seu aceite ainda não foi registrado.", false)]
    [InlineData("Sua consulta está confirmada. O preço é R$ 150.00.", "Sua consulta está confirmada. O preço é R$ 150.00.", false)]
    public void FalseClaims_ShouldBeRemovedFromModelText(string text, string expected, bool claimed) =>
        Assert.Equal((expected, claimed), PrivacyTexts.RemoveFalseClaims(text));

    [Theory]
    [InlineData("Quero ver o aviso", true)]
    [InlineData("Pode me mandar o aviso de privacidade, por favor?", true)]
    [InlineData("Me mostra a política de privacidade de novo", true)]
    [InlineData("Não quero ver o aviso", false)]
    [InlineData("Me manda um aviso antes da consulta", false)]
    [InlineData("Pode mandar o aviso da consulta?", false)]
    [InlineData("Quero ver os horários", false)]
    public void AsksForNotice_ShouldOnlyMatchThePrivacyNotice(string message, bool expected) =>
        Assert.Equal(expected, PrivacyAnswerDetector.AsksForNotice(message));
}
