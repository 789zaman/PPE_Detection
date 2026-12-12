using System.Security.Cryptography;
using System.Text;

namespace Ppe.Api.Security;

/// <summary>
/// Startup validation for secrets (VAPT F-3 / F-4). Secrets have no source-code fallback:
/// the service refuses to start when one is missing, too short, or a value that was
/// ever committed to the repository.
/// </summary>
public static class SecretPolicy
{
    public const int MinLength = 32;

    // Values that shipped in .env.example / appsettings.json before the VAPT fix.
    // Anyone with the repository knows them, so they are never accepted.
    private static readonly string[] Compromised =
    [
        "dev-only-change-me-please-use-32-chars!",
        "dev-internal-token",
        "ppe_dev_password",
        "change-me",
        "changeme"
    ];

    public static string Require(IConfiguration configuration, string key, string envName)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException(
                $"{key} is not configured. Set {envName} (see .env.example or run scripts/gen-secrets.sh).");
        if (value.Length < MinLength)
            throw new InvalidOperationException($"{key} must be at least {MinLength} characters.");
        if (Compromised.Any(bad => value.Contains(bad, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(
                $"{key} uses a value that was committed to the repository. Generate a new secret (scripts/gen-secrets.sh).");
        return value;
    }

    /// <summary>Constant-time comparison so the secret cannot be recovered by timing.</summary>
    public static bool FixedTimeEquals(string? presented, string? expected)
    {
        if (string.IsNullOrEmpty(presented) || string.IsNullOrEmpty(expected))
            return false;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
