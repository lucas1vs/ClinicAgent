using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.UseCases.Auth;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

namespace ClinicAgent.API.Security;

public static class ClinicPolicies
{
    // Qualquer pessoa da equipe da clínica (administrador ou recepcionista).
    public const string Staff = "Staff";

    public const string ClinicAdmin = "ClinicAdmin";
}

public static class SecurityConfiguration
{
    public static IServiceCollection AddClinicSecurity(
        this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        services.AddSingleton(provider => ReadJwtOptions(
            configuration, environment, provider.GetRequiredService<ILogger<JwtOptions>>()));

        services.AddHttpContextAccessor();
        services.AddSingleton<HttpClinicContext>();
        services.AddSingleton<ICurrentUser>(sp => sp.GetRequiredService<HttpClinicContext>());
        services.AddSingleton<IClinicScope>(sp => sp.GetRequiredService<HttpClinicContext>());

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<JwtOptions>(ConfigureBearer);

        var staff = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireClaim(ClinicClaims.ClinicId)
            .RequireRole(nameof(ClinicRole.ClinicAdmin), nameof(ClinicRole.Receptionist))
            .Build();

        services.AddAuthorizationBuilder()
            .AddPolicy(ClinicPolicies.Staff, staff)
            .AddPolicy(ClinicPolicies.ClinicAdmin, policy => policy
                .Combine(staff)
                .RequireRole(nameof(ClinicRole.ClinicAdmin)))
            .SetDefaultPolicy(staff)
            // Rota sem nenhuma anotação também exige login: esquecer o atributo não abre a rota.
            .SetFallbackPolicy(staff);

        return services;
    }

    private static JwtOptions ReadJwtOptions(
        IConfiguration configuration, IWebHostEnvironment environment, ILogger logger)
    {
        var options = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

        if (string.IsNullOrWhiteSpace(options.SigningKey) && environment.IsDevelopment())
        {
            options.UseEphemeralKey();
            logger.LogWarning(
                "Jwt:SigningKey não configurada: usando uma chave temporária. Os logins caem quando a API reinicia.");
        }

        options.Validate();
        return options;
    }

    private static void ConfigureBearer(JwtBearerOptions bearer, JwtOptions jwt)
    {
        // Mantém os nomes das claims como estão no token (sub, role...).
        bearer.MapInboundClaims = false;

        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.GetSecurityKey(),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClinicClaims.Name,
            RoleClaimType = ClinicClaims.Role
        };

        bearer.Events = new JwtBearerEvents { OnTokenValidated = ValidateSessionAsync };
    }

    // A assinatura está certa; falta saber se a sessão e a associação ainda valem.
    private static async Task ValidateSessionAsync(TokenValidatedContext context)
    {
        var principal = context.Principal!;

        var valid =
            Guid.TryParse(principal.FindFirst(ClinicClaims.UserId)?.Value, out var userId) &&
            Guid.TryParse(principal.FindFirst(ClinicClaims.ClinicId)?.Value, out var clinicId) &&
            Guid.TryParse(principal.FindFirst(ClinicClaims.SessionId)?.Value, out var sessionId) &&
            Enum.TryParse<ClinicRole>(principal.FindFirst(ClinicClaims.Role)?.Value, out var role) &&
            await context.HttpContext.RequestServices.GetRequiredService<ValidateSessionUseCase>()
                .ExecuteAsync(userId, clinicId, role, sessionId);

        if (!valid)
            context.Fail("Sessão encerrada ou sem acesso à clínica.");
    }

    // Botão "Authorize" do Swagger.
    public static IServiceCollection AddSwaggerWithBearer(this IServiceCollection services) =>
        services.AddSwaggerGen(options =>
        {
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Cole o accessToken devolvido por POST /api/auth/login."
            });

            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });
        });
}
