using Microsoft.AspNetCore.Mvc;

namespace CloudCrate.Api;

internal static class ApiProblems
{
    public static ObjectResult Create(int statusCode, string title, string detail, string code)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail
        };
        problem.Extensions["code"] = code;

        return new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }

    public static ObjectResult BadRequest(string detail, string code = "invalid_request") =>
        Create(StatusCodes.Status400BadRequest, "Invalid request", detail, code);

    public static ObjectResult NotFound(string detail, string code = "not_found") =>
        Create(StatusCodes.Status404NotFound, "Not found", detail, code);

    public static ObjectResult Conflict(string detail, string code = "conflict") =>
        Create(StatusCodes.Status409Conflict, "Conflict", detail, code);

    public static ObjectResult Unauthorized(string detail, string code = "unauthorized") =>
        Create(StatusCodes.Status401Unauthorized, "Unauthorized", detail, code);
}

internal static class AuthProblemWriter
{
    public static async Task WriteAsync(
        HttpContext context,
        int statusCode,
        string title,
        string detail,
        string code)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail
        };
        problem.Extensions["code"] = code;

        await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
    }
}
