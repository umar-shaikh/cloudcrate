using System.Security.Claims;
using CloudCrate.Api.Contracts;
using CloudCrate.Application.Options;
using CloudCrate.Application.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CloudCrate.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IOptions<AuthOptions> authOptions) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Key))
        {
            return ApiProblems.BadRequest("An operator key is required.", "invalid_key");
        }

        var options = authOptions.Value;
        if (!OperatorKeyHasher.Verify(request.Key, options.OperatorKeyHash))
        {
            return ApiProblems.Unauthorized("Invalid operator key.", "invalid_credentials");
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, "operator"),
            new Claim(ClaimTypes.Role, "operator")
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = false,
                ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, options.SessionMinutes))
            });

        return Ok(new AuthStatusResponse(true, "operator"));
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public ActionResult<AuthStatusResponse> Me()
    {
        return Ok(new AuthStatusResponse(true, User.Identity?.Name ?? "operator"));
    }
}
