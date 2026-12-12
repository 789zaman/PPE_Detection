namespace Ppe.Api.Security;

/// <summary>
/// VAPT N-1: baseline security headers on every API response.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task Invoke(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var h = context.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            h["Cross-Origin-Resource-Policy"] = "cross-origin";
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            h["Cache-Control"] = h.CacheControl.Count == 0 ? "no-store" : h.CacheControl;
            h.Remove("Server");
            h.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        return next(context);
    }
}

/// <summary>
/// VAPT F-4: the machine-to-machine routes under /internal are served only on a separate
/// listener port (Internal:Port) that is never published to the host. The public port
/// answers 404 for them, so only containers on the internal network can reach them.
/// </summary>
public sealed class InternalPortMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private readonly int? _port = int.TryParse(configuration["Internal:Port"], out var p) ? p : null;

    public Task Invoke(HttpContext context)
    {
        if (_port is { } port)
        {
            var isInternalPath = context.Request.Path.StartsWithSegments("/internal");
            var onInternalPort = context.Connection.LocalPort == port;
            if (isInternalPath != onInternalPort && !IsHealth(context.Request.Path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }
        }

        return next(context);
    }

    private static bool IsHealth(PathString path) => path.StartsWithSegments("/health");
}
