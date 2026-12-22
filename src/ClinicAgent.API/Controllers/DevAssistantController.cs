using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.Assistant;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

// Rotas de demonstração do assistente, disponíveis só em desenvolvimento.
// O chat é anônimo porque quem conversa é o paciente, que não tem login. O contato é sempre o telefone de
// demonstração da configuração (Assistant:DemoContactPhone), nunca um valor enviado pelo cliente: o corpo
// da requisição não tem telefone, contato, clínica nem id de conversa.
// As rotas de conversas são da equipe: exigem login e só alcançam a clínica do token.
[ApiController]
[Route("api/dev")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class DevAssistantController : ControllerBase
{
    public sealed record ChatRequest(string Message, string? MessageId);

    public sealed record ChatResponse(Guid ConversationId, string Status, string? Reply, bool HandedOff, bool Duplicate);

    public sealed record HumanConversationResponse(
        Guid ConversationId,
        string ContactPhone,
        string? Reason,
        DateTime? HandedOffAt,
        IReadOnlyList<HumanConversationMessage> LastMessages);

    public sealed record HumanConversationMessage(string Role, string Content, DateTime CreatedAt);

    private const int MessagesShownToClinic = 10;

    private readonly IWebHostEnvironment _environment;

    public DevAssistantController(IWebHostEnvironment environment)
    {
        _environment = environment;
    }

    // Conversa com o assistente como o contato de demonstração.
    [HttpPost("chat")]
    [AllowAnonymous]
    [SystemDataScope]
    [ProducesResponseType(typeof(ChatResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ChatResponse>> Chat(
        [FromBody] ChatRequest request,
        [FromServices] IServiceProvider services,
        [FromServices] AssistantOptions options,
        [FromServices] AssistantSessionResolver sessionResolver,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        // Sem Ai:Enabled o IChatClient e o agente não são registrados.
        var useCase = services.GetService<HandleChatMessageUseCase>();

        if (useCase is null)
            throw new AssistantUnavailableException(
                "A IA está desligada. Ligue com Ai:Enabled=true e Ai:Model (veja o README).");

        if (string.IsNullOrWhiteSpace(options.DemoContactPhone))
            throw new AssistantUnavailableException(
                "Assistant:DemoContactPhone não foi configurado (telefone de um contato já cadastrado).");

        var session = await sessionResolver.ResolveAsync(options.DemoContactPhone);
        var result = await useCase.ExecuteAsync(session, request.Message, request.MessageId, cancellationToken);

        return Ok(new ChatResponse(
            result.ConversationId, result.Status.ToString(), result.Reply, result.HandedOffNow, result.Duplicate));
    }

    // Conversas que a IA passou para a clínica, com as últimas mensagens.
    [HttpGet("conversations/human")]
    [ProducesResponseType(typeof(IReadOnlyList<HumanConversationResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<HumanConversationResponse>>> ListHumanConversations(
        [FromServices] ICurrentUser currentUser,
        [FromServices] IConversationRepository repository)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        var conversations = await repository.ListWithHumanAsync(currentUser.ClinicId);
        var result = new List<HumanConversationResponse>();

        foreach (var conversation in conversations)
        {
            var messages = await repository.ListLastMessagesAsync(conversation.ConversationId, MessagesShownToClinic);

            result.Add(new HumanConversationResponse(
                conversation.ConversationId,
                conversation.Contact.PhoneNumber,
                conversation.HandoffReason,
                conversation.HandedOffAt,
                messages.Select(m => new HumanConversationMessage(m.Role.ToString(), m.Content, m.CreatedAt)).ToList()));
        }

        return Ok(result);
    }

    // A clínica terminou o atendimento e devolve a conversa para a IA. Fica registrado o usuário logado.
    [HttpPost("conversations/{conversationId:guid}/return-to-assistant")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReturnToAssistant(
        Guid conversationId,
        [FromServices] ICurrentUser currentUser,
        [FromServices] ReturnConversationToAssistantUseCase useCase)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        await useCase.ExecuteAsync(currentUser.ClinicId, conversationId, currentUser.Name);
        return NoContent();
    }

    // Exclusão do histórico a pedido do paciente (LGPD).
    [HttpDelete("conversations/{conversationId:guid}")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteConversation(
        Guid conversationId,
        [FromServices] ICurrentUser currentUser,
        [FromServices] DeleteConversationUseCase useCase)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        await useCase.ExecuteAsync(currentUser.ClinicId, conversationId);
        return NoContent();
    }
}
