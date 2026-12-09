using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sure.Api.Development.Fixtures.Assets;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Development.Fixtures
{
    public sealed class DevelopmentFixtureSeeder
    {
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");
        private static readonly string[] OrderStates =
        {
            "awaiting_payment", "awaiting_shipment", "shipped",
            "inspection", "issue_open", "completed", "cancelled"
        };
        public static readonly Guid BuyerId = Guid.Parse("df170001-aaaa-4000-8000-000000000001");
        public static readonly Guid SellerId = Guid.Parse("df170001-aaaa-4000-8000-000000000002");
        public static readonly Guid BankAccountId = Guid.Parse("df170001-aaaa-4000-8000-000000000003");
        public static readonly Guid GenericActiveProductId =
            Guid.Parse("df170006-aaaa-4000-8000-000000000001");
        public static readonly Guid GenericSoldProductId =
            Guid.Parse("df170006-aaaa-4000-8000-000000000002");
        public static readonly Guid GenericInspectionOrderId =
            Guid.Parse("df170008-aaaa-4000-8000-000000000001");
        public static readonly Guid GenericInspectionPaymentId =
            Guid.Parse("df170009-aaaa-4000-8000-000000000001");

        private readonly SureDbContext _database;
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly IProductPhotoStorage _storage;
        private readonly TimeProvider _clock;

        public DevelopmentFixtureSeeder(
            SureDbContext database,
            IConfiguration configuration,
            IHostEnvironment environment,
            IProductPhotoStorage storage,
            TimeProvider clock)
        {
            _database = database;
            _configuration = configuration;
            _environment = environment;
            _storage = storage;
            _clock = clock;
        }

        public async Task SeedAsync(CancellationToken cancellationToken)
        {
            if (!_environment.IsDevelopment() ||
                !_configuration.GetValue<bool>("Sure:DevelopmentFixtures:Enabled"))
            {
                return;
            }

            ValidateConfiguration();
            DateTimeOffset now = _clock.GetUtcNow();
            int reservationMinutes = _configuration.GetValue<int>("Sure:ReservationMinutes");
            List<string> createdKeys = new List<string>();
            bool commitStarted = false;
            try
            {
                await using var transaction = await _database.Database
                    .BeginTransactionAsync(cancellationToken);
                // One PostgreSQL lock serializes independent processes sharing this database.
                await _database.Database.ExecuteSqlRawAsync(
                    "SELECT pg_advisory_xact_lock(19423763, 77283628)",
                    cancellationToken);

                User buyer = await EnsureUserAsync(
                    BuyerId, "+66900000001", "[DEV TEST] Buyer", "not_started",
                    now, cancellationToken);
                User seller = await EnsureUserAsync(
                    SellerId, "+66900000002", "[DEV TEST] Seller", "verified",
                    now, cancellationToken);
                if (!await _database.SellerBankAccounts.AnyAsync(
                        account => account.Id == BankAccountId, cancellationToken))
                {
                    _database.SellerBankAccounts.Add(new SellerBankAccount
                    {
                        Id = BankAccountId,
                        UserId = seller.Id,
                        BankCode = "DEV_TEST",
                        AccountHolderName = "[DEV TEST] Seller",
                        AccountReference = "dev-fixture-token:seller-v1-not-a-bank-number",
                        AccountLast4 = "0000",
                        VerificationStatus = "verified",
                        VerifiedAt = now.AddHours(-2),
                        IsActive = true,
                        CreatedAt = now.AddHours(-2),
                        UpdatedAt = now.AddHours(-2)
                    });
                    await _database.SaveChangesAsync(cancellationToken);
                }

                for (int index = 0; index < 9; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await EnsureProductAsync(index, seller, now, createdKeys,
                        cancellationToken);
                }

                for (int index = 0; index < OrderStates.Length; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await EnsureOrderAsync(index, buyer, seller, now,
                        reservationMinutes, cancellationToken);
                }

                await EnsureGenericProductAsync(
                    GenericActiveProductId, 0, "active", seller, now,
                    createdKeys, cancellationToken);
                await EnsureGenericProductAsync(
                    GenericSoldProductId, 1, "sold", seller, now,
                    createdKeys, cancellationToken);
                await EnsureGenericInspectionOrderAsync(
                    buyer, seller, now, cancellationToken);

                commitStarted = true;
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                // Never delete files after an uncertain commit; an agreement may reference them.
                if (!commitStarted)
                {
                    foreach (string key in createdKeys)
                    {
                        await _storage.DeleteOrphanAsync(key, CancellationToken.None);
                    }
                }

                throw;
            }
        }

        private void ValidateConfiguration()
        {
            if (_storage is not FileSystemProductPhotoStorage ||
                string.IsNullOrWhiteSpace(_configuration["Sure:PhotoStorageRoot"]))
            {
                throw new InvalidOperationException(
                    "Development fixtures require configured local immutable photo storage.");
            }

            foreach (string policy in new[] { "Terms", "Privacy", "DealTerms" })
            {
                string? version = _configuration[$"Sure:Policies:{policy}:Version"];
                string? url = _configuration[$"Sure:Policies:{policy}:Url"];
                if (version != "dev-v1" ||
                    !Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ||
                    address.Scheme != Uri.UriSchemeHttps ||
                    !address.IsLoopback ||
                    !address.AbsolutePath.StartsWith("/dev-policies/",
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Development fixtures require all three dev-v1 localhost policies.");
                }
            }

            int? reservationMinutes =
                _configuration.GetValue<int?>("Sure:ReservationMinutes");
            if (reservationMinutes is null or < 1 or > 1440)
            {
                throw new InvalidOperationException(
                    "Development fixtures require a valid configured reservation window.");
            }

            IConfigurationSection? testCarrier = _configuration
                .GetSection("Sure:Carriers").GetChildren()
                .SingleOrDefault(section =>
                {
                    return section["Code"] == "other";
                });
            if (testCarrier == null ||
                testCarrier.GetValue<bool>("DeliveryTrackingSupported"))
            {
                throw new InvalidOperationException(
                    "Development fixtures require a non-tracking TEST carrier.");
            }
        }

        private async Task<User> EnsureUserAsync(
            Guid id, string phone, string name, string sellerStatus,
            DateTimeOffset now, CancellationToken cancellationToken)
        {
            User? existing = await _database.Users.SingleOrDefaultAsync(
                user => user.Id == id, cancellationToken);
            if (existing != null)
            {
                if (existing.PhoneE164 != phone ||
                    existing.AuthSubject != "dev-fixture:" + phone)
                {
                    throw new InvalidOperationException(
                        "A development fixture ID belongs to a different member.");
                }

                return existing;
            }

            User user = new User
            {
                Id = id,
                AuthSubject = "dev-fixture:" + phone,
                PhoneE164 = phone,
                PhoneVerifiedAt = now.AddHours(-2),
                DisplayName = name,
                AccountStatus = "active",
                SellerStatus = sellerStatus,
                VerificationReference = GetVerificationReference(sellerStatus),
                TermsVersion = "dev-v1",
                TermsAcceptedAt = now.AddHours(-2),
                PrivacyNoticeVersion = "dev-v1",
                PrivacyNoticeShownAt = now.AddHours(-2),
                CreatedAt = now.AddHours(-2),
                UpdatedAt = now.AddHours(-2)
            };
            _database.Users.Add(user);
            await _database.SaveChangesAsync(cancellationToken);
            return user;
        }

        private async Task EnsureProductAsync(
            int index, User seller, DateTimeOffset now,
            List<string> createdKeys, CancellationToken cancellationToken)
        {
            Guid id = ProductId(index);
            if (await _database.Products.AnyAsync(product => product.Id == id,
                    cancellationToken))
            {
                return;
            }

            string status = "active";
            if (index == 0)
            {
                status = "draft";
            }
            else if (index == 2)
            {
                status = "reserved";
            }
            else if (index > 2 && index < 8)
            {
                status = "sold";
            }

            bool hasDefects = index == 5;
            string title = "[DEV TEST] Draft";
            if (index == 1)
            {
                title = "[DEV TEST] Available product";
            }
            else if (index >= 2)
            {
                title = "[DEV TEST] " + OrderStates[index - 2] + " product";
            }

            Product product = new Product
            {
                Id = id,
                SellerId = seller.Id,
                ShareToken = GetShareToken(index),
                Status = status,
                Title = title,
                Description = "[DEV TEST] Sample listing; never use for real purchases.",
                Condition = "good",
                HasDefects = hasDefects,
                DefectsDescription = GetDefectsDescription(hasDefects),
                ItemPriceMinor = 150000,
                ShippingFeeMinor = 5000,
                Currency = "THB",
                InspectionHours = 24,
                Revision = 1,
                CreatedAt = now.AddHours(-2),
                UpdatedAt = now.AddHours(-2)
            };
            _database.Products.Add(product);
            await _database.SaveChangesAsync(cancellationToken);
            int photoCount = hasDefects ? 2 : 1;
            for (int photoIndex = 0; photoIndex < photoCount; photoIndex++)
            {
                StoredProductPhoto file = await _storage.StoreImmutableAsync(
                    TinyPng, "image/png", cancellationToken);
                createdKeys.Add(file.StorageKey);
                _database.ProductPhotos.Add(new ProductPhoto
                {
                    Id = PhotoId(index, photoIndex),
                    ProductId = id,
                    StorageKey = file.StorageKey,
                    SortOrder = (short)photoIndex,
                    Caption = GetPhotoCaption(photoIndex),
                    IsDefect = photoIndex == 1,
                    CreatedAt = now.AddHours(-2),
                    UpdatedAt = now.AddHours(-2)
                });
            }

            await _database.SaveChangesAsync(cancellationToken);
        }

        private async Task EnsureOrderAsync(
            int index, User buyer, User seller, DateTimeOffset now,
            int reservationMinutes, CancellationToken cancellationToken)
        {
            Guid id = OrderId(index);
            if (await _database.Orders.AnyAsync(order => order.Id == id,
                    cancellationToken))
            {
                return;
            }

            Product product = await _database.Products.AsNoTracking().SingleAsync(
                item => item.Id == ProductId(index + 2), cancellationToken);
            ProductPhoto[] photos = await _database.ProductPhotos.AsNoTracking()
                .Where(photo => photo.ProductId == product.Id)
                .OrderBy(photo => photo.SortOrder).ToArrayAsync(cancellationToken);
            if (product.SellerId != seller.Id || photos.Length is < 1 or > 6)
            {
                throw new InvalidOperationException(
                    "Cannot create an order from modified development fixture evidence.");
            }

            string snapshot = OrderEvidenceCodec.Capture(product, seller, photos);
            OrderEvidenceCodec.Read(snapshot, _storage);
            string status = OrderStates[index];
            DateTimeOffset orderedAt = now.AddHours(-2);
            DateTimeOffset paidAt = now.AddHours(-1);
            DateTimeOffset shippedAt = now.AddMinutes(-45);
            DateTimeOffset deliveredAt = now.AddMinutes(-20);
            bool isPaid = index is >= 1 and <= 5;
            bool isShipped = index is >= 2 and <= 5;
            bool isDelivered = index is >= 3 and <= 5;
            DateTimeOffset? reservationExpiresAt = null;
            if (index == 0)
            {
                reservationExpiresAt = now.AddMinutes(reservationMinutes);
            }
            else if (index == 6)
            {
                reservationExpiresAt = orderedAt.AddMinutes(30);
            }

            DateTimeOffset? confirmedAt = null;
            if (index == 5)
            {
                confirmedAt = now.AddMinutes(-5);
            }

            _database.Orders.Add(new Order
            {
                Id = id,
                OrderNumber = "[DEV TEST] SUR-" + (index + 1).ToString("D3"),
                ProductId = product.Id,
                BuyerId = buyer.Id,
                Status = status,
                ReservationExpiresAt = reservationExpiresAt,
                BuyerConfirmedAt = confirmedAt,
                ReleaseEligibleAt = confirmedAt,
                CreatedAt = orderedAt,
                UpdatedAt = orderedAt
            });
            _database.OrderAgreements.Add(new OrderAgreement
            {
                OrderId = id,
                ProductRevision = product.Revision,
                ProductSnapshot = snapshot,
                Currency = "THB",
                ItemPriceMinor = product.ItemPriceMinor!.Value,
                ShippingFeeMinor = product.ShippingFeeMinor!.Value,
                BuyerFeeMinor = 3000,
                SellerFeeMinor = 0,
                InspectionHours = product.InspectionHours,
                TermsVersion = "dev-v1",
                AgreedAt = orderedAt
            });
            _database.OrderShipments.Add(new OrderShipment
            {
                OrderId = id,
                RecipientName = "[DEV TEST] Buyer",
                RecipientPhoneE164 = buyer.PhoneE164,
                RecipientAddress = "[DEV TEST] Fictional delivery address only",
                Carrier = GetCarrier(isShipped),
                TrackingNumber = GetTrackingNumber(isShipped, index),
                ShippedAt = GetEventTime(isShipped, shippedAt),
                DeliveredAt = GetEventTime(isDelivered, deliveredAt),
                CreatedAt = orderedAt,
                UpdatedAt = orderedAt
            });
            if (index == 4)
            {
                _database.OrderIssues.Add(new OrderIssue
                {
                    OrderId = id,
                    Description = "[DEV TEST] Fictional issue awaiting resolution.",
                    OpenedAt = now.AddMinutes(-10)
                });
            }

            if (isPaid)
            {
                _database.Payments.Add(new Payment
                {
                    Id = PaymentId(index),
                    OrderId = id,
                    Provider = "DEV TEST fixture (not a payment provider)",
                    ProviderPaymentId = "[DEV TEST] SYNTHETIC RECEIPT-" + (index + 1),
                    IdempotencyKey = "dev-fixture-payment-v1-" + id.ToString("N"),
                    Method = "promptpay",
                    AmountMinor = 158000,
                    Currency = "THB",
                    Status = "succeeded",
                    PaidAt = paidAt,
                    AppliedAt = paidAt.AddSeconds(1),
                    CreatedAt = orderedAt,
                    UpdatedAt = paidAt.AddSeconds(1)
                });
            }

            await _database.SaveChangesAsync(cancellationToken);
        }

        private async Task EnsureGenericProductAsync(
            Guid productId, int productIndex, string status, User seller,
            DateTimeOffset now, List<string> createdKeys,
            CancellationToken cancellationToken)
        {
            if (await _database.Products.AnyAsync(product => product.Id == productId,
                    cancellationToken))
            {
                return;
            }

            DateTimeOffset createdAt = now.AddMinutes(-1);
            if (productIndex == 1)
            {
                createdAt = now.AddMinutes(-80);
            }

            Product product = new Product
            {
                Id = productId,
                SellerId = seller.Id,
                ShareToken = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)),
                Status = status,
                Title = "[DEV TEST] Generic purple phone",
                Description = "[DEV TEST] Original geometric illustration of a generic " +
                    "purple device; this is not a real phone listing.",
                Condition = "good",
                HasDefects = true,
                DefectsDescription = "[DEV TEST] Generic scuff on the frame, shown in the illustration.",
                ItemPriceMinor = 1_500_000,
                ShippingFeeMinor = 10_000,
                Currency = "THB",
                InspectionHours = 24,
                Revision = 1,
                CreatedAt = createdAt,
                UpdatedAt = createdAt
            };
            _database.Products.Add(product);
            await _database.SaveChangesAsync(cancellationToken);

            for (int index = 0; index < 3; index++)
            {
                byte[] illustration = GenericDeviceIllustrations.CreatePng(index);
                StoredProductPhoto file = await _storage.StoreImmutableAsync(
                    illustration, "image/png", cancellationToken);
                createdKeys.Add(file.StorageKey);
                string caption = "[DEV TEST] Original generic device illustration";
                if (index == 2)
                {
                    caption = "[DEV TEST] Original illustration showing a generic scuff";
                }

                _database.ProductPhotos.Add(new ProductPhoto
                {
                    Id = GenericPhotoId(productIndex, index),
                    ProductId = productId,
                    StorageKey = file.StorageKey,
                    SortOrder = (short)index,
                    Caption = caption,
                    IsDefect = index == 2,
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt
                });
            }

            await _database.SaveChangesAsync(cancellationToken);
        }

        private async Task EnsureGenericInspectionOrderAsync(
            User buyer, User seller, DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            if (await _database.Orders.AnyAsync(order =>
                    order.Id == GenericInspectionOrderId, cancellationToken))
            {
                return;
            }

            Product product = await _database.Products.AsNoTracking().SingleAsync(
                item => item.Id == GenericSoldProductId, cancellationToken);
            ProductPhoto[] photos = await _database.ProductPhotos.AsNoTracking()
                .Where(photo => photo.ProductId == product.Id)
                .OrderBy(photo => photo.SortOrder).ToArrayAsync(cancellationToken);
            if (product.SellerId != seller.Id ||
                product.Status != "sold" ||
                product.Title != "[DEV TEST] Generic purple phone" ||
                product.Revision != 1 ||
                product.ItemPriceMinor != 1_500_000 ||
                product.ShippingFeeMinor != 10_000 ||
                photos.Length != 3 ||
                !photos[2].IsDefect)
            {
                throw new InvalidOperationException(
                    "Cannot create a generic fixture order from edited product evidence.");
            }

            string snapshot = OrderEvidenceCodec.Capture(product, seller, photos);
            OrderEvidenceCodec.Read(snapshot, _storage);
            DateTimeOffset orderedAt = now.AddMinutes(-80);
            DateTimeOffset paidAt = now.AddMinutes(-70);
            DateTimeOffset shippedAt = now.AddMinutes(-55);
            DateTimeOffset deliveredAt = now.AddMinutes(-20);
            _database.Orders.Add(new Order
            {
                Id = GenericInspectionOrderId,
                OrderNumber = "[DEV TEST] GENERIC-INSPECTION-001",
                ProductId = product.Id,
                BuyerId = buyer.Id,
                Status = "inspection",
                CreatedAt = orderedAt,
                UpdatedAt = deliveredAt
            });
            _database.OrderAgreements.Add(new OrderAgreement
            {
                OrderId = GenericInspectionOrderId,
                ProductRevision = product.Revision,
                ProductSnapshot = snapshot,
                Currency = "THB",
                ItemPriceMinor = 1_500_000,
                ShippingFeeMinor = 10_000,
                BuyerFeeMinor = 30_000,
                SellerFeeMinor = 0,
                InspectionHours = product.InspectionHours,
                TermsVersion = "dev-v1",
                AgreedAt = orderedAt
            });
            _database.OrderShipments.Add(new OrderShipment
            {
                OrderId = GenericInspectionOrderId,
                RecipientName = "[DEV TEST] Buyer",
                RecipientPhoneE164 = buyer.PhoneE164,
                RecipientAddress = "[DEV TEST] Fictional delivery address only",
                Carrier = "other",
                TrackingNumber = "[DEV TEST] SIMULATED DELIVERY-GENERIC-001",
                ShippedAt = shippedAt,
                DeliveredAt = deliveredAt,
                CreatedAt = orderedAt,
                UpdatedAt = deliveredAt
            });
            _database.Payments.Add(new Payment
            {
                Id = GenericInspectionPaymentId,
                OrderId = GenericInspectionOrderId,
                Provider = "DEV TEST fixture (not a payment provider)",
                ProviderPaymentId = "[DEV TEST] SYNTHETIC RECEIPT-GENERIC-001",
                IdempotencyKey = "dev-fixture-payment-v1-" +
                    GenericInspectionPaymentId.ToString("N"),
                Method = "promptpay",
                AmountMinor = 1_540_000,
                Currency = "THB",
                Status = "succeeded",
                PaidAt = paidAt,
                AppliedAt = paidAt.AddSeconds(1),
                CreatedAt = orderedAt,
                UpdatedAt = paidAt.AddSeconds(1)
            });
            await _database.SaveChangesAsync(cancellationToken);
        }

        private static Guid GenericPhotoId(int productIndex, int photoIndex)
        {
            return Guid.Parse("df170007-aaaa-4000-8000-" +
                (productIndex * 3 + photoIndex + 1).ToString("D12"));
        }

        private static Guid ProductId(int index)
        {
            return Guid.Parse("df170002-aaaa-4000-8000-" +
                (index + 1).ToString("D12"));
        }

        private static Guid PhotoId(int index, int photoIndex)
        {
            return Guid.Parse("df170003-aaaa-4000-8000-" +
                (index * 2 + photoIndex + 1).ToString("D12"));
        }

        private static Guid OrderId(int index)
        {
            return Guid.Parse("df170004-aaaa-4000-8000-" +
                (index + 1).ToString("D12"));
        }

        private static Guid PaymentId(int index)
        {
            return Guid.Parse("df170005-aaaa-4000-8000-" +
                (index + 1).ToString("D12"));
        }

        private static string? GetVerificationReference(string status)
        {
            if (status == "verified")
            {
                return "DEV-FIXTURE-VERIFICATION-ONLY";
            }

            return null;
        }

        private static string? GetShareToken(int index)
        {
            if (index == 0)
            {
                return null;
            }

            return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        }

        private static string? GetDefectsDescription(bool hasDefects)
        {
            if (hasDefects)
            {
                return "[DEV TEST] Scratch on the side.";
            }

            return null;
        }

        private static string GetPhotoCaption(int index)
        {
            if (index == 1)
            {
                return "[DEV TEST] Defect photo";
            }

            return "[DEV TEST] Sample photo";
        }

        private static string? GetCarrier(bool shipped)
        {
            if (shipped)
            {
                return "other";
            }

            return null;
        }

        private static string? GetTrackingNumber(bool shipped, int index)
        {
            if (shipped)
            {
                return "[DEV TEST] SIMULATED DELIVERY-" + (index + 1);
            }

            return null;
        }

        private static DateTimeOffset? GetEventTime(bool occurred, DateTimeOffset time)
        {
            if (occurred)
            {
                return time;
            }

            return null;
        }
    }
}
