using GestaoPro.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GestaoPro.Infrastructure.Persistence;

public class StoreDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CashSession> CashSessions => Set<CashSession>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<StoreProfile> StoreProfiles => Set<StoreProfile>();
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.Sku).IsUnique();
            entity.HasIndex(item => item.Barcode).IsUnique();
            entity.HasIndex(item => item.Name);
            entity.HasIndex(item => item.CategoryId);
            entity.Property(item => item.Name).HasMaxLength(200);
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.Property(item => item.Sku).HasMaxLength(80);
            entity.Property(item => item.Barcode).HasMaxLength(80);
            entity.Ignore(item => item.CategoryName);
            entity.HasOne<Category>()
                .WithMany()
                .HasForeignKey(item => item.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.Name).IsUnique();
            entity.Property(item => item.Name).HasMaxLength(120);
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Name).HasMaxLength(200);
            entity.Property(item => item.Phone).HasMaxLength(40);
            entity.Property(item => item.Email).HasMaxLength(254);
            entity.Property(item => item.Document).HasMaxLength(40);
        });

        modelBuilder.Entity<CashSession>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.IsOpen).IsUnique()
                .HasFilter(Database.IsNpgsql() ? "\"IsOpen\" = TRUE" : "\"IsOpen\" = 1");
            entity.HasIndex(item => item.OpenedAt);
        });

        modelBuilder.Entity<CashMovement>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.CashSessionId, item.CreatedAt });
            entity.Property(item => item.Type).HasMaxLength(40);
            entity.Property(item => item.Reason).HasMaxLength(300);
            entity.Property(item => item.OperatorName).HasMaxLength(120);
            entity.HasOne<CashSession>()
                .WithMany()
                .HasForeignKey(item => item.CashSessionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Sale>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.Number).IsUnique();
            entity.HasIndex(item => item.IdempotencyKey).IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL");
            entity.HasIndex(item => item.CreatedAt);
            entity.HasIndex(item => item.CustomerId);
            entity.Property(item => item.OperatorName).HasMaxLength(120);
            entity.Property(item => item.Status).HasMaxLength(30);
            entity.Property(item => item.IdempotencyKey).HasMaxLength(100);
            entity.Property(item => item.IdempotencyRequestHash).HasMaxLength(64);
            entity.Property(item => item.CancellationReason).HasMaxLength(500);
            entity.HasOne<CashSession>()
                .WithMany()
                .HasForeignKey(item => item.CashSessionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Customer>()
                .WithMany()
                .HasForeignKey(item => item.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(item => item.Items)
                .WithOne()
                .HasForeignKey(item => item.SaleId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(item => item.Payments)
                .WithOne()
                .HasForeignKey(item => item.SaleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SaleItem>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ProductName).HasMaxLength(200);
            entity.HasOne<Product>()
                .WithMany()
                .HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Method).HasMaxLength(40);
        });

        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.ProductId, item.CreatedAt });
            entity.HasOne<Product>()
                .WithMany()
                .HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(item => item.ProductName).HasMaxLength(200);
            entity.Property(item => item.Type).HasMaxLength(40);
            entity.Property(item => item.Reason).HasMaxLength(300);
            entity.Property(item => item.OperatorName).HasMaxLength(120);
            entity.Property(item => item.Observation).HasMaxLength(500);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.CreatedAt);
            entity.Property(item => item.OperatorName).HasMaxLength(120);
            entity.Property(item => item.Action).HasMaxLength(80);
            entity.Property(item => item.EntityName).HasMaxLength(80);
            entity.Property(item => item.EntityId).HasMaxLength(80);
            entity.Property(item => item.Details).HasMaxLength(1000);
        });

        modelBuilder.Entity<StoreProfile>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.StoreName).HasMaxLength(200);
            entity.Property(item => item.BusinessType).HasMaxLength(120);
            entity.Property(item => item.Document).HasMaxLength(40);
            entity.Property(item => item.Phone).HasMaxLength(40);
            entity.Property(item => item.Address).HasMaxLength(500);
        });

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.NormalizedUsername).IsUnique();
            entity.Property(item => item.Name).HasMaxLength(200);
            entity.Property(item => item.Username).HasMaxLength(80);
            entity.Property(item => item.NormalizedUsername).HasMaxLength(80);
            entity.Property(item => item.Role).HasMaxLength(40);
            entity.Property(item => item.PasswordSalt).HasMaxLength(64);
            entity.Property(item => item.PasswordHash).HasMaxLength(64);
            entity.Property(item => item.RecoveryCodeSalt).HasMaxLength(64);
            entity.Property(item => item.RecoveryCodeHash).HasMaxLength(64);
            entity.HasOne(item => item.Store)
                .WithMany()
                .HasForeignKey(item => item.StoreId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        if (Database.IsNpgsql())
        {
            var utcConverter = new ValueConverter<DateTime, DateTime>(
                value => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime(),
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
            foreach (var property in modelBuilder.Model.GetEntityTypes()
                         .SelectMany(entity => entity.GetProperties())
                         .Where(property => property.ClrType == typeof(DateTime) ||
                                            property.ClrType == typeof(DateTime?)))
            {
                property.SetValueConverter(utcConverter);
            }
        }
    }
}
