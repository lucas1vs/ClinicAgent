using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Tests.Unit.Application.Assistant;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicAgent.Tests.Integration.Api;

// POST /api/dev/chat de ponta a ponta (API + agente + SQLite). O modelo é o roteiro falso; sem Ollama.
public class DevAssistantChatTests
{
    private const string DemoPhone = "+5561999990000";

    private sealed class ChatFactory(bool aiEnabled) : ApiFactory
    {
        public ScriptedChatClient Model { get; } = new();

        protected override string EnvironmentName => "Development";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Ai:Enabled", aiEnabled ? "true" : "false");
            builder.UseSetting("Ai:Model", "modelo-de-teste");
            builder.UseSetting("Assistant:DemoContactPhone", DemoPhone);

            builder.ConfigureTestServices(services =>
            {
                if (!aiEnabled)
                    return;

                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(new FunctionInvokingChatClient(Model));
            });
        }

        // Cadastra a clínica e o contato de demonstração e aponta Assistant:ClinicId para a clínica.
        public async Task<(Clinic Clinic, Contact Contact)> SeedAsync()
        {
            using var scope = Services.CreateSystemScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var clinic = new Clinic("Clínica Demo", "+5561000000000", "Rua Demo, 1");
            var contact = new Contact(DemoPhone);
            db.AddRange(clinic, contact);
            await db.SaveChangesAsync();

            Services.GetRequiredService<AssistantOptions>().ClinicId = clinic.ClinicId;
            return (clinic, contact);
        }

        public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
        {
            using var scope = Services.CreateSystemScope();
            return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        }
    }

    [Fact]
    public async Task Chat_ShouldAnswerAndPersistConversationOfDemoContact()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        var (clinic, contact) = await factory.SeedAsync();
        factory.Model.Reply("Olá! Como posso ajudar?").Reply("Temos limpeza de pele.");

        var first = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Oi", messageId = "m1" });
        var second = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Quais serviços?", messageId = "m2" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Temos limpeza de pele.", body.GetProperty("reply").GetString());
        Assert.Equal("Assistant", body.GetProperty("status").GetString());

        // Continuidade: a segunda chamada levou a primeira troca para o modelo.
        Assert.Equal(4, factory.Model.Calls[1].Messages.Count);

        var conversation = await factory.QueryAsync(db => db.Conversations.Include(c => c.Messages).SingleAsync());
        Assert.Equal((clinic.ClinicId, contact.ContactId), (conversation.ClinicId, conversation.ContactId));
        Assert.Equal(4, conversation.Messages.Count);
    }

    [Fact]
    public async Task Chat_ShouldIgnoreIdentityFieldsSentInBody()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        var (_, contact) = await factory.SeedAsync();
        var victim = new Contact("+5561888887777");
        await factory.QueryAsync(async db => { db.Add(victim); return await db.SaveChangesAsync(); });
        factory.Model.Reply("Olá!");

        var response = await client.PostAsJsonAsync("/api/dev/chat", new
        {
            message = "Oi",
            contactId = victim.ContactId,
            clinicId = Guid.NewGuid(),
            conversationId = Guid.NewGuid(),
            phoneNumber = victim.PhoneNumber
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var conversation = await factory.QueryAsync(db => db.Conversations.SingleAsync());
        Assert.Equal(contact.ContactId, conversation.ContactId);
    }

    [Fact]
    public async Task Chat_WhenModelFails_ShouldReturn503AndKeepOnlyFailedTurn()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        await factory.SeedAsync();
        factory.Model.Throw(new HttpRequestException("fora do ar"));

        var response = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Oi" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var message = await factory.QueryAsync(db => db.ConversationMessages.SingleAsync());
        Assert.Equal(TurnStatus.Failed, message.TurnStatus);
    }

    [Fact]
    public async Task Chat_WithEmptyMessage_ShouldReturn400()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        await factory.SeedAsync();

        var response = await client.PostAsJsonAsync("/api/dev/chat", new { message = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(factory.Model.Calls);
    }

    [Fact]
    public async Task Chat_WithAiDisabled_ShouldReturn503()
    {
        using var factory = new ChatFactory(aiEnabled: false);
        var client = factory.CreateClient();
        await factory.SeedAsync();

        var response = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Oi" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Chat_OutsideDevelopment_ShouldReturn404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Oi" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Handoff_ShouldShowInHumanListAndReturnToAssistant()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        var (clinic, _) = await factory.SeedAsync();
        var admin = await factory.CreateClinicAsync(clinic.ClinicId);
        factory.Model
            .CallTool("EncaminharParaClinica", new() { ["motivo"] = "pedido fora das regras" })
            .Reply("Vou chamar a equipe.");

        var chat = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Posso levar meu cachorro na consulta?" });
        var chatBody = await chat.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(chatBody.GetProperty("handedOff").GetBoolean());

        // Enquanto está com a clínica, a IA não responde.
        var silent = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Alô?" });
        Assert.Equal(JsonValueKind.Null, (await silent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reply").ValueKind);

        var list = await admin.Client.GetFromJsonAsync<JsonElement>("/api/dev/conversations/human");
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal(DemoPhone, item.GetProperty("contactPhone").GetString());
        Assert.Equal("pedido fora das regras", item.GetProperty("reason").GetString());
        Assert.Equal(3, item.GetProperty("lastMessages").GetArrayLength());

        var conversationId = chatBody.GetProperty("conversationId").GetGuid();
        var anonymous = await client.PostAsync($"/api/dev/conversations/{conversationId}/return-to-assistant", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // Quem devolveu é o usuário logado; um nome enviado no corpo é ignorado.
        var back = await admin.Client.PostAsJsonAsync($"/api/dev/conversations/{conversationId}/return-to-assistant", new { returnedBy = "Outra pessoa" });

        Assert.Equal(HttpStatusCode.NoContent, back.StatusCode);
        var conversation = await factory.QueryAsync(db => db.Conversations.SingleAsync());
        Assert.Equal(ConversationStatus.Assistant, conversation.Status);
        Assert.StartsWith("Admin ", conversation.ReturnedBy);
        Assert.NotNull(conversation.ReturnedAt);
        Assert.Equal("pedido fora das regras", conversation.HandoffReason);
    }

    [Fact]
    public async Task PatientAskingForAPerson_ShouldGoToClinicWithoutCallingModel()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        await factory.SeedAsync();

        var chat = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Quero falar com um atendente" });
        var body = await chat.Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(body.GetProperty("handedOff").GetBoolean());
        Assert.Empty(factory.Model.Calls);
    }

    [Fact]
    public async Task DeleteConversation_ShouldRemoveHistory()
    {
        using var factory = new ChatFactory(aiEnabled: true);
        var client = factory.CreateClient();
        var (clinic, _) = await factory.SeedAsync();
        var admin = await factory.CreateClinicAsync(clinic.ClinicId);
        var otherClinic = await factory.CreateClinicAsync();
        factory.Model.Reply("Olá!");
        var chat = await client.PostAsJsonAsync("/api/dev/chat", new { message = "Oi" });
        var conversationId = (await chat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("conversationId").GetGuid();

        // Administrador de outra clínica não alcança a conversa.
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherClinic.Client.DeleteAsync($"/api/dev/conversations/{conversationId}")).StatusCode);

        var deleted = await admin.Client.DeleteAsync($"/api/dev/conversations/{conversationId}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await factory.QueryAsync(db => db.Conversations.CountAsync()));
        Assert.Equal(0, await factory.QueryAsync(db => db.ConversationMessages.CountAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.DeleteAsync($"/api/dev/conversations/{conversationId}")).StatusCode);
    }
}
