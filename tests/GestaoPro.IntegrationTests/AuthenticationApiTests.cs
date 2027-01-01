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
        var auditResponse = await client.GetAsync("/api/v1/audit");
        var stockReportResponse = await client.GetAsync("/api/v1/reports/stock");
        Assert.Equal(HttpStatusCode.Forbidden, adminRouteResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, auditResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, stockReportResponse.StatusCode);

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
        var initialStatus = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/bootstrap/status");
        Assert.False(initialStatus.GetProperty("hasAccount").GetBoolean());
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
        var configuredStatus = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/bootstrap/status");
        await AddCsrfHeaderAsync(client);
        var second = await client.PostAsJsonAsync("/api/v1/auth/bootstrap", request);

        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.True(configuredStatus.GetProperty("hasAccount").GetBoolean());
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

    [Fact]
    public async Task CommercialApi_ShouldSupportCustomerSaleCashDashboardReportsAndAudit()
    {
        var dataStore = new SqliteStoreDataStore(Guid.NewGuid());
        try
        {
            var product = new Product
            {
                Name = "Café",
                Sku = "CAFE-001",
                CostPrice = 8,
                SalePrice = 15,
                StockQuantity = 10
            };
            dataStore.AddProduct(product, "Setup");

            using var factory = new AuthenticationApiFactory(dataStore: dataStore);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            var openApiResponse = await client.GetAsync("/openapi/v1.json");
            var openApiDocument = await openApiResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
            Assert.Contains("/api/v1/sales", openApiDocument, StringComparison.Ordinal);
            await LoginAsync(client, "ana", "senha-admin-123");
            await AddCsrfHeaderAsync(client);

            var customerResponse = await client.PostAsJsonAsync("/api/v1/customers", new
            {
                name = "Maria Silva",
                phone = "11999990000",
                email = "maria@example.com",
                document = "12345678900"
            });
            Assert.Equal(HttpStatusCode.Created, customerResponse.StatusCode);
            using var customerDocument = JsonDocument.Parse(await customerResponse.Content.ReadAsStringAsync());
            var customerId = customerDocument.RootElement.GetProperty("id").GetGuid();
            var customerListResponse = await client.GetAsync("/api/v1/customers?q=Maria&page=1&pageSize=10");
            Assert.Equal(HttpStatusCode.OK, customerListResponse.StatusCode);

            var openResponse = await client.PostAsJsonAsync("/api/v1/cash/sessions", new { openingAmount = 100m });
            Assert.Equal(HttpStatusCode.Created, openResponse.StatusCode);
            using var cashDocument = JsonDocument.Parse(await openResponse.Content.ReadAsStringAsync());
            var cashSessionId = cashDocument.RootElement.GetProperty("id").GetGuid();

            client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
            var saleResponse = await client.PostAsJsonAsync("/api/v1/sales", new
            {
                items = new[] { new { productId = product.Id, quantity = 2, discount = 0m } },
                payments = new[] { new { method = "Dinheiro", amount = 30m, receivedAmount = 40m } },
                discount = 0m,
                customerId
            });
            Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
            using var saleDocument = JsonDocument.Parse(await saleResponse.Content.ReadAsStringAsync());
            var saleId = saleDocument.RootElement.GetProperty("id").GetGuid();
            Assert.Equal(cashSessionId, saleDocument.RootElement.GetProperty("cashSessionId").GetGuid());

            var currentCashResponse = await client.GetAsync("/api/v1/cash/sessions/current");
            Assert.Equal(HttpStatusCode.OK, currentCashResponse.StatusCode);
            using var currentCashDocument = JsonDocument.Parse(await currentCashResponse.Content.ReadAsStringAsync());
            Assert.Equal(130m, currentCashDocument.RootElement.GetProperty("expectedAmount").GetDecimal());

            var salesResponse = await client.GetAsync("/api/v1/sales?page=1&pageSize=10");
            var customerHistoryResponse = await client.GetAsync($"/api/v1/customers/{customerId}/sales?page=1&pageSize=10");
            var reportResponse = await client.GetAsync("/api/v1/reports/sales");
            var bestSellersResponse = await client.GetAsync("/api/v1/reports/best-sellers");
            var dashboardResponse = await client.GetAsync("/api/v1/dashboard");
            Assert.Equal(HttpStatusCode.OK, salesResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, customerHistoryResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, reportResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, bestSellersResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, dashboardResponse.StatusCode);
            using var reportDocument = JsonDocument.Parse(await reportResponse.Content.ReadAsStringAsync());
            Assert.Equal(1, reportDocument.RootElement.GetProperty("saleCount").GetInt32());
            Assert.Equal(30m, reportDocument.RootElement.GetProperty("total").GetDecimal());

            var movementResponse = await client.PostAsJsonAsync(
                $"/api/v1/cash/sessions/{cashSessionId}/movements",
                new { type = "Suprimento", amount = 5m, reason = "Troco" });
            Assert.Equal(HttpStatusCode.Created, movementResponse.StatusCode);
            var movementListResponse = await client.GetAsync(
                $"/api/v1/cash/sessions/{cashSessionId}/movements?page=1&pageSize=10");
            Assert.Equal(HttpStatusCode.OK, movementListResponse.StatusCode);
            using var movementListDocument = JsonDocument.Parse(await movementListResponse.Content.ReadAsStringAsync());
            Assert.Equal(1, movementListDocument.RootElement.GetProperty("totalCount").GetInt32());
            Assert.Equal("Suprimento", movementListDocument.RootElement.GetProperty("items")[0].GetProperty("type").GetString());
            using var cashAfterMovementDocument = JsonDocument.Parse(
                await (await client.GetAsync("/api/v1/cash/sessions/current")).Content.ReadAsStringAsync());
            Assert.Equal(135m, cashAfterMovementDocument.RootElement.GetProperty("expectedAmount").GetDecimal());

            var cancelResponse = await client.PostAsJsonAsync(
                $"/api/v1/sales/{saleDocument.RootElement.GetProperty("number").GetInt32()}/cancel",
                new { reason = "Venda lançada para conferência" });
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.Equal(10, dataStore.LoadProduct(product.Id)!.StockQuantity);

            var closeResponse = await client.PostAsJsonAsync(
                $"/api/v1/cash/sessions/{cashSessionId}/close",
                new { countedAmount = 105m });
            Assert.Equal(HttpStatusCode.OK, closeResponse.StatusCode);
            using var closedCashDocument = JsonDocument.Parse(await closeResponse.Content.ReadAsStringAsync());
            Assert.Equal(105m, closedCashDocument.RootElement.GetProperty("expectedAmount").GetDecimal());
            Assert.Equal(0m, closedCashDocument.RootElement.GetProperty("difference").GetDecimal());

            var auditResponse = await client.GetAsync("/api/v1/audit?page=1&pageSize=100");
            Assert.Equal(HttpStatusCode.OK, auditResponse.StatusCode);
            using var auditDocument = JsonDocument.Parse(await auditResponse.Content.ReadAsStringAsync());
            Assert.True(auditDocument.RootElement.GetProperty("totalCount").GetInt32() > 0);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/reports/cash-sessions")).StatusCode);

            var saleDetailsResponse = await client.GetAsync($"/api/v1/sales/{saleId}");
            Assert.Equal(HttpStatusCode.OK, saleDetailsResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/cash/sessions/current")).StatusCode);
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
    public async Task SaleEndpoint_ShouldReplaySameIdempotencyKeyAndRejectDifferentPayload()
    {
        var dataStore = new SqliteStoreDataStore(Guid.NewGuid());
        try
        {
            var product = new Product
            {
                Name = "Água",
                Sku = "AGUA-001",
                SalePrice = 10,
                StockQuantity = 1
            };
            dataStore.AddProduct(product, "Setup");
            dataStore.OpenCash(new CashSession
            {
                OpeningAmount = 0,
                ExpectedAmount = 0,
                OperatorName = "Setup",
                OpenedAt = DateTime.Now
            });

            using var factory = new AuthenticationApiFactory(dataStore: dataStore);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            await LoginAsync(client, "ana", "senha-admin-123");
            await AddCsrfHeaderAsync(client);
            client.DefaultRequestHeaders.Add("Idempotency-Key", "sale-request-001");
            var request = new
            {
                items = new[] { new { productId = product.Id, quantity = 1, discount = 0m } },
                payments = new[] { new { method = "PIX", amount = 10m, receivedAmount = 10m } },
                discount = 0m,
                customerId = (Guid?)null
            };

            var first = await client.PostAsJsonAsync("/api/v1/sales", request);
            var replay = await client.PostAsJsonAsync("/api/v1/sales", request);
            var conflicting = await client.PostAsJsonAsync("/api/v1/sales", new
            {
                items = new[] { new { productId = product.Id, quantity = 1, discount = 1m } },
                payments = new[] { new { method = "PIX", amount = 9m, receivedAmount = 9m } },
                discount = 0m,
                customerId = (Guid?)null
            });

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
            Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
            Assert.Single(dataStore.LoadSales());
            Assert.Equal(0, dataStore.LoadProduct(product.Id)!.StockQuantity);
        }
        finally
        {
            if (File.Exists(dataStore.DatabasePath))
            {
                File.Delete(dataStore.DatabasePath);
            }
        }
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
