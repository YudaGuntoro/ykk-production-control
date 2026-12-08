using System.Security.Cryptography;
using System.Text;
using ProductionControl.Domain.Auth;

namespace ProductionControl.Persistence.Services.AuthService;

public static class AuthTokenVersion
{
    public static string Create(AppUser user, string signingKey) => Convert.ToBase64String(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(signingKey), Encoding.UTF8.GetBytes($"{user.PasswordHash}:{user.PasswordSalt}")));

    public static bool Matches(AppUser user, string signingKey, string? version)
    {
        if (version is null) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Create(user, signingKey)), Encoding.UTF8.GetBytes(version));
    }
}
