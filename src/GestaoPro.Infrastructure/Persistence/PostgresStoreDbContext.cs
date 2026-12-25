using Microsoft.EntityFrameworkCore;

namespace GestaoPro.Infrastructure.Persistence;

public sealed class PostgresStoreDbContext(DbContextOptions options) : StoreDbContext(options);
