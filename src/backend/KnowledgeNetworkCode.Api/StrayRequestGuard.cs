using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Api;

/// <summary>
/// Refuses a request that a web page other than the tool's own made a browser send.
/// </summary>
/// <remarks>
/// The request's host name is checked here rather than by <c>AllowedHosts</c>, which accepts any
/// name and cannot answer this rule. The CORS policy still decides what the tool's own page may do.
/// </remarks>
public sealed class StrayRequestGuard(
    RequestDelegate next,
    IConfiguration configuration,
    IOptionsMonitor<StartupOptions> startup,
    ILogger<StrayRequestGuard> logger)
{
    private const string Refusal = "This address answers only this computer's own page and programs.";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var host = request.Host.Value;
        var origin = request.Headers.Origin.ToString();
        var fetchSite = request.Headers["Sec-Fetch-Site"].ToString();

        var refused = WhyRefused(request.Scheme, host, origin, fetchSite, PageOrigins());

        if (refused is not null)
        {
            logger.LogWarning(
                "Refused {Method} {Path}: Host '{Host}', Origin '{Origin}', Sec-Fetch-Site '{FetchSite}'. {Reason}",
                request.Method,
                request.Path,
                host,
                origin,
                fetchSite,
                refused);

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(Refusal);
            return;
        }

        await next(context);
    }

    /// <summary>Why a request is refused, or <c>null</c> when it may pass.</summary>
    public static string? WhyRefused(
        string scheme,
        string? host,
        string? origin,
        string? fetchSite,
        IReadOnlyCollection<string> pageOrigins)
    {
        if (!IsThisComputer(host))
        {
            return $"The request was addressed to '{host}', not to this computer.";
        }

        // The origin is checked before Sec-Fetch-Site because a page at an address the tool knows
        // may call the backend directly, and a browser then marks that call same-site or cross-site.
        if (!string.IsNullOrEmpty(origin))
        {
            var asked = $"{scheme}://{host}";

            if (!IsSameAddress(origin, asked) && !pageOrigins.Any(page => IsSameAddress(origin, page)))
            {
                return $"The request came from a page at '{origin}', not from the tool's own page.";
            }

            return null;
        }

        if (!string.IsNullOrEmpty(fetchSite)
            && !string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(fetchSite, "none", StringComparison.OrdinalIgnoreCase))
        {
            return $"The request came from another page (Sec-Fetch-Site: {fetchSite}).";
        }

        return null;
    }

    private static bool IsThisComputer(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        string name;
        string port;

        if (host.StartsWith('['))
        {
            // An IPv6 address carries colons of its own, so its port is what follows the bracket.
            var close = host.LastIndexOf(']');

            if (close < 0)
            {
                return false;
            }

            name = host[..(close + 1)];
            var rest = host[(close + 1)..];

            if (rest.Length == 0)
            {
                port = "";
            }
            else if (rest.StartsWith(':') && rest.Length > 1)
            {
                port = rest[1..];
            }
            else
            {
                return false;
            }
        }
        else
        {
            var colon = host.IndexOf(':');

            name = colon < 0 ? host : host[..colon];
            port = colon < 0 ? "" : host[(colon + 1)..];

            if (colon >= 0 && port.Length == 0)
            {
                return false;
            }
        }

        if (port.Length > 0 && !port.All(char.IsAsciiDigit))
        {
            return false;
        }

        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || name.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || name.Equals("[::1]", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSameAddress(string left, string right) =>
        string.Equals(left.TrimEnd('/'), right.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>The addresses the tool's own page is served at, read afresh for each request.</summary>
    private IReadOnlyCollection<string> PageOrigins()
    {
        var configured = configuration.GetSection("Frontend:DevOrigins").Get<string[]>() ?? [];
        var origins = new List<string>();

        foreach (var entry in configured.Append(startup.CurrentValue.PageUrl))
        {
            if (Uri.TryCreate(entry, UriKind.Absolute, out var address)
                && address.Scheme is "http" or "https")
            {
                origins.Add(address.GetLeftPart(UriPartial.Authority));
            }
        }

        return origins;
    }
}
