using System.Net;
using System.Runtime.InteropServices;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/healthz", () => Results.Text("ok", "text/plain"));
app.MapGet("/readyz", () => Results.Text("ok", "text/plain"));

app.MapGet("/api/info", () =>
{
    return Results.Json(new
    {
        application = GetSetting("APPLICATION_NAME", "CloudCrate Sample Application"),
        version = GetSetting("APPLICATION_VERSION", "unknown"),
        imageVersion = GetSetting("APP_VERSION", "dev"),
        environment = GetSetting("ENVIRONMENT_NAME", "local"),
        environmentId = GetSetting("ENVIRONMENT_ID", "local"),
        managed = GetSetting("CLOUDCRATE_MANAGED", "false"),
        hostname = Environment.MachineName,
        framework = RuntimeInformation.FrameworkDescription
    });
});

app.MapGet("/", () =>
{
    var application = WebUtility.HtmlEncode(GetSetting("APPLICATION_NAME", "CloudCrate Sample Application"));
    var version = WebUtility.HtmlEncode(GetSetting("APPLICATION_VERSION", "unknown"));
    var imageVersion = WebUtility.HtmlEncode(GetSetting("APP_VERSION", "dev"));
    var environment = WebUtility.HtmlEncode(GetSetting("ENVIRONMENT_NAME", "local"));
    var environmentId = WebUtility.HtmlEncode(GetSetting("ENVIRONMENT_ID", "local"));
    var hostname = WebUtility.HtmlEncode(Environment.MachineName);

    var html = $$"""
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>{{application}} {{version}}</title>
          <style>
            :root { color-scheme: light dark; font-family: system-ui, sans-serif; }
            body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: #0f172a; color: #e2e8f0; }
            main { width: min(42rem, calc(100% - 3rem)); padding: 2.5rem; border: 1px solid #334155; border-radius: 1rem; background: #111c33; }
            h1 { margin-top: 0; font-size: 1.8rem; }
            p { color: #94a3b8; line-height: 1.6; }
            dl { display: grid; grid-template-columns: max-content 1fr; gap: 0.75rem 1.5rem; margin: 1.5rem 0 0; }
            dt { color: #7dd3fc; font-weight: 600; }
            dd { margin: 0; overflow-wrap: anywhere; }
            a { color: #7dd3fc; }
          </style>
        </head>
        <body>
          <main>
            <h1>{{application}} <span>{{version}}</span></h1>
            <p>A containerized reference workload deployed and managed by CloudCrate. It exposes health, readiness and environment information endpoints.</p>
            <dl>
              <dt>Application version</dt><dd>{{version}}</dd>
              <dt>Image version</dt><dd>{{imageVersion}}</dd>
              <dt>Environment</dt><dd>{{environment}}</dd>
              <dt>Environment ID</dt><dd>{{environmentId}}</dd>
              <dt>Pod</dt><dd>{{hostname}}</dd>
              <dt>Endpoints</dt><dd><a href="/healthz">/healthz</a>, <a href="/readyz">/readyz</a>, <a href="/api/info">/api/info</a></dd>
            </dl>
          </main>
        </body>
        </html>
        """;

    return Results.Content(html, "text/html; charset=utf-8");
});

app.Run();

static string GetSetting(string name, string fallback)
{
    var value = Environment.GetEnvironmentVariable(name);
    return string.IsNullOrWhiteSpace(value) ? fallback : value;
}
