using Microsoft.AspNetCore.HttpOverrides;
using Pasal.Application;

namespace Pasal.Api.Hosting;

/// <summary>What the API needs to serve the whole site on the internet, not only answer a local dev server.</summary>
internal static class WebHosting
{
    private static readonly PathString[] DataPaths = ["/api", "/hubs", "/webhooks"];

    // Angular adds component styles as <style> elements, which is why inline styles are allowed.
    private const string ContentPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; "
        + "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>
    /// Behind a host's proxy every request seems to come from the proxy. Only turn this on when there is exactly one:
    /// callers can write this header too, so only the last address, which the proxy adds itself, can be trusted.
    /// </summary>
    public static void UseProxyHeaders(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Proxy:TrustForwardedHeaders"))
        {
            var options = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
                ForwardLimit = 1,
            };
            // The proxy's own address isn't known in advance.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            app.UseForwardedHeaders(options);
        }
    }

    /// <summary>Serves the Angular app when it's part of the image. Needs no database, so it works during a cold start.</summary>
    public static void UseSite(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = ContentPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";

            // Pages such as /inbox/123 only exist in the browser.
            var path = context.Request.Path;
            if (HttpMethods.IsGet(context.Request.Method) && context.GetEndpoint() is null
                && !Array.Exists(DataPaths, p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)) && !Path.HasExtension(path))
            {
                context.Request.Path = "/index.html";
            }

            return next(context);
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            // File names change with their content, except the page that names them.
            OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
                context.File.Name is "index.html" or "favicon.ico" ? "no-cache" : "public, max-age=31536000, immutable",
        });
    }

    /// <summary>Holds requests for data until the database is ready, instead of failing them.</summary>
    public static void UseStartupGate(this WebApplication app)
    {
        var gate = app.Services.GetRequiredService<StartupGate>();
        app.Use(async (context, next) =>
        {
            if (!gate.Opened.IsCompleted && Array.Exists(DataPaths, p => context.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
            {
                await gate.Opened.WaitAsync(context.RequestAborted);
            }

            await next(context);
        });
    }
}
