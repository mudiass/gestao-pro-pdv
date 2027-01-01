using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using AppAuthenticationService = GestaoPro.Application.Services.AuthenticationService;

namespace GestaoPro.Api;

public static class AuthenticationEndpoints
{
    private const string SessionVersionClaim = "gestaopro:session_version";
    private const string StoreIdClaim = "gestaopro:store_id";
    private const string DisplayNameClaim = "gestaopro:display_name";

    public static void MapAuthenticationEndpoints(this WebApplication app, string? bootstrapKey)
    {
        var api = app.MapGroup("/api/v1/auth");

        api.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Results.Ok(new { requestToken = tokens.RequestToken });
        }).AllowAnonymous();

        api.MapGet("/bootstrap/status", (AppAuthenticationService authentication) =>
            Results.Ok(new { hasAccount = authentication.HasAccount }))
            .AllowAnonymous();

        api.MapPost("/bootstrap", async (
            BootstrapRequest request,
            HttpContext context,
            IAntiforgery antiforgery,
            AppAuthenticationService authentication) =>
        {
            var csrfProblem = await ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request?.Account is null)
            {
                return Results.Problem(
                    title: "Dados do cadastro inicial inválidos",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            if (!HasValidBootstrapKey(bootstrapKey, context.Request.Headers["X-Bootstrap-Key"].ToString()))
            {
                return Results.Problem(
                    title: "Bootstrap indisponível",
                    detail: "A chave de provisionamento não foi aceita ou não está configurada.",
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var result = authentication.RegisterInitial(request.Account);
            if (!result.Succeeded)
            {
                var isAlreadyConfigured = result.Message.Contains("já foi realizado", StringComparison.Ordinal);
                return Results.Problem(
                    title: result.IsInfrastructureFailure
                        ? "Falha ao acessar o armazenamento"
                        : isAlreadyConfigured
                        ? "Cadastro inicial já realizado"
                        : "Cadastro inicial inválido",
                    detail: result.Message,
                    statusCode: result.IsInfrastructureFailure
                        ? StatusCodes.Status503ServiceUnavailable
                        : isAlreadyConfigured
                            ? StatusCodes.Status409Conflict
                            : StatusCodes.Status400BadRequest);
            }

            return Results.Created("/api/v1/auth/me", new
            {
                result.Username,
                result.OwnerName,
                result.RecoveryCode,
                StoreId = result.Store?.Id
            });
        }).AllowAnonymous();

        api.MapPost("/password/reset", async (
            PasswordResetRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            AppAuthenticationService authentication) =>
        {
            var csrfProblem = await ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null ||
                string.IsNullOrWhiteSpace(request.Username) ||
                string.IsNullOrWhiteSpace(request.RecoveryCode) ||
                string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return Results.Problem(
                    title: "Dados de redefinição inválidos",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var result = authentication.ResetPassword(request);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: result.IsInfrastructureFailure
                        ? "Falha ao acessar a conta"
                        : "Não foi possível redefinir a senha",
                    detail: result.IsInfrastructureFailure
                        ? result.Message
                        : "Usuário ou chave de recuperação inválidos.",
                    statusCode: result.IsInfrastructureFailure
                        ? StatusCodes.Status503ServiceUnavailable
                        : StatusCodes.Status400BadRequest);
            }
            return Results.Ok(new { result.RecoveryCode });
        }).AllowAnonymous();

        api.MapPost("/login", async (
            LoginRequest request,
            HttpContext context,
            IAntiforgery antiforgery,
            AppAuthenticationService authentication) =>
        {
            var csrfProblem = await ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }

            var result = authentication.Login(request.Username, request.Password);
            if (!result.Succeeded || result.Store is null)
            {
                return Results.Problem(
                    title: "Falha na autenticação",
                    detail: result.Message,
                    statusCode: result.IsInfrastructureFailure
                        ? StatusCodes.Status503ServiceUnavailable
                        : StatusCodes.Status401Unauthorized);
            }

            var expiresAt = DateTimeOffset.UtcNow.AddHours(24);
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, result.UserId.ToString("D")),
                new Claim(ClaimTypes.Name, result.Username ?? string.Empty),
                new Claim(DisplayNameClaim, result.OwnerName ?? string.Empty),
                new Claim(ClaimTypes.Role, result.Role),
                new Claim(StoreIdClaim, result.Store.Id.ToString("D")),
                new Claim(SessionVersionClaim, result.SessionVersion.ToString("D"))
            };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                new AuthenticationProperties
                {
                    IsPersistent = true,
                    AllowRefresh = false,
                    ExpiresUtc = expiresAt
                });

            return Results.Ok(new
            {
                result.Username,
                result.OwnerName,
                result.Role,
                result.RecoveryCode,
                StoreId = result.Store.Id,
                StoreName = result.Store.StoreName,
                BusinessType = result.Store.BusinessType,
                Document = result.Store.Document,
                Phone = result.Store.Phone,
                Address = result.Store.Address,
                MaximumDiscountPercent = result.Store.MaximumDiscountPercent,
                SessionExpiresAtUtc = expiresAt
            });
        }).AllowAnonymous();

        api.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            UserId = user.FindFirstValue(ClaimTypes.NameIdentifier),
            Username = user.Identity?.Name,
            Name = user.FindFirstValue(DisplayNameClaim),
            Role = user.FindFirstValue(ClaimTypes.Role),
            StoreId = user.FindFirstValue(StoreIdClaim)
        })).RequireAuthorization();

        api.MapPost("/logout", async (
            HttpContext context,
            IAntiforgery antiforgery,
            GestaoPro.Application.Abstractions.IAccountStore accountStore) =>
        {
            var csrfProblem = await ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }

            accountStore.RevokeSessions(userId);
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();

        api.MapGet("/users", (ClaimsPrincipal user, AppAuthenticationService authentication) =>
        {
            if (!TryGetStoreId(user, out var storeId))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            return Results.Ok(authentication.GetUsers(user.FindFirstValue(ClaimTypes.Role)!, storeId));
        }).RequireAuthorization("Administrators");

        api.MapPost("/users", async (
            CreateUserRequest request,
            ClaimsPrincipal user,
            HttpContext context,
            IAntiforgery antiforgery,
            AppAuthenticationService authentication) =>
        {
            var csrfProblem = await ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (!TryGetStoreId(user, out var storeId))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }

            var result = authentication.CreateUser(
                user.FindFirstValue(ClaimTypes.Role)!,
                storeId,
                request.Name,
                request.Username,
                request.Password,
                request.Role);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Não foi possível cadastrar usuário",
                    detail: result.Message,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return Results.Created("/api/v1/auth/users", new
            {
                result.UserId,
                result.OwnerName,
                result.Username,
                result.Role,
                result.RecoveryCode
            });
        }).RequireAuthorization("Administrators");

        api.MapPatch("/users/{userId:guid}/active", async (
            Guid userId,
            SetUserActiveRequest request,
            ClaimsPrincipal user,
            HttpContext context,
            IAntiforgery antiforgery,
            AppAuthenticationService authentication) =>
        {
            var csrfProblem = await ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (!TryGetStoreId(user, out var storeId))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }

            var result = authentication.SetUserActive(
                user.FindFirstValue(ClaimTypes.Role)!,
                storeId,
                userId,
                request.IsActive);
            return result.Succeeded
                ? Results.NoContent()
                : Results.Problem(
                    title: "Não foi possível atualizar usuário",
                    detail: result.Message,
                    statusCode: StatusCodes.Status400BadRequest);
        }).RequireAuthorization("Administrators");
    }

    public static bool TryGetStoreId(ClaimsPrincipal user, out Guid storeId) =>
        Guid.TryParse(user.FindFirstValue(StoreIdClaim), out storeId);

    internal static async Task<IResult?> ValidateCsrfAsync(HttpContext context, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return null;
        }
        catch (AntiforgeryValidationException)
        {
            return Results.Problem(
                title: "Validação antifalsificação falhou",
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static bool HasValidBootstrapKey(string? configuredKey, string providedKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey) || string.IsNullOrWhiteSpace(providedKey))
        {
            return false;
        }
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configuredKey));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedKey));
        return CryptographicOperations.FixedTimeEquals(configuredHash, providedHash);
    }

    public sealed record BootstrapRequest(RegistrationRequest? Account);
    public sealed record LoginRequest(string Username, string Password);
    public sealed record CreateUserRequest(string Name, string Username, string Password, string Role);
    public sealed record SetUserActiveRequest(bool IsActive);
}
