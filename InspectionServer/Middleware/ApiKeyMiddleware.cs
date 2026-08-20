using System.Security.Cryptography;
using System.Text;

namespace InspectionServer.Middleware;

public sealed class ApiKeyMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/swagger") || context.Request.Path == "/healthz")
        {
            await next(context);
            return;
        }

        var expected = configuration["Security:ApiKey"];
        var supplied = context.Request.Headers["X-API-Key"].ToString();
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(supplied) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(supplied)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { status = "error", saved = false, message = "Invalid API key." });
            return;
        }

        await next(context);
    }
}
