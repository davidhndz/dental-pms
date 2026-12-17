using System.Security.Cryptography;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Shared;

internal static class RequestIdentity
{
    public static string Fingerprint<T>(T payload) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));

    public static Task LockAsync(PmsDbContext database, string scope, Guid id, CancellationToken cancellationToken)
    {
        var key = $"{scope}:{id:D}";
        return database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    public static IResult Mismatch(HttpContext context) =>
        ApiProblem.Result(context, 409, "That request ID was already used for a different submission.", "REQUEST_MISMATCH");
}
