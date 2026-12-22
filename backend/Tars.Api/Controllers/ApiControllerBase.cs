using Microsoft.AspNetCore.Mvc;

namespace Tars.Api.Controllers;

public sealed record ApiError(string Error);

[ApiController]
[Produces("application/json")]
[ApiExplorerSettings(IgnoreApi = true)] // Swagger shows only the public streaming endpoint, which opts back in
public abstract class ApiControllerBase : ControllerBase
{
    protected ObjectResult Fail(int status, string message) => StatusCode(status, new ApiError(message));
    protected ObjectResult BadRequestError(string message) => Fail(StatusCodes.Status400BadRequest, message);
    protected ObjectResult NotFoundError(string message) => Fail(StatusCodes.Status404NotFound, message);
    protected ObjectResult ConflictError(string message) => Fail(StatusCodes.Status409Conflict, message);

    protected static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
