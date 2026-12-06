
using ClinicAgent.Application;
using ClinicAgent.Infrastructure;
using ClinicAgent.Infrastructure.Persistence.Context;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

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
    });
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();
