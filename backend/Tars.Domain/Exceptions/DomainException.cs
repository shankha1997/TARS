namespace Tars.Domain.Exceptions;

public class DomainException(string message, int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string message) : DomainException(message, 404);

public sealed class ConflictException(string message) : DomainException(message, 409);

public sealed class UnauthorizedApiKeyException(string message) : DomainException(message, 401);

/// <summary>A user-facing problem with an uploaded document (wrong type, not UTF-8, no text). Maps to HTTP 400.</summary>
public sealed class BrdReadException(string message) : DomainException(message, 400);
