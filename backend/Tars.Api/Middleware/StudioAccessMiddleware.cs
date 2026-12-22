using System.Net;
using Microsoft.Extensions.Options;
using Tars.Api.Controllers;
using Tars.Application.Options;

namespace Tars.Api.Middleware;

/// <summary>
/// Studio routes have no login and can reveal keys, so only the machine running TARS may call them.
/// The public /api/v1 routes stay reachable: they check a project key or a signed link.
/// </summary>
public sealed class StudioAccessMiddleware(RequestDelegate next, IOptions<AppOptions> options)
{
    private static readonly string[] ProxyHeaders = ["X-Forwarded-For", "Forwarded", "X-Real-IP", "CF-Connecting-IP"];

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/v1") && !IsAllowed(context, options.Value))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiError("Studio routes answer only on the machine running TARS. Other apps should call /api/v1/projects/{code}/chat/stream."));
            return;
        }
        await next(context);
    }

    public static bool IsAllowed(HttpContext context, AppOptions app)
    {
        if (app.AllowRemoteStudio) return true;
        var ip = context.Connection.RemoteIpAddress;
        if (ip is null || !IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)) return false;
        // A proxy or tunnel on this machine also connects from loopback.
        if (ProxyHeaders.Any(context.Request.Headers.ContainsKey)) return false;
        // A foreign host name that resolves to 127.0.0.1 is a DNS-rebinding page, not the studio.
        var host = context.Request.Host.Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host.Trim('[', ']'), out var hostIp) && IPAddress.IsLoopback(hostIp));
    }
}
