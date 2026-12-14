using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Tars.Application.Interfaces.Services;

namespace Tars.Infrastructure.Security;

public sealed class ProjectKeyService(IDataProtectionProvider dataProtection) : IProjectKeyService
{
    private const string Prefix = "tars_pk_";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("SupportAgent.ProjectApiKey.v1");

    public (string PlainKey, string KeyHash, string KeyPrefix, string KeyEnc) GenerateKey()
    {
        var raw = RandomNumberGenerator.GetBytes(24);
        var token = Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var plain = $"{Prefix}{token}";
        var hash = Hash(plain);
        var displayPrefix = plain.Length > 15 ? plain[..15] + "…" : plain;
        var enc = _protector.Protect(plain);
        return (plain, hash, displayPrefix, enc);
    }

    public string? TryDecrypt(string? encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted)) return null;
        try { return _protector.Unprotect(encrypted); }
        catch { return null; }
    }

    public bool Verify(string candidateKey, string storedHash) => VerifyHash(candidateKey, storedHash);

    public static string Hash(string plainKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plainKey.Trim()))).ToLowerInvariant();

    public static bool VerifyHash(string candidateKey, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(candidateKey) || string.IsNullOrWhiteSpace(storedHash)) return false;
        var candidateHash = Hash(candidateKey);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(candidateHash),
            Encoding.UTF8.GetBytes(storedHash));
    }
}
