using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Infrastructure.BackgroundJobs;
using ClinicAgent.Infrastructure.Identity;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Infrastructure.Services.Ai;
using ClinicAgent.Infrastructure.Services.Calendar;
using ClinicAgent.Infrastructure.Services.Email;
using ClinicAgent.Infrastructure.Services.Notifications;
using ClinicAgent.Infrastructure.Services.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OllamaSharp;

namespace ClinicAgent.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection")));

        // Quem decide a clínica visível (IClinicScope) é a API. Sem esse registro nada acessa o banco.
        services.AddScoped<SystemDataAccess>();

        // Repositories
        services.AddScoped<IClinicRepository, ClinicRepository>();
        services.AddScoped<IProfessionalRepository, ProfessionalRepository>();
        services.AddScoped<IServiceRepository, ServiceRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<IScheduleBlockRepository, ScheduleBlockRepository>();
        services.AddScoped<IPatientRepository, PatientRepository>();
        services.AddScoped<IPatientContactAuthorizationRepository, PatientContactAuthorizationRepository>();
        services.AddScoped<IContactRepository, ContactRepository>();
        services.AddScoped<IEmailVerificationRepository, EmailVerificationRepository>();
        services.AddScoped<IGoogleCalendarConnectionRepository, GoogleCalendarConnectionRepository>();
        services.AddScoped<IConversationRepository, ConversationRepository>();
        services.AddScoped<IToolExecutionRepository, ConversationRepository>();
        services.AddScoped<IPrivacyRepository, PrivacyRepository>();
        services.AddScoped<IClinicMembershipRepository, ClinicMembershipRepository>();
        services.AddScoped<IUserSessionRepository, UserSessionRepository>();

        AddIdentity(services);

        // Segurança: as chaves vêm de user-secrets ou variáveis de ambiente, nunca do repositório.
        // São lidas só quando um serviço é usado, para a API subir mesmo sem elas configuradas.
        services.AddSingleton<IVerificationCodeService>(_ =>
            new VerificationCodeService(RequireSetting(configuration, "Security:VerificationCodeSecret")));

        services.AddSingleton<ICpfProtector>(_ =>
            new CpfProtector(
                RequireSetting(configuration, "Security:CpfHmacKey"),
                RequireSetting(configuration, "Security:CpfEncryptionKey")));

        services.AddSingleton<IMessageFingerprint>(_ =>
            new MessageFingerprint(RequireSetting(configuration, "Security:CpfHmacKey")));

        services.AddSingleton<ISecretProtector>(_ =>
            new AesGcmSecretProtector(RequireSetting(configuration, "Security:TokenEncryptionKey")));

        // E-mail: Gmail quando configurado, senão só log.
        var gmailAddress = configuration["Email:GmailAddress"];
        var gmailPassword = configuration["Email:GmailAppPassword"];

        if (!string.IsNullOrWhiteSpace(gmailAddress) && !string.IsNullOrWhiteSpace(gmailPassword))
        {
            services.AddSingleton<IEmailService>(_ =>
                new GmailEmailService(gmailAddress, gmailPassword, configuration["Email:SenderName"] ?? "ClinicAgent"));
        }
        else
        {
            // Sem senha de app o envio fica só no log (o código aparece lá em desenvolvimento).
            services.AddSingleton<IEmailService, LoggingEmailService>();
        }

        // Google Agenda quando configurado; senão a agenda externa fica vazia.
        var calendarOptions = configuration.GetSection(GoogleCalendarOptions.SectionName).Get<GoogleCalendarOptions>()
            ?? new GoogleCalendarOptions();

        services.AddSingleton(calendarOptions);

        // Botão "Conectar Google Agenda" (precisa de ClientId e ClientSecret).
        services.AddHttpClient<IGoogleCalendarAuthorization, GoogleCalendarAuthorization>(client =>
            client.Timeout = TimeSpan.FromSeconds(15));

        if (calendarOptions.IsConfigured)
        {
            services.AddSingleton<IGoogleAccessTokenProvider, GoogleAccessTokenProvider>();
            services.AddHttpClient<ICalendarService, GoogleCalendarService>(client =>
                client.Timeout = TimeSpan.FromSeconds(15));
        }
        else
        {
            services.AddScoped<ICalendarService, NullCalendarService>();
        }

        // IA (Ollama), ligada por padrão no appsettings.json. Configuração inválida impede a API de subir.
        AddAi(services, configuration);

        // Assistente: clínica atendida, telefone de demonstração e limites da conversa.
        services.AddSingleton(configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>()
            ?? new AssistantOptions());

        // Notifications (WhatsApp entra por último)
        services.AddScoped<IPatientNotificationService, LoggingPatientNotificationService>();

        // Rotinas automáticas (BackgroundJobs:Enabled=false desliga, ex.: nos testes).
        if (configuration.GetValue("BackgroundJobs:Enabled", true))
        {
            var interval = TimeSpan.FromSeconds(configuration.GetValue("BackgroundJobs:IntervalSeconds", 60));

            services.AddHostedService(sp => new ScheduledJobsWorker(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<ILogger<ScheduledJobsWorker>>(),
                interval));
        }

        return services;
    }

    // Usuários e senhas (Identity) e emissão de tokens. As JwtOptions são registradas pela API.
    private static void AddIdentity(IServiceCollection services)
    {
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // O nome de usuário é o e-mail; quem valida o formato é a regra de e-mail.
                options.User.AllowedUserNameCharacters = string.Empty;

                options.Password.RequiredLength = 10;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddErrorDescriber<PortugueseIdentityErrorDescriber>()
            .AddEntityFrameworkStores<AppDbContext>();

        services.AddScoped<IUserAccountService, UserAccountService>();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddSingleton<IRefreshTokenGenerator, RefreshTokenGenerator>();
        services.AddSingleton(sp => new SessionOptions
        {
            Lifetime = TimeSpan.FromDays(sp.GetRequiredService<JwtOptions>().RefreshTokenDays)
        });
    }

    // Registra o IChatClient. De cima para baixo: laço de ferramentas, parâmetros da configuração, tradução das
    // falhas e o cliente do provedor. Não guarda estado de conversa e é compartilhado (singleton). As ferramentas
    // de cada sessão vão em ChatOptions.Tools a cada chamada, nunca registradas aqui.
    private static void AddAi(IServiceCollection services, IConfiguration configuration)
    {
        var aiOptions = configuration.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();

        // Desligada: a API sobe sem Ollama e sem validar o resto da seção.
        if (!aiOptions.Enabled)
        {
            services.AddSingleton(new OllamaHealth(aiOptions));
            return;
        }

        aiOptions.Validate();

        services.AddSingleton(aiOptions);
        services.AddSingleton(_ => ChatClientFactory.CreateOllama(aiOptions));
        services.AddSingleton(sp => new OllamaHealth(aiOptions, sp.GetRequiredService<OllamaApiClient>()));

        services
            .AddChatClient(sp => sp.GetRequiredService<OllamaApiClient>())
            .UseFunctionInvocation(configure: client =>
            {
                client.MaximumIterationsPerRequest = aiOptions.MaxToolIterations;
                client.IncludeDetailedErrors = false;
                client.AllowConcurrentInvocation = false;
            })
            .ConfigureOptions(chat => ChatClientFactory.ApplyDefaults(chat, aiOptions))
            .Use((inner, sp) => new OllamaCallClient(
                inner, aiOptions.Model!, sp.GetRequiredService<ILogger<OllamaCallClient>>()));

        // O agente só existe com a IA ligada: assim a API sobe (e valida a injeção) sem IChatClient.
        services.AddScoped<HandleChatMessageUseCase>();
    }

    private static string RequireSetting(IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException(
                $"A configuração '{key}' não foi definida. Use dotnet user-secrets (veja o README).");
}
