using GestaoPro.Api;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Infrastructure.Persistence;
using AppAuthenticationService = GestaoPro.Application.Services.AuthenticationService;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using System.Text;
using System.Diagnostics;
using Microsoft.AspNetCore.Antiforgery;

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
    var correlationId = context.Request.Headers["X-Correlation-ID"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(correlationId))
    {
        correlationId = Guid.NewGuid().ToString("N");
    }
    context.TraceIdentifier = correlationId;
    context.Response.Headers["X-Correlation-ID"] = correlationId;
    await next();
});
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", (IAccountStore accountStore) =>
{
    try
    {
        _ = accountStore.LoadAll();
        return Results.Ok(new
        {
            status = "ok",
            application = "GestaoPro",
            database = "ready"
        });
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Health check failed");
        return Results.Json(
            new
            {
                status = "unhealthy",
                application = "GestaoPro",
                database = "unavailable"
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();
app.MapAuthenticationEndpoints(bootstrapKey);
app.MapStoreDataEndpoints();

var operations = app.MapGroup("/api/v1/administration").RequireAuthorization("Administrators");
operations.MapPost("/backup", async (HttpContext context, IAntiforgery antiforgery) =>
{
    var csrfProblem = await GestaoPro.Api.AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
    if (csrfProblem is not null)
    {
        return csrfProblem;
    }
    var backupPath = Path.Combine(
        Path.GetTempPath(),
        $"gestaopro-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.dump");
    var pgBin = Environment.GetEnvironmentVariable("GESTAOPRO_PG_BIN_DIR");
    var pgDump = string.IsNullOrWhiteSpace(pgBin)
        ? "pg_dump"
        : Path.Combine(pgBin, "pg_dump.exe");
    var result = await RunPostgresToolAsync(pgDump, $"--format=custom --dbname=\"{connectionString}\" --file=\"{backupPath}\"");
    if (!result.Succeeded)
    {
        if (File.Exists(backupPath))
        {
            File.Delete(backupPath);
        }
        return Results.Problem(
            title: "Não foi possível criar o backup",
            detail: result.Message,
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    var bytes = await File.ReadAllBytesAsync(backupPath);
    File.Delete(backupPath);
    return Results.File(bytes, "application/octet-stream", Path.GetFileName(backupPath));
});

operations.MapPost("/restore", async (
    HttpContext context,
    IAntiforgery antiforgery,
    IFormFile backup) =>
{
    var csrfProblem = await GestaoPro.Api.AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
    if (csrfProblem is not null)
    {
        return csrfProblem;
    }
    if (backup.Length <= 0)
    {
        return Results.Problem(
            title: "Arquivo de backup inválido",
            statusCode: StatusCodes.Status400BadRequest);
    }
    var pgBin = Environment.GetEnvironmentVariable("GESTAOPRO_PG_BIN_DIR");
    var pgDump = string.IsNullOrWhiteSpace(pgBin)
        ? "pg_dump"
        : Path.Combine(pgBin, "pg_dump.exe");
    var pgRestore = string.IsNullOrWhiteSpace(pgBin)
        ? "pg_restore"
        : Path.Combine(pgBin, "pg_restore.exe");
    var recoveryPath = Path.Combine(
        Path.GetTempPath(),
        $"gestaopro-pre-restauracao-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.dump");
    var recovery = await RunPostgresToolAsync(
        pgDump,
        $"--format=custom --dbname=\"{connectionString}\" --file=\"{recoveryPath}\"");
    if (!recovery.Succeeded)
    {
        return Results.Problem(
            title: "Não foi possível criar a cópia de segurança anterior",
            detail: recovery.Message,
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    var uploadedPath = Path.Combine(
        Path.GetTempPath(),
        $"gestaopro-restaurar-{Guid.NewGuid():N}.dump");
    await using (var stream = File.Create(uploadedPath))
    {
        await backup.CopyToAsync(stream);
    }
    var restore = await RunPostgresToolAsync(
        pgRestore,
        $"--clean --if-exists --no-owner --dbname=\"{connectionString}\" \"{uploadedPath}\"");
    File.Delete(uploadedPath);
    if (!restore.Succeeded)
    {
        return Results.Problem(
            title: "Falha na restauração",
            detail: restore.Message,
            statusCode: StatusCodes.Status500InternalServerError);
    }
    return Results.Ok(new
    {
        restored = true,
        recoveryBackup = recoveryPath
    });
});

app.Run();

static async Task<(bool Succeeded, string Message)> RunPostgresToolAsync(string executable, string arguments)
{
    try
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.Start();
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0
            ? (true, stdout)
            : (false, string.IsNullOrWhiteSpace(stderr) ? "O utilitário PostgreSQL terminou com erro." : stderr);
    }
    catch (Exception exception) when (
        exception is System.ComponentModel.Win32Exception or
        FileNotFoundException or
        UnauthorizedAccessException)
    {
        return (false, $"Utilitário PostgreSQL não disponível: {exception.Message}");
    }
}

public partial class Program { }
