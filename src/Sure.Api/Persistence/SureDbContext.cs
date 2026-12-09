using Microsoft.EntityFrameworkCore;

namespace Sure.Api.Persistence
{
    public sealed class SureDbContext : DbContext
    {
        public SureDbContext(DbContextOptions<SureDbContext> options)
            : base(options)
        {
        }

        public DbSet<User> Users { get; set; } = null!;
        public DbSet<SellerBankAccount> SellerBankAccounts { get; set; } = null!;
        public DbSet<Product> Products { get; set; } = null!;
        public DbSet<ProductPhoto> ProductPhotos { get; set; } = null!;
        public DbSet<Order> Orders { get; set; } = null!;
        public DbSet<OrderAgreement> OrderAgreements { get; set; } = null!;
        public DbSet<OrderShipment> OrderShipments { get; set; } = null!;
        public DbSet<OrderIssue> OrderIssues { get; set; } = null!;
        public DbSet<Payment> Payments { get; set; } = null!;
        public DbSet<Payout> Payouts { get; set; } = null!;
        public DbSet<Game> Games { get; set; } = null!;
        public DbSet<DigitalDeliveryPayload> DigitalDeliveryPayloads { get; set; } = null!;
        public DbSet<DigitalFulfillment> DigitalFulfillments { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new UserConfiguration());
            modelBuilder.ApplyConfiguration(new SellerBankAccountConfiguration());
            modelBuilder.ApplyConfiguration(new ProductConfiguration());
            modelBuilder.ApplyConfiguration(new ProductPhotoConfiguration());
            modelBuilder.ApplyConfiguration(new OrderConfiguration());
            modelBuilder.ApplyConfiguration(new OrderAgreementConfiguration());
            modelBuilder.ApplyConfiguration(new OrderShipmentConfiguration());
            modelBuilder.ApplyConfiguration(new OrderIssueConfiguration());
            modelBuilder.ApplyConfiguration(new PaymentConfiguration());
            modelBuilder.ApplyConfiguration(new PayoutConfiguration());
            modelBuilder.ApplyConfiguration(new GameConfiguration());
            modelBuilder.ApplyConfiguration(new DigitalDeliveryPayloadConfiguration());
            modelBuilder.ApplyConfiguration(new DigitalFulfillmentConfiguration());
        }
    }
}
