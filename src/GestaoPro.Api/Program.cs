using GestaoPro.Api;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Infrastructure.Persistence;
using AppAuthenticationService = GestaoPro.Application.Services.AuthenticationService;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "__Host-GestaoPro.Csrf";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

var connectionString = builder.Configuration.GetConnectionString("GestaoPro");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure a connection string 'GestaoPro' antes de iniciar a API.");
}

var bootstrapKey = builder.Configuration["Authentication:BootstrapKey"];
if (!string.IsNullOrEmpty(bootstrapKey) && Encoding.UTF8.GetByteCount(bootstrapKey) < 32)
{
    throw new InvalidOperationException("Authentication:BootstrapKey deve ter pelo menos 32 bytes.");
}

builder.Services.AddSingleton<IAccountStore>(new PostgresAccountStore(connectionString));
builder.Services.AddSingleton<IStoreDataStore>(new PostgresStoreDataStore(connectionString));
builder.Services.AddSingleton<AppAuthenticationService>();
builder.Services.AddSingleton<DashboardService>();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "__Host-GestaoPro.Session";
        options.Cookie.Path = "/";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(24);
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            var accountStore = context.HttpContext.RequestServices.GetRequiredService<IAccountStore>();
            var userIdText = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var sessionVersionText = context.Principal?.FindFirst("gestaopro:session_version")?.Value;
            if (!Guid.TryParse(userIdText, out var userId) ||
                !Guid.TryParse(sessionVersionText, out var sessionVersion) ||
                !accountStore.IsSessionCurrent(userId, sessionVersion))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Administrators", policy => policy.RequireRole("Administrador"));
});

var app = builder.Build();

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Correlation-ID"] = Guid.NewGuid().ToString("N");
    await next();
});
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok", application = "GestaoPro" }));
app.MapAuthenticationEndpoints(bootstrapKey);
app.MapStoreDataEndpoints();

app.Run();

public partial class Program { }
