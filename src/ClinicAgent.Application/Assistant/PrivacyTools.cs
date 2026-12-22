using System.ComponentModel;
using ClinicAgent.Application.UseCases.Privacy;

namespace ClinicAgent.Application.Assistant;

// Ferramentas do aviso de privacidade. O modelo não informa clínica, paciente, responsável, versão nem data: tudo
// vem da sessão, da mensagem em andamento e do banco.
public sealed class PrivacyTools
{
    public const string RegisterToolName = "RegistrarManifestacaoPrivacidade";

    private readonly AssistantSession _session;
    private readonly Guid _patientMessageId;
    private readonly RegisterPrivacyManifestationUseCase _register;

    public PrivacyTools(AssistantSession session, Guid patientMessageId, RegisterPrivacyManifestationUseCase register)
    {
        _session = session;
        _patientMessageId = patientMessageId;
        _register = register;
    }

    // O paciente pediu para ver o aviso nesta mensagem.
    public bool NoticeRequested { get; private set; }

    [Description("Mostra o aviso de privacidade da clínica ao paciente. Use só quando ele pedir para ver ou quiser " +
                 "mudar a resposta. O sistema anexa o texto oficial à sua resposta; não escreva o texto.")]
    public string ApresentarAvisoPrivacidade()
    {
        NoticeRequested = true;
        return "O sistema vai anexar o aviso oficial, se a clínica tiver um publicado. Não escreva o texto do aviso.";
    }

    [Description("Registra a resposta do paciente ao aviso de privacidade. Use só quando a última mensagem dele " +
                 "aceitar ou recusar o aviso de forma explícita. O sistema confere a mensagem antes de gravar.")]
    public async Task<ToolResult<PrivacyManifestationInfo>> RegistrarManifestacaoPrivacidadeAsync(
        [Description("true se o paciente aceitou o aviso; false se recusou.")] bool aceita)
    {
        try
        {
            return ToolResult<PrivacyManifestationInfo>.Ok(
                ToInfo(await _register.ExecuteAsync(_session, _patientMessageId, aceita)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            return ToolResult<PrivacyManifestationInfo>.Fail(ex.Message);
        }
    }

    internal static PrivacyManifestationInfo ToInfo(PrivacyManifestation manifestation) =>
        new(manifestation.Accepted ? PrivacyTexts.Accepted : PrivacyTexts.Refused);
}
