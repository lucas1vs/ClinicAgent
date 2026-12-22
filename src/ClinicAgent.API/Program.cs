using ClinicAgent.API.Infrastructure;
using ClinicAgent.API.Security;
using ClinicAgent.Application;
using ClinicAgent.Infrastructure;
using ClinicAgent.Infrastructure.Identity;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Infrastructure.Services.Ai;

var builder = WebApplication.CreateBuilder(args);

// Em todo ambiente, não só em Development: um registro de serviço que falta (ex.: o da clínica ativa)
// impede a API de subir, em vez de aparecer no meio de uma requisição.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateOnBuild = true;
    options.ValidateScopes = true;
});

builder.Services.AddControllers(options => options.Filters.Add<ClinicRouteFilter>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerWithBearer();

// Login (JWT), papéis e clínica ativa. Toda rota exige login, exceto as marcadas com [AllowAnonymous].
builder.Services.AddClinicSecurity(builder.Configuration, builder.Environment);

// Erros de regra de negócio viram respostas HTTP (400, 404, 409)
builder.Services.AddExceptionHandler<ExceptionHandler>();
builder.Services.AddProblemDetails();

// Assina o "state" do login do Google (Conectar Google Agenda).
builder.Services.AddDataProtection();
builder.Services.AddSingleton<GoogleCalendarConnectState>();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

// Sem chave JWT válida a API não sobe.
app.Services.GetRequiredService<JwtOptions>();

// No Docker o banco é criado/atualizado ao subir (Database:ApplyMigrationsOnStartup=true).
if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
    await DatabaseMigrator.MigrateAsync(app.Services, app.Logger);

// Primeiro administrador, só se a seção Bootstrap estiver preenchida.
await AdminBootstrapper.RunAsync(app.Services, app.Configuration, app.Logger);

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();

    app.MapGet("/health/database", async (AppDbContext context) =>
    {
        var canConnect = await context.Database.CanConnectAsync();

        if (canConnect)
        {
            return Results.Ok(new
            {
                Status = "Connected",
                Database = "ClinicAgentDb"
            });
        }

        return Results.Problem(
            title: "Database unavailable",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }).AllowAnonymous();

    // O Ollama responde? O modelo configurado está instalado?
    app.MapGet("/health/ai", async (OllamaHealth health, CancellationToken cancellationToken) =>
    {
        var status = await health.CheckAsync(cancellationToken);
        return Results.Json(new { Status = status.ToString(), health.Model },
            statusCode: status == AiHealthStatus.Ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
    }).AllowAnonymous();
}

// No container a API roda só em HTTP; fora dele mantém o redirecionamento para HTTPS.
if (!app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
    app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

// Exposto para os testes de integração da API.
public partial class Program;
