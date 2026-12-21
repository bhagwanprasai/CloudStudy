using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace BuildingBlocks.Auth;

/// <summary>Constant-time comparison for the shared service-to-service secret.</summary>
public static class InternalTokenAuth
{
    public static bool Matches(string? expected, string? provided)
    {
        if (string.IsNullOrEmpty(expected)) return false;
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(provided ?? string.Empty);
        return providedBytes.Length == expectedBytes.Length
               && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    /// <summary>Reads Internal:Token from configuration, failing fast when unset.</summary>
    public static string Require(IConfiguration configuration)
        => configuration["Internal:Token"]
           ?? throw new InvalidOperationException(
               "Internal:Token is not configured. Set Internal__Token (see appsettings.json).");
}
