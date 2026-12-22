using ClinicAgent.Application.UseCases.ClinicUsers;
using ClinicAgent.Infrastructure.Persistence.Context;

namespace ClinicAgent.API.Infrastructure;

// Cria o primeiro administrador ao subir, se a seção Bootstrap estiver preenchida (veja o README).
public static class AdminBootstrapper
{
    public static async Task RunAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var options = configuration.GetSection(BootstrapOptions.SectionName).Get<BootstrapOptions>();

        if (options is null || !options.IsConfigured)
            return;

        using var scope = services.CreateSystemScope();
        var result = await scope.ServiceProvider.GetRequiredService<BootstrapAdminUseCase>().ExecuteAsync(options);

        if (result.AdminCreated)
            logger.LogWarning(
                "Primeiro administrador criado para a clínica {ClinicId}. Remova a seção Bootstrap da configuração e troque a senha.",
                result.ClinicId);
        else
            logger.LogWarning(
                "A clínica {ClinicId} já tem administrador; nada foi alterado. Remova a seção Bootstrap da configuração.",
                result.ClinicId);
    }
}
