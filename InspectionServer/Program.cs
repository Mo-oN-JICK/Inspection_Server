using System.Text.Json;
using System.Text.Json.Serialization;
using InspectionServer.Data;
using InspectionServer.Middleware;
using InspectionServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

if (args.Contains("--setup", StringComparer.OrdinalIgnoreCase))
{
    ServerSetup.Run(AppContext.BaseDirectory);
    return;
}

if (args.Contains("--check", StringComparer.OrdinalIgnoreCase))
{
    await ServerSetup.CheckAsync(AppContext.BaseDirectory);
    return;
}

if (args.Contains("--show-config", StringComparer.OrdinalIgnoreCase))
{
    ServerSetup.Show(AppContext.BaseDirectory);
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.WebHost.UseUrls(builder.Configuration["Server:Url"] ?? "http://0.0.0.0:18080");

builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddDbContext<InspectionDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("InspectionDb")));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Name = "X-API-Key",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Description = "Inspection Agent API key"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" } }] = []
    });
});

var app = builder.Build();

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new { status = "error", saved = false, message = "Unexpected server error." });
}));
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI();
app.UseMiddleware<ApiKeyMiddleware>();
app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method) && context.Request.Path.StartsWithSegments("/api/v1/reports"))
    {
        context.Request.EnableBuffering();
        using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
        context.Items["raw_payload"] = await reader.ReadToEndAsync();
        context.Request.Body.Position = 0;
    }

    await next();
});
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapControllers();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<InspectionDbContext>();
    await db.Database.MigrateAsync();
}

app.Run();
