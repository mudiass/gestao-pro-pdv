using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GestaoPro.Api;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;
using GestaoPro.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GestaoPro.IntegrationTests;

public sealed class AuthenticationApiTests
{
    [Fact]
    public async Task ProtectedRoutes_ShouldReturn401WithoutSession()
    {
        using var factory = new AuthenticationApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var response = await client.GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Operator_ShouldReceive403OnAdministratorRouteAndLogoutShouldRevokeSession()
    {
        using var factory = new AuthenticationApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        await LoginAsync(client, "operador", "senha-operador-123");

        var adminRouteResponse = await client.GetAsync("/api/v1/auth/users");
        Assert.Equal(HttpStatusCode.Forbidden, adminRouteResponse.StatusCode);

        await AddCsrfHeaderAsync(client);
        var logoutResponse = await client.PostAsync("/api/v1/auth/logout", content: null);
        var sessionResponse = await client.GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionResponse.StatusCode);
    }

    [Fact]
    public async Task Bootstrap_ShouldRequireSecretAndOnlyCreateFirstAdministrator()
    {
        using var factory = new AuthenticationApiFactory(seedAccounts: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        await AddCsrfHeaderAsync(client);
        var request = new
        {
            account = new
            {
                ownerName = "Ana",
                username = "ana",
                password = "senha-segura-123",
                storeName = "Loja da Ana",
                businessType = "Mercado",
                document = "",
                phone = "",
                address = ""
            }
        };

        client.DefaultRequestHeaders.Add("X-Bootstrap-Key", "incorrect");
        var rejected = await client.PostAsJsonAsync("/api/v1/auth/bootstrap", request);
        client.DefaultRequestHeaders.Remove("X-Bootstrap-Key");
        client.DefaultRequestHeaders.Add("X-Bootstrap-Key", AuthenticationApiFactory.BootstrapKey);
        var first = await client.PostAsJsonAsync("/api/v1/auth/bootstrap", request);
        await AddCsrfHeaderAsync(client);
        var second = await client.PostAsJsonAsync("/api/v1/auth/bootstrap", request);

        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task PasswordReset_ShouldRotateRecoveryCodeAndRevokeExistingSession()
    {
        using var factory = new AuthenticationApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        await LoginAsync(client, "ana", "senha-admin-123");
        await AddCsrfHeaderAsync(client);

        var reset = await client.PostAsJsonAsync("/api/v1/auth/password/reset", new
        {
            username = "ana",
            recoveryCode = factory.AdminRecoveryCode,
            newPassword = "senha-admin-nova-456"
        });
        var session = await client.GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, session.StatusCode);
        await LoginAsync(client, "ana", "senha-admin-nova-456");
    }

    [Fact]
    public async Task ProductCatalog_ShouldPaginateAndHideCostFromOperators()
    {
        var dataStore = new SqliteStoreDataStore(Guid.NewGuid());
        try
        {
            for (var index = 1; index <= 3; index++)
            {
                dataStore.AddProduct(new Product
                {
                    Name = $"Produto {index}",
                    Sku = $"SKU-{index}",
                    CostPrice = 4,
                    SalePrice = 10,
                    StockQuantity = 5
                }, "Setup");
            }

            using var factory = new AuthenticationApiFactory(dataStore: dataStore);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            await LoginAsync(client, "operador", "senha-operador-123");

            var response = await client.GetAsync("/api/v1/products?q=produto&page=1&pageSize=2");
            var hiddenInactive = await client.GetAsync("/api/v1/products?page=1&pageSize=10&includeInactive=true");
            var responseBody = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, responseBody);
            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(3, root.GetProperty("totalCount").GetInt32());
            Assert.Equal(2, root.GetProperty("items").GetArrayLength());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("items")[0].GetProperty("costPrice").ValueKind);
            Assert.Equal(HttpStatusCode.Forbidden, hiddenInactive.StatusCode);
        }
        finally
        {
            if (File.Exists(dataStore.DatabasePath))
            {
                File.Delete(dataStore.DatabasePath);
            }
        }
    }

    [Fact]
    public async Task Administrator_CanCreateProductAndAdjustStock()
    {
        var dataStore = new SqliteStoreDataStore(Guid.NewGuid());
        try
        {
            using var factory = new AuthenticationApiFactory(dataStore: dataStore);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            await LoginAsync(client, "ana", "senha-admin-123");
            await AddCsrfHeaderAsync(client);

            var create = await client.PostAsJsonAsync("/api/v1/products", new
            {
                name = "Camiseta",
                sku = "CAM-001",
                barcode = (string?)null,
                costPrice = 12.50m,
                salePrice = 29.90m,
                initialStock = 8,
                minimumStock = 2,
                description = "Camiseta básica",
                categoryId = (Guid?)null
            });
            var createBody = await create.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            using var createdDocument = JsonDocument.Parse(createBody);
            var productId = createdDocument.RootElement.GetProperty("id").GetGuid();
            var adjustment = await client.PostAsJsonAsync(
                $"/api/v1/inventory/products/{productId}/adjustments",
                new { quantity = 3, isEntry = false, reason = "Avaria", observation = "" });
            var productResponse = await client.GetAsync($"/api/v1/products/{productId}");
            var productBody = await productResponse.Content.ReadAsStringAsync();
            Assert.True(productResponse.IsSuccessStatusCode, productBody);
            using var productDocument = JsonDocument.Parse(productBody);
            var movementsResponse = await client.GetAsync(
                $"/api/v1/inventory/products/{productId}/movements?page=1&pageSize=10");
            var movementsBody = await movementsResponse.Content.ReadAsStringAsync();
            Assert.True(movementsResponse.IsSuccessStatusCode, movementsBody);
            using var movementsDocument = JsonDocument.Parse(movementsBody);

            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            Assert.True(adjustment.IsSuccessStatusCode, await adjustment.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, productResponse.StatusCode);
            Assert.Equal(5, productDocument.RootElement.GetProperty("stockQuantity").GetInt32());
            Assert.Equal(2, movementsDocument.RootElement.GetProperty("totalCount").GetInt32());
        }
        finally
        {
            if (File.Exists(dataStore.DatabasePath))
            {
                File.Delete(dataStore.DatabasePath);
            }
        }
    }

    [Fact]
    public async Task ProductEndpoints_ShouldRejectInvalidPagingAndMissingCsrfToken()
    {
        var dataStore = new SqliteStoreDataStore(Guid.NewGuid());
        try
        {
            using var factory = new AuthenticationApiFactory(dataStore: dataStore);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            await LoginAsync(client, "ana", "senha-admin-123");
            client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");

            var invalidPage = await client.GetAsync("/api/v1/products?page=0&pageSize=10");
            var missingCsrf = await client.PostAsJsonAsync("/api/v1/products", new
            {
                name = "Produto",
                sku = "PRO-001",
                costPrice = 1,
                salePrice = 2,
                initialStock = 0,
                minimumStock = 0
            });

            Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        }
        finally
        {
            if (File.Exists(dataStore.DatabasePath))
            {
                File.Delete(dataStore.DatabasePath);
            }
        }
    }

    [Fact]
    public async Task CommercialApi_ShouldRejectDatabaseConfiguredForMultipleStores()
    {
        using var factory = new AuthenticationApiFactory(seedSecondStore: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        await LoginAsync(client, "ana", "senha-admin-123");

        var response = await client.GetAsync("/api/v1/products?page=1&pageSize=10");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    private static async Task LoginAsync(HttpClient client, string username, string password)
    {
        await AddCsrfHeaderAsync(client);
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task AddCsrfHeaderAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/auth/csrf");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var requestToken = document.RootElement.GetProperty("requestToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(requestToken));
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", requestToken);
    }

    private sealed class AuthenticationApiFactory : WebApplicationFactory<Program>
    {
        public const string BootstrapKey = "integration-test-bootstrap-key-32-bytes";
        private readonly InMemoryAccountStore _accountStore = new();
        private readonly AuthenticationService _authentication;
        private readonly IStoreDataStore? _dataStore;
        public string AdminRecoveryCode { get; private set; } = string.Empty;

        public AuthenticationApiFactory(
            bool seedAccounts = true,
            IStoreDataStore? dataStore = null,
            bool seedSecondStore = false)
        {
            _dataStore = dataStore;
            _authentication = new AuthenticationService(_accountStore);
            if (seedAccounts)
            {
                var admin = _authentication.Register(new RegistrationRequest(
                    "Ana", "ana", "senha-admin-123", "Loja", "Mercado", "", "", ""));
                if (!admin.Succeeded)
                {
                    throw new InvalidOperationException(admin.Message);
                }
                AdminRecoveryCode = admin.RecoveryCode!;
                var operatorAccount = _authentication.CreateUser(
                    "Administrador",
                    admin.Store!.Id,
                    "Operador",
                    "operador",
                    "senha-operador-123",
                    "Operador");
                if (!operatorAccount.Succeeded)
                {
                    throw new InvalidOperationException(operatorAccount.Message);
                }
                if (seedSecondStore)
                {
                    var secondStore = _authentication.Register(new RegistrationRequest(
                        "Bruno", "bruno", "senha-bruno-123", "Outra loja", "Papelaria", "", "", ""));
                    if (!secondStore.Succeeded)
                    {
                        throw new InvalidOperationException(secondStore.Message);
                    }
                }
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:GestaoPro", "Host=localhost;Database=auth_test;Username=test");
            builder.UseSetting("Authentication:BootstrapKey", BootstrapKey);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAccountStore>();
                services.AddSingleton<IAccountStore>(_accountStore);
                services.RemoveAll<AuthenticationService>();
                services.AddSingleton(_authentication);
                if (_dataStore is not null)
                {
                    services.RemoveAll<IStoreDataStore>();
                    services.AddSingleton(_dataStore);
                }
            });
        }
    }

    private sealed class InMemoryAccountStore : IAccountStore
    {
        private readonly List<UserAccount> _accounts = [];

        public IReadOnlyList<UserAccount> LoadAll() => _accounts.ToArray();

        public void Save(UserAccount account)
        {
            var index = _accounts.FindIndex(item => item.Id == account.Id);
            if (index < 0)
            {
                _accounts.Add(account);
            }
            else
            {
                _accounts[index] = account;
            }
        }

        public bool TryCreateInitialAccount(UserAccount account)
        {
            if (_accounts.Count != 0)
            {
                return false;
            }
            Save(account);
            return true;
        }

        public bool CompleteLogin(Guid userId, Guid expectedSessionVersion, DateTime nowUtc)
        {
            var account = _accounts.SingleOrDefault(item => item.Id == userId);
            if (account is null ||
                !account.IsActive ||
                account.SessionVersion != expectedSessionVersion ||
                account.LockoutEndUtc > nowUtc)
            {
                return false;
            }
            account.FailedLoginAttempts = 0;
            account.LockoutEndUtc = null;
            return true;
        }

        public void RecordFailedLogin(
            Guid userId,
            Guid expectedSessionVersion,
            DateTime nowUtc,
            int maximumFailedAttempts,
            TimeSpan lockoutDuration)
        {
            var account = _accounts.Single(item => item.Id == userId);
            if (!account.IsActive ||
                account.SessionVersion != expectedSessionVersion ||
                account.LockoutEndUtc > nowUtc)
            {
                return;
            }
            if (account.LockoutEndUtc.HasValue)
            {
                account.FailedLoginAttempts = 0;
                account.LockoutEndUtc = null;
            }
            account.FailedLoginAttempts++;
            if (account.FailedLoginAttempts >= maximumFailedAttempts)
            {
                account.LockoutEndUtc = nowUtc.Add(lockoutDuration);
            }
        }

        public void SaveStoreProfile(StoreProfile profile)
        {
            foreach (var account in _accounts.Where(account => account.Store.Id == profile.Id))
            {
                account.Store = profile;
            }
        }

        public bool IsSessionCurrent(Guid userId, Guid sessionVersion) =>
            _accounts.Any(account => account.Id == userId && account.IsActive && account.SessionVersion == sessionVersion);

        public void RevokeSessions(Guid userId)
        {
            var account = _accounts.Single(item => item.Id == userId);
            account.SessionVersion = Guid.NewGuid();
        }
    }
}
