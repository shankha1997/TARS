namespace Tars.Application.Interfaces.Services;

public interface IProjectKeyService
{
    (string PlainKey, string KeyHash, string KeyPrefix, string KeyEnc) GenerateKey();
    string? TryDecrypt(string? encrypted);
    bool Verify(string candidateKey, string storedHash);
}
