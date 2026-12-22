using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

internal static class DbUpdateExceptionExtensions
{
    // SQL Server: 2601/2627. SQLite (testes): "UNIQUE constraint failed".
    public static bool IsUniqueViolation(this DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 } ||
        ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;
}
