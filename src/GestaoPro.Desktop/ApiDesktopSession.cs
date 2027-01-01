using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.IO;
using System.Text.Json;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;

namespace GestaoPro.Desktop;

public sealed class ApiDesktopSession
{
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public ApiDesktopSession(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException("A URL da API é inválida.", nameof(baseUrl));
        }
        var handler = new HttpClientHandler
        {
            UseCookies = true,
            CookieContainer = new CookieContainer()
        };
        _http = new HttpClient(handler) { BaseAddress = uri };
    }

    public HttpClient Http => _http;

    public (bool Succeeded, bool HasAccount, string Message) GetBootstrapStatus()
    {
        try
        {
            var response = _http.GetAsync("/api/v1/auth/bootstrap/status").GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return (false, true, AuthenticationResultFailure(response, body).Message);
            }
            var result = JsonSerializer.Deserialize<BootstrapStatusResponse>(body, _json)
                ?? throw new InvalidOperationException("Resposta de status de cadastro inválida.");
            return (true, result.HasAccount, string.Empty);
        }
        catch (HttpRequestException exception)
        {
            return (false, true, $"Não foi possível conectar à API: {exception.Message}");
        }
        catch (JsonException exception)
        {
            return (false, true, $"Resposta inválida da API: {exception.Message}");
        }
    }

    public AuthenticationResult Login(string username, string password)
    {
        try
        {
            EnsureCsrf();
            var response = _http.PostAsJsonAsync(
                "/api/v1/auth/login",
                new { username, password },
                _json).GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return AuthenticationResultFailure(response, body);
            }
            var result = JsonSerializer.Deserialize<LoginResponse>(body, _json)
                ?? throw new InvalidOperationException("Resposta de login inválida.");
            var store = new StoreProfile
            {
                Id = result.StoreId,
                StoreName = result.StoreName ?? result.OwnerName ?? "Loja",
                BusinessType = result.BusinessType ?? string.Empty,
                Document = result.Document ?? string.Empty,
                Phone = result.Phone ?? string.Empty,
                Address = result.Address ?? string.Empty,
                MaximumDiscountPercent = result.MaximumDiscountPercent
            };
            return new AuthenticationResult(
                true,
                "Login realizado.",
                result.OwnerName,
                store,
                result.RecoveryCode,
                result.Username,
                result.Role ?? "Administrador");
        }
        catch (HttpRequestException exception)
        {
            return new AuthenticationResult(false, $"Não foi possível conectar à API: {exception.Message}", IsInfrastructureFailure: true);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return new AuthenticationResult(false, $"Resposta inválida da API: {exception.Message}", IsInfrastructureFailure: true);
        }
    }

    public AuthenticationResult Register(RegistrationRequest request)
    {
        try
        {
            EnsureCsrf();
            var bootstrapKey = Environment.GetEnvironmentVariable("GESTAOPRO_BOOTSTRAP_KEY");
            if (string.IsNullOrWhiteSpace(bootstrapKey))
            {
                return new AuthenticationResult(false, "Configure GESTAOPRO_BOOTSTRAP_KEY para realizar o cadastro inicial pela API.");
            }
            using var apiRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap")
            {
                Content = JsonContent.Create(new
                {
                    account = new
                    {
                        ownerName = request.OwnerName,
                        username = request.Username,
                        password = request.Password,
                        storeName = request.StoreName,
                        businessType = request.BusinessType,
                        document = request.Document,
                        phone = request.Phone,
                        address = request.Address
                    }
                }, options: _json)
            };
            apiRequest.Headers.Add("X-Bootstrap-Key", bootstrapKey);
            var response = _http.SendAsync(apiRequest).GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return AuthenticationResultFailure(response, body);
            }
            var result = JsonSerializer.Deserialize<BootstrapResponse>(body, _json)
                ?? throw new InvalidOperationException("Resposta de cadastro inválida.");
            var login = Login(request.Username, request.Password);
            if (!login.Succeeded || login.Store is null)
            {
                return new AuthenticationResult(
                    false,
                    $"Conta criada, mas não foi possível iniciar a sessão. Tente entrar com seu usuário e senha. {login.Message}",
                    IsInfrastructureFailure: login.IsInfrastructureFailure);
            }
            return login with { Message = "Cadastro concluído.", RecoveryCode = result.RecoveryCode };
        }
        catch (HttpRequestException exception)
        {
            return new AuthenticationResult(false, $"Não foi possível conectar à API: {exception.Message}", IsInfrastructureFailure: true);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return new AuthenticationResult(false, $"Resposta inválida da API: {exception.Message}", IsInfrastructureFailure: true);
        }
    }

    public AuthenticationResult ResetPassword(PasswordResetRequest request)
    {
        try
        {
            EnsureCsrf();
            var response = _http.PostAsJsonAsync(
                "/api/v1/auth/password/reset",
                new
                {
                    username = request.Username,
                    recoveryCode = request.RecoveryCode,
                    newPassword = request.NewPassword
                },
                _json).GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return AuthenticationResultFailure(response, body);
            }
            var result = JsonSerializer.Deserialize<ResetResponse>(body, _json);
            return new AuthenticationResult(true, "Senha redefinida.", RecoveryCode: result?.RecoveryCode);
        }
        catch (HttpRequestException exception)
        {
            return new AuthenticationResult(false, $"Não foi possível conectar à API: {exception.Message}", IsInfrastructureFailure: true);
        }
    }

    public AuthenticationResult CreateUser(string name, string username, string password, string role)
    {
        try
        {
            EnsureCsrf();
            var response = _http.PostAsJsonAsync("/api/v1/auth/users", new
            {
                name,
                username,
                password,
                role
            }, _json).GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return AuthenticationResultFailure(response, body);
            }
            var result = JsonSerializer.Deserialize<CreateUserResponse>(body, _json)
                ?? throw new InvalidOperationException("Resposta de usuário inválida.");
            return new AuthenticationResult(
                true,
                "Usuário cadastrado.",
                result.Name,
                RecoveryCode: result.RecoveryCode,
                Username: result.Username,
                Role: result.Role ?? "Operador",
                UserId: result.Id);
        }
        catch (HttpRequestException exception)
        {
            return new AuthenticationResult(false, $"Não foi possível conectar à API: {exception.Message}", IsInfrastructureFailure: true);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return new AuthenticationResult(false, $"Resposta inválida da API: {exception.Message}", IsInfrastructureFailure: true);
        }
    }

    public IReadOnlyList<StoreUserSummary> GetUsers()
    {
        var response = _http.GetAsync("/api/v1/auth/users").GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        var users = response.Content.ReadFromJsonAsync<IReadOnlyList<ApiUserSummary>>(_json).GetAwaiter().GetResult() ?? [];
        return users.Select(user => new StoreUserSummary(
            user.Id,
            user.Name,
            user.Username,
            user.Role,
            user.IsActive)).ToArray();
    }

    public OperationResult SetUserActive(Guid userId, bool isActive)
    {
        try
        {
            EnsureCsrf();
            var response = _http.PatchAsJsonAsync(
                $"/api/v1/auth/users/{userId}/active",
                new { isActive },
                _json).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return OperationResult.Failure(AuthenticationFailureDetail(response));
            }
            return OperationResult.Success(isActive ? "Usuário reativado." : "Usuário inativado.");
        }
        catch (HttpRequestException exception)
        {
            return OperationResult.Failure($"Não foi possível conectar à API: {exception.Message}");
        }
    }

    public OperationResult UpdateProfile(StoreProfile profile)
    {
        try
        {
            EnsureCsrf();
            var response = _http.PutAsJsonAsync("/api/v1/store/profile", new
            {
                storeName = profile.StoreName,
                businessType = profile.BusinessType,
                document = profile.Document,
                phone = profile.Phone,
                address = profile.Address,
                maximumDiscountPercent = profile.MaximumDiscountPercent
            }, _json).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return OperationResult.Failure(AuthenticationFailureDetail(response));
            }
            return OperationResult.Success("Configurações da loja atualizadas.");
        }
        catch (HttpRequestException exception)
        {
            return OperationResult.Failure($"Não foi possível conectar à API: {exception.Message}");
        }
    }

    public byte[] CreatePostgresBackup()
    {
        EnsureCsrf();
        var response = _http.PostAsync("/api/v1/administration/backup", content: null).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(AuthenticationFailureDetail(response));
        }
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    public string RestorePostgresBackup(string sourcePath)
    {
        EnsureCsrf();
        using var content = new MultipartFormDataContent();
        using var file = File.OpenRead(sourcePath);
        using var fileContent = new StreamContent(file);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        content.Add(fileContent, "backup", Path.GetFileName(sourcePath));
        var response = _http.PostAsync("/api/v1/administration/restore", content).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(AuthenticationFailureDetail(response));
        }
        var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("recoveryBackup").GetString()
            ?? "Cópia anterior criada no servidor";
    }

    private void EnsureCsrf()
    {
        var response = _http.GetAsync("/api/v1/auth/csrf").GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        var result = response.Content.ReadFromJsonAsync<CsrfResponse>(_json).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("A API não devolveu o token antifalsificação.");
        _http.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        _http.DefaultRequestHeaders.Add("X-CSRF-TOKEN", result.RequestToken);
    }

    private static AuthenticationResult AuthenticationResultFailure(HttpResponseMessage response, string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("detail", out var detail))
            {
                return new AuthenticationResult(false, detail.GetString() ?? "Não foi possível concluir a operação.");
            }
        }
        catch (JsonException)
        {
        }
        return new AuthenticationResult(false, $"A API respondeu com {(int)response.StatusCode}.");
    }

    private static string AuthenticationFailureDetail(HttpResponseMessage response)
    {
        var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("detail", out var detail))
            {
                return detail.GetString() ?? "A API rejeitou a operação.";
            }
        }
        catch (JsonException)
        {
        }
        return $"A API respondeu com {(int)response.StatusCode}.";
    }

    private sealed record CsrfResponse(string? RequestToken);
    private sealed record BootstrapStatusResponse(bool HasAccount);
    private sealed record LoginResponse(
        string? Username,
        string? OwnerName,
        string? Role,
        string? RecoveryCode,
        Guid StoreId,
        string? StoreName,
        string? BusinessType,
        string? Document,
        string? Phone,
        string? Address,
        decimal MaximumDiscountPercent);
    private sealed record ResetResponse(string? RecoveryCode);
    private sealed record BootstrapResponse(string? Username, string? OwnerName, string? RecoveryCode, Guid? StoreId);
    private sealed record CreateUserResponse(Guid Id, string? Name, string? Username, string? Role, string? RecoveryCode);
    private sealed record ApiUserSummary(Guid Id, string Name, string Username, string Role, bool IsActive);
}
