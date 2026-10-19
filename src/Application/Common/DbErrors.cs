using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Application.Common;

public static class DbErrors
{
    /// <summary>True when a save failed on a unique index (a concurrent duplicate).</summary>
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
