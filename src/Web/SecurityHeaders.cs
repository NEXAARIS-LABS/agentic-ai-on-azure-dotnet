using AgenticAi.Identity;

namespace AgenticAi.Web;

/// <summary>
/// The headers every response carries. The Content Security Policy lets the page load only its own script, styles and
/// images: there are no external fonts, scripts, styles or images, and no inline script or style. The page may connect
/// only to itself, for Blazor's connection. A form may post only to the app, and with Entra ID also to the sign-in
/// service, which signing out goes on to. No other site may frame the page.
/// </summary>
internal static class SecurityHeaders
{
    public static string ContentSecurityPolicy(AuthOptions auth)
    {
        var formTargets = auth.Mode is AuthMode.Development ? "'self'" : $"'self' {new Uri(auth.Instance).GetLeftPart(UriPartial.Authority)}";
        return string.Join("; ",
            "default-src 'none'",
            "script-src 'self'",
            "style-src 'self'",
            "img-src 'self' data:",
            "connect-src 'self'",
            "base-uri 'self'",
            $"form-action {formTargets}",
            "frame-ancestors 'none'");
    }

    public static void UseSecurityHeaders(this WebApplication app, AuthOptions auth)
    {
        var policy = ContentSecurityPolicy(auth);
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.ContentSecurityPolicy = policy;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "same-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                return Task.CompletedTask;
            });
            await next(context);
        });
    }
}
