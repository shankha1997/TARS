using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tars.Api.Models;

namespace Tars.Api.Services;

/// Signs reporter confirmation links (ticketCode + outcome) with HMAC-SHA256.
public sealed class HmacTokenService(IOptions<AppOptions> app)
{
    private readonly AppOptions _app = app.Value;

    public string Sign(string ticketCode, string outcome)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(_app.HmacSecret));
        var payload = $"{ticketCode.ToUpperInvariant()}|{outcome.ToLowerInvariant()}";
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    public bool Verify(string ticketCode, string outcome, string? signature) =>
        !string.IsNullOrWhiteSpace(signature) &&
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Sign(ticketCode, outcome)),
            Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));

    public string UserConfirmLink(string ticketCode, string outcome) =>
        $"{_app.Api}/api/tickets/{ticketCode}/user-confirm?outcome={outcome}&sig={Sign(ticketCode, outcome)}";

    public string DevVerifyLink(string ticketCode) => $"{_app.Frontend}/dev-verify/{ticketCode}";
    public string TrackingLink(string ticketCode) => $"{_app.Frontend}/tickets/{ticketCode}";
}
