using Tars.Domain.Enums;

namespace Tars.Application.Interfaces.Services;

public static class DocumentLinkDefaults
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ImageLifetime = TimeSpan.FromMinutes(30);
}

public sealed record DocumentLink(int ProjectId, int ModuleId, string FileName, DateTimeOffset ExpiresAt);

public sealed record DocumentImageLink(int ProjectId, int ModuleId, int ImageId, DateTimeOffset ExpiresAt);

public interface IDocumentLinkService
{
    string CreateToken(int projectId, int moduleId, string fileName, DateTimeOffset expiresAt);
    string CreateUrl(int projectId, int moduleId, string fileName, DateTimeOffset expiresAt);
    TokenCheckStatus Verify(string? token, DateTimeOffset now, out DocumentLink? link);
    string CreateImageToken(int projectId, int moduleId, int imageId, DateTimeOffset? expiresAt = null);
    string CreateImageUrl(int projectId, int moduleId, int imageId, DateTimeOffset? expiresAt = null);
    TokenCheckStatus VerifyImageToken(string? token, out DocumentImageLink? link);
    TokenCheckStatus VerifyImageToken(string? token, DateTimeOffset now, out DocumentImageLink? link);
}
