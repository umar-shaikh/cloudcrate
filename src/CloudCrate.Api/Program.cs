using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using CloudCrate.Api;
using CloudCrate.Api.Endpoints;
using CloudCrate.Application.Options;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCloudCrateInfrastructure(builder.Configuration);
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var authOptions = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
if (string.IsNullOrWhiteSpace(authOptions.OperatorKeyHash))
{
    throw new InvalidOperationException(
        "CloudCrate:Auth:OperatorKeyHash must be configured. Generate one with scripts/hash-operator-key.sh.");
}

var loginPermitLimit = Math.Max(1, authOptions.LoginPermitLimit);
var loginWindow = TimeSpan.FromSeconds(Math.Max(1, authOptions.LoginWindowSeconds));
var sessionMinutes = Math.Max(1, authOptions.SessionMinutes);
var cookieSecurePolicy = authOptions.CookieSecurePolicy.Trim().ToLowerInvariant() switch
{
    "sameasrequest" => CookieSecurePolicy.SameAsRequest,
    "always" => CookieSecurePolicy.Always,
    "none" => CookieSecurePolicy.None,
    _ => throw new InvalidOperationException(
        "CloudCrate:Auth:CookieSecurePolicy must be SameAsRequest, Always or None.")
};

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = authOptions.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = cookieSecurePolicy;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(sessionMinutes);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context => AuthProblemWriter.WriteAsync(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            "Unauthorized",
            "Authentication is required.",
            "unauthorized");
        options.Events.OnRedirectToAccessDenied = context => AuthProblemWriter.WriteAsync(
            context.HttpContext,
            StatusCodes.Status403Forbidden,
            "Forbidden",
            "You are not allowed to perform this action.",
            "forbidden");
    });
builder.Services.AddAuthorization();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = loginPermitLimit,
            Window = loginWindow,
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many requests",
            Detail = "Too many login attempts. Try again later."
        };
        problem.Extensions["code"] = "rate_limited";

        await context.HttpContext.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    };
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
    var seeder = scope.ServiceProvider.GetRequiredService<CatalogSeeder>();
    await db.InitializeAsync(seeder);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthEndpoints();
app.MapControllers();

app.Run();

public partial class Program
{
}
