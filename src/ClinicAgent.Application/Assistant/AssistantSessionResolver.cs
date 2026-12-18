using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.Assistant;

// Transforma um telefone confiável em AssistantSession. "Confiável" quer dizer que quem chama já sabe
// que o telefone é de quem está falando: hoje a rota de demonstração (telefone fixo da configuração);
// no futuro, o webhook do WhatsApp com a assinatura validada. Nunca um telefone digitado pelo cliente.
public sealed class AssistantSessionResolver
{
    private readonly AssistantOptions _options;
    private readonly IClinicRepository _clinicRepository;
    private readonly IContactRepository _contactRepository;

    public AssistantSessionResolver(
        AssistantOptions options,
        IClinicRepository clinicRepository,
        IContactRepository contactRepository)
    {
        _options = options;
        _clinicRepository = clinicRepository;
        _contactRepository = contactRepository;
    }

    public async Task<AssistantSession> ResolveAsync(string trustedPhoneNumber)
    {
        if (_options.ClinicId == Guid.Empty)
            throw new AssistantUnavailableException(
                "Assistant:ClinicId não foi configurado. Informe o id da clínica atendida (veja o README).");

        var clinic = await _clinicRepository.GetByIdAsync(_options.ClinicId);

        if (clinic is null || !clinic.IsActive)
            throw new AssistantUnavailableException("A clínica configurada em Assistant:ClinicId não existe ou está inativa.");

        if (string.IsNullOrWhiteSpace(trustedPhoneNumber))
            throw new ArgumentException("O telefone do contato é obrigatório.");

        var contact = await _contactRepository.GetByPhoneNumberAsync(trustedPhoneNumber.Trim());

        if (contact is null || !contact.IsActive)
            throw new KeyNotFoundException("Contato não encontrado.");

        return new AssistantSession(clinic.ClinicId, contact.ContactId);
    }
}
