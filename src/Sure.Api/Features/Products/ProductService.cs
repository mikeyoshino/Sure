using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Products
{
    public sealed class ProductService : IProductService
    {
        private readonly SureDbContext _db;
        private readonly IConfiguration _configuration;
        private readonly TimeProvider _clock;
        private readonly QuoteAmountsCalculator _calculator;
        private readonly SellerReadinessEvaluator _readiness;
        private readonly IProductPhotoReader _photos;
        private readonly IProductPhotoStorage _storage;
        private readonly DigitalTradingGate _digitalGate;
        private readonly DigitalPayloadProtector _digitalPayloads;

        public ProductService(
            SureDbContext db,
            IConfiguration configuration,
            TimeProvider clock,
            QuoteAmountsCalculator calculator,
            SellerReadinessEvaluator readiness,
            IProductPhotoReader photos,
            IProductPhotoStorage storage,
            DigitalTradingGate? digitalGate = null,
            DigitalPayloadProtector? digitalPayloads = null)
        {
            _db = db;
            _configuration = configuration;
            _clock = clock;
            _calculator = calculator;
            _readiness = readiness;
            _photos = photos;
            _storage = storage;
            _digitalGate = digitalGate ?? new DigitalTradingGate(configuration,
                new UnavailableDigitalKeyWrapper());
            _digitalPayloads = digitalPayloads ?? new DigitalPayloadProtector(
                new UnavailableDigitalKeyWrapper());
        }

        public async Task<ProductListResponse> ListAsync(
            Guid memberId, string? status, int? limit, string? cursor,
            CancellationToken cancellationToken, string? productType = null)
        {
            await GetActiveMemberAsync(memberId, cancellationToken);
            if (status != null &&
                status != "draft" && status != "active" && status != "reserved" &&
                status != "sold" && status != "archived")
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
            if (productType != null && productType != "physical" &&
                productType != "digital")
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            int pageSize = limit ?? 20;
            if (pageSize is < 1 or > 50)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            ProductCursor? position = null;
            if (cursor != null)
            {
                position = GetCursorCodec().Decode(cursor, memberId, status, productType);
            }

            DateTimeOffset cursorAt = position?.CreatedAt ?? default;
            Guid cursorId = position?.Id ?? Guid.Empty;
            bool firstPage = position == null;
            List<Product> products = await _db.Products.FromSqlInterpolated(
                $@"SELECT * FROM products
                   WHERE seller_id = {memberId}
                     AND ({status}::text IS NULL OR status = {status}::text)
                     AND ({productType}::text IS NULL OR product_type = {productType}::text)
                     AND ({firstPage} OR created_at < {cursorAt}
                          OR (created_at = {cursorAt} AND id < {cursorId}))
                   ORDER BY created_at DESC, id DESC
                   LIMIT {pageSize + 1}")
                .AsNoTracking().ToListAsync(cancellationToken);

            bool hasMore = products.Count > pageSize;
            if (hasMore)
            {
                products.RemoveAt(pageSize);
            }

            Guid[] ids = products.Select(product => product.Id).ToArray();
            List<ProductPhoto> covers = await _db.ProductPhotos.AsNoTracking()
                .Where(photo => ids.Contains(photo.ProductId))
                .OrderBy(photo => photo.SortOrder).ToListAsync(cancellationToken);
            List<ProductListItemResponse> items = new List<ProductListItemResponse>();
            foreach (Product product in products)
            {
                ProductPhoto? cover = covers.FirstOrDefault(photo => photo.ProductId == product.Id);
                string? coverUrl = null;
                if (cover != null)
                {
                    coverUrl = _photos.GetReadUrl(cover.StorageKey);
                }

                items.Add(new ProductListItemResponse
                {
                    Id = product.Id,
                    ProductType = product.ProductType,
                    DigitalDetails = await GetDigitalDetailsAsync(product, cancellationToken),
                    Revision = product.Revision,
                    Status = product.Status,
                    Title = product.Title,
                    CoverPhotoUrl = coverUrl,
                    ItemPriceMinor = product.ItemPriceMinor,
                    Currency = product.Currency,
                    ShareUrl = MakeShareUrl(product.ShareToken),
                    UpdatedAt = product.UpdatedAt
                });
            }

            string? nextCursor = null;
            if (hasMore)
            {
                Product last = products[^1];
                nextCursor = GetCursorCodec().Encode(memberId, status, last.CreatedAt,
                    last.Id, productType);
            }

            return new ProductListResponse { Items = items.ToArray(), NextCursor = nextCursor };
        }

        public async Task<ProductResponse> CreateAsync(Guid memberId, CancellationToken cancellationToken)
        {
            User seller = await GetActiveMemberAsync(memberId, cancellationToken);
            int hours = _configuration.GetValue<int?>("Sure:InspectionHours") ?? 24;
            if (hours <= 0)
            {
                throw new InvalidOperationException("InspectionHours must be positive.");
            }

            DateTimeOffset now = _clock.GetUtcNow();
            Product product = new Product
            {
                Id = Guid.NewGuid(),
                SellerId = seller.Id,
                Status = "draft",
                Currency = "THB",
                InspectionHours = hours,
                Revision = 1,
                CreatedAt = now,
                UpdatedAt = now
            };
            _db.Products.Add(product);
            await _db.SaveChangesAsync(cancellationToken);
            return await MapProductAsync(product, seller, Array.Empty<ProductPhoto>(), cancellationToken);
        }

        public async Task<ProductResponse> CreateDigitalAsync(
            Guid memberId, CancellationToken cancellationToken)
        {
            _digitalGate.EnsureEnabled();
            User seller = await GetActiveMemberAsync(memberId, cancellationToken);
            int hours = _configuration.GetValue<int?>("Sure:InspectionHours") ?? 24;
            if (hours <= 0)
            {
                throw new InvalidOperationException("InspectionHours must be positive.");
            }
            DateTimeOffset now = _clock.GetUtcNow();
            Product product = new Product
            {
                Id = Guid.NewGuid(), SellerId = seller.Id, ProductType = "digital",
                ShippingFeeMinor = 0, Status = "draft", Currency = "THB",
                InspectionHours = hours, Revision = 1, CreatedAt = now, UpdatedAt = now
            };
            _db.Products.Add(product);
            await _db.SaveChangesAsync(cancellationToken);
            return await MapProductAsync(product, seller, Array.Empty<ProductPhoto>(), cancellationToken);
        }

        public async Task<ProductResponse> GetOwnedAsync(
            Guid memberId, Guid productId, CancellationToken cancellationToken)
        {
            User seller = await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, false, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            return await MapProductAsync(product, seller, photos, cancellationToken);
        }

        public async Task<ProductResponse> UpdateAsync(
            Guid memberId, Guid productId, ProductUpdateRequest request,
            CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            User seller = await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            await EnsureEditableAsync(product, request.ExpectedRevision, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            string targetType = request.ProductType ?? product.ProductType;
            if (targetType == "digital")
            {
                _digitalGate.EnsureEnabled();
            }
            if (targetType != product.ProductType && product.Status != "draft")
            {
                throw new BusinessException(ApiErrorCode.ProductNotEditable);
            }
            if (targetType == "digital" && product.ProductType == "physical" && photos.Count > 0)
            {
                // Remove only draft photo relations; storage cleanup is managed independently.
                _db.ProductPhotos.RemoveRange(photos);
                await _db.SaveChangesAsync(cancellationToken);
                photos.Clear();
            }
            ProductRules.ValidateUpdate(product, request, photos, _calculator,
                BuyerFeeBasisPoints, SellerFeeBasisPoints);
            if (targetType == "digital" && request.DigitalDetails?.GameId != null)
            {
                await EnsureActiveGameAsync(request.DigitalDetails.GameId.Value, cancellationToken);
            }
            if (targetType != product.ProductType)
            {
                product.ProductType = targetType;
                product.DigitalPayloadId = null;
                product.DigitalCategory = null;
                product.GameId = null;
                product.Condition = null;
                product.HasDefects = null;
                product.DefectsDescription = null;
                if (targetType == "physical")
                {
                    product.ShippingFeeMinor = null;
                }
            }

            product.Title = request.Title?.Trim();
            product.Description = request.Description?.Trim();
            product.Condition = request.Condition;
            if (targetType == "digital")
            {
                product.DigitalCategory = request.DigitalDetails!.DigitalCategory;
                product.GameId = request.DigitalDetails.GameId;
            }
            product.HasDefects = request.HasDefects;
            if (string.IsNullOrWhiteSpace(request.DefectsDescription))
            {
                product.DefectsDescription = null;
            }
            else
            {
                product.DefectsDescription = request.DefectsDescription.Trim();
            }
            product.ItemPriceMinor = request.ItemPriceMinor;
            product.ShippingFeeMinor = request.ShippingFeeMinor;
            DateTimeOffset now = _clock.GetUtcNow();
            foreach (ProductPhoto photo in photos)
            {
                bool isDefect = request.DefectPhotoIds.Contains(photo.Id);
                if (photo.IsDefect != isDefect)
                {
                    photo.IsDefect = isDefect;
                    photo.UpdatedAt = now;
                }
            }

            if (product.Status == "active")
            {
                ProductRules.ValidatePublish(product, photos);
            }

            BumpRevision(product, now);
            await _db.SaveChangesAsync(cancellationToken);
            ProductResponse response = await MapProductAsync(product, seller, photos, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }

        public async Task<DigitalDeliveryDraftMutationResponse> SaveDigitalDeliveryAsync(
            Guid memberId, Guid productId, DigitalDeliveryDraftRequest request,
            CancellationToken cancellationToken)
        {
            _digitalGate.EnsureEnabled();
            if (request == null || request.Content == null)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
            if (string.IsNullOrWhiteSpace(request.Content) ||
                Encoding.UTF8.GetByteCount(request.Content) > 8000)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryContentInvalid);
            }
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            if (product.ProductType != "digital")
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryNotApplicable);
            }
            await EnsureEditableAsync(product, request.ExpectedRevision, cancellationToken);
            int version = 1;
            if (product.DigitalPayloadId.HasValue)
            {
                DigitalDeliveryPayload current = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleAsync(item => item.Id == product.DigitalPayloadId &&
                        item.ProductId == product.Id && item.OrderId == null, cancellationToken);
                version = checked(current.PayloadVersion + 1);
            }
            DateTimeOffset now = _clock.GetUtcNow();
            DigitalDeliveryPayload payload = await _digitalPayloads.EncryptAsync(
                Guid.NewGuid(), product.Id, null, version, request.Content, cancellationToken);
            payload.CreatedAt = now;
            _db.DigitalDeliveryPayloads.Add(payload);
            await _db.SaveChangesAsync(cancellationToken);
            product.DigitalPayloadId = payload.Id;
            BumpRevision(product, now);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new DigitalDeliveryDraftMutationResponse
            {
                ProductId = product.Id, Revision = product.Revision,
                DigitalDeliveryDraft = new DigitalDeliveryDraftStatusResponse
                {
                    HasContent = true, PayloadVersion = version, UpdatedAt = now
                }
            };
        }

        public async Task<PhotoMutationResponse> UpdatePhotoAsync(
            Guid memberId, Guid productId, Guid photoId, ProductPhotoUpdateRequest request,
            CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            EnsurePhysical(product);
            await EnsureEditableAsync(product, request.ExpectedRevision, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            ProductPhoto photo = photos.FirstOrDefault(item => item.Id == photoId)
                ?? throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
            string? caption = NormalizeCaption(request.Caption);
            EnsurePhotoReader(photos);
            photo.Caption = caption;
            photo.IsDefect = request.IsDefect;
            if (request.IsDefect)
            {
                product.HasDefects = true;
            }

            if (product.Status == "active")
            {
                ProductRules.ValidatePublish(product, photos);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            photo.UpdatedAt = now;
            BumpRevision(product, now);
            PhotoMutationResponse response = MapMutation(product, photos);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }

        public async Task<PhotoMutationResponse> UploadPhotoAsync(
            Guid memberId, Guid productId, int expectedRevision,
            byte[] bytes, string contentType, string? caption, bool isDefect,
            CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            EnsurePhysical(product);
            await EnsureEditableAsync(product, expectedRevision, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            if (photos.Count >= 6)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoLimitExceeded);
            }

            string? normalizedCaption = NormalizeCaption(caption);
            EnsurePhotoReader(photos);
            if (isDefect && product.Status == "active" &&
                string.IsNullOrWhiteSpace(product.DefectsDescription))
            {
                throw new BusinessException(ApiErrorCode.ProductDefectsInvalid);
            }

            await PhotoStorageLock.AcquireAsync(_db, cancellationToken);
            StoredProductPhoto stored = await _storage.StoreImmutableAsync(
                bytes, contentType, cancellationToken);
            bool commitAttempted = false;
            try
            {
                DateTimeOffset now = _clock.GetUtcNow();
                ProductPhoto photo = new ProductPhoto
                {
                    Id = Guid.NewGuid(),
                    ProductId = product.Id,
                    StorageKey = stored.StorageKey,
                    SortOrder = checked((short)photos.Count),
                    Caption = normalizedCaption,
                    IsDefect = isDefect,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _db.ProductPhotos.Add(photo);
                photos.Add(photo);
                if (isDefect)
                {
                    product.HasDefects = true;
                }

                if (product.Status == "active")
                {
                    ProductRules.ValidatePublish(product, photos);
                }

                BumpRevision(product, now);
                PhotoMutationResponse response = MapMutation(product, photos);
                await _db.SaveChangesAsync(cancellationToken);
                commitAttempted = true;
                await transaction.CommitAsync(cancellationToken);
                return response;
            }
            catch (Exception uploadException)
            {
                if (!commitAttempted)
                {
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                        await _storage.DeleteOrphanAsync(
                            stored.StorageKey, CancellationToken.None);
                    }
                    catch (Exception cleanupException)
                    {
                        throw new AggregateException(
                            "Photo upload failed and orphan cleanup could not be confirmed.",
                            uploadException, cleanupException);
                    }
                }

                throw;
            }
        }

        public async Task<PhotoMutationResponse> ReorderPhotosAsync(
            Guid memberId, Guid productId, ProductPhotoOrderRequest request,
            CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            EnsurePhysical(product);
            await EnsureEditableAsync(product, request.ExpectedRevision, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            if (request.PhotoIds == null || request.PhotoIds.Length != photos.Count ||
                request.PhotoIds.Distinct().Count() != photos.Count ||
                request.PhotoIds.Any(id => !photos.Any(photo => photo.Id == id)))
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoOrderInvalid);
            }

            EnsurePhotoReader(photos);
            if (product.Status == "active")
            {
                ProductRules.ValidatePublish(product, photos);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            for (int index = 0; index < request.PhotoIds.Length; index++)
            {
                ProductPhoto photo = photos.Single(item => item.Id == request.PhotoIds[index]);
                photo.SortOrder = checked((short)index);
                photo.UpdatedAt = now;
            }

            BumpRevision(product, now);
            PhotoMutationResponse response = MapMutation(product, photos);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }

        public async Task<PhotoMutationResponse> DeletePhotoAsync(
            Guid memberId, Guid productId, Guid photoId, int expectedRevision,
            CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            EnsurePhysical(product);
            await EnsureEditableAsync(product, expectedRevision, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            ProductPhoto photo = photos.FirstOrDefault(item => item.Id == photoId)
                ?? throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
            EnsurePhotoReader(photos);
            photos.Remove(photo);
            if (product.Status == "active")
            {
                ProductRules.ValidatePublish(product, photos);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            for (int index = 0; index < photos.Count; index++)
            {
                photos[index].SortOrder = checked((short)index);
                photos[index].UpdatedAt = now;
            }

            _db.ProductPhotos.Remove(photo);
            BumpRevision(product, now);
            PhotoMutationResponse response = MapMutation(product, photos);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }

        public async Task<PublishResponse> PublishAsync(
            Guid memberId, Guid productId, int expectedRevision,
            CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            User seller = await GetActiveMemberAsync(memberId, cancellationToken);
            Product product = await GetOwnedProductAsync(memberId, productId, true, cancellationToken);
            await EnsureEditableAsync(product, expectedRevision, cancellationToken);
            List<ProductPhoto> photos = await LoadPhotosAsync(productId, cancellationToken);
            ProductRules.ValidatePublish(product, photos);
            if (product.ProductType == "digital")
            {
                _digitalGate.EnsureEnabled();
                if (product.GameId.HasValue)
                {
                    await EnsureActiveGameAsync(product.GameId.Value, cancellationToken);
                }
                DigitalDeliveryPayload? current = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == product.DigitalPayloadId &&
                        item.ProductId == product.Id && item.OrderId == null, cancellationToken);
                if (current?.PurgedAt != null || current?.Ciphertext == null)
                {
                    throw new BusinessException(ApiErrorCode.DigitalDeliveryContentRequired);
                }
            }
            EnsurePhotoReader(photos);
            _calculator.Calculate(product.ItemPriceMinor!.Value, product.ShippingFeeMinor!.Value,
                BuyerFeeBasisPoints, SellerFeeBasisPoints);
            if (product.ShareToken == null)
            {
                product.ShareToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            }

            if (product.Status == "draft")
            {
                product.Status = "active";
                product.UpdatedAt = _clock.GetUtcNow();
            }
            string shareUrl = MakeShareUrl(product.ShareToken)!;
            ApiErrorCode? block = await GetCheckoutBlockAsync(seller, cancellationToken);
            int? blockCode = null;
            if (block.HasValue)
            {
                blockCode = (int)block.Value;
            }

            PublishResponse response = new PublishResponse
            {
                ProductId = product.Id,
                Revision = product.Revision,
                Status = product.Status,
                ShareToken = product.ShareToken,
                ShareUrl = shareUrl,
                CanCheckout = block == null,
                CheckoutBlockCode = blockCode
            };
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }

        internal int BuyerFeeBasisPoints
        {
            get
            {
                return _configuration.GetValue<int?>("Sure:Pricing:BuyerFeeBasisPoints") ?? 200;
            }
        }

        internal int SellerFeeBasisPoints
        {
            get
            {
                return _configuration.GetValue<int?>("Sure:Pricing:SellerFeeBasisPoints") ?? 0;
            }
        }

        internal async Task<ApiErrorCode?> GetCheckoutBlockAsync(
            User seller, CancellationToken cancellationToken)
        {
            if (seller.AccountStatus != "active")
            {
                return ApiErrorCode.AccountUnavailable;
            }

            SellerBankAccount? bank = await _db.SellerBankAccounts.AsNoTracking()
                .FirstOrDefaultAsync(account => account.UserId == seller.Id && account.IsActive,
                    cancellationToken);
            SellerReadiness result = _readiness.Evaluate(seller, bank);
            if (!result.CanAcceptPayment)
            {
                return (ApiErrorCode)result.BlockingCodes[0];
            }

            if (GetPaymentMethods().Length == 0)
            {
                return ApiErrorCode.PaymentMethodUnavailable;
            }

            return null;
        }

        internal string[] GetPaymentMethods()
        {
            string[] methods = _configuration.GetSection("Sure:PaymentMethods").Get<string[]>()
                ?? Array.Empty<string>();
            if (methods.Any(method => method != "promptpay" && method != "card"))
            {
                throw new InvalidOperationException("Unsupported configured payment method.");
            }

            return methods;
        }

        internal string MakeShareUrlRequired(string token)
        {
            return MakeShareUrl(token)!;
        }

        internal PhotoResponse[] MapPhotos(IReadOnlyCollection<ProductPhoto> photos)
        {
            return photos.OrderBy(photo => photo.SortOrder).Select(photo => new PhotoResponse
            {
                Id = photo.Id,
                Url = _photos.GetReadUrl(photo.StorageKey),
                SortOrder = photo.SortOrder,
                Caption = photo.Caption,
                IsDefect = photo.IsDefect
            }).ToArray();
        }

        private async Task<ProductResponse> MapProductAsync(
            Product product, User seller, IReadOnlyCollection<ProductPhoto> photos,
            CancellationToken cancellationToken)
        {
            QuoteAmounts? amounts = null;
            if (product.ItemPriceMinor.HasValue && product.ShippingFeeMinor.HasValue)
            {
                amounts = _calculator.Calculate(product.ItemPriceMinor.Value,
                    product.ShippingFeeMinor.Value, BuyerFeeBasisPoints, SellerFeeBasisPoints);
            }

            return new ProductResponse
            {
                Id = product.Id,
                ProductType = product.ProductType,
                DigitalDetails = await GetDigitalDetailsAsync(product, cancellationToken),
                DigitalDeliveryDraft = await GetDraftStatusAsync(product, cancellationToken),
                Revision = product.Revision,
                Status = product.Status,
                Title = product.Title,
                Description = product.Description,
                Condition = product.Condition,
                HasDefects = product.HasDefects,
                DefectsDescription = product.DefectsDescription,
                ItemPriceMinor = product.ItemPriceMinor,
                ShippingFeeMinor = product.ShippingFeeMinor,
                Currency = product.Currency,
                InspectionHours = product.InspectionHours,
                Photos = MapPhotos(photos),
                Amounts = amounts,
                ShareUrl = MakeShareUrl(product.ShareToken),
                Seller = new PublicSellerResponse
                {
                    DisplayName = seller.DisplayName,
                    VerificationStatus = seller.SellerStatus
                },
                CreatedAt = product.CreatedAt,
                UpdatedAt = product.UpdatedAt
            };
        }

        private async Task<DigitalDetailsResponse?> GetDigitalDetailsAsync(
            Product product, CancellationToken cancellationToken)
        {
            if (product.ProductType != "digital")
            {
                return null;
            }
            string? gameName = null;
            if (product.GameId.HasValue)
            {
                gameName = await _db.Games.AsNoTracking().Where(game => game.Id == product.GameId)
                    .Select(game => game.Name).SingleAsync(cancellationToken);
            }
            return new DigitalDetailsResponse
            {
                DigitalCategory = product.DigitalCategory, GameId = product.GameId,
                GameName = gameName
            };
        }

        private async Task<DigitalDeliveryDraftStatusResponse?> GetDraftStatusAsync(
            Product product, CancellationToken cancellationToken)
        {
            if (product.ProductType != "digital")
            {
                return null;
            }
            DigitalDeliveryPayload? payload = null;
            if (product.DigitalPayloadId.HasValue)
            {
                payload = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleAsync(item => item.Id == product.DigitalPayloadId &&
                        item.ProductId == product.Id && item.OrderId == null, cancellationToken);
            }
            return new DigitalDeliveryDraftStatusResponse
            {
                HasContent = payload?.PurgedAt == null && payload?.Ciphertext != null,
                PayloadVersion = payload?.PayloadVersion,
                UpdatedAt = payload?.CreatedAt
            };
        }

        private async Task EnsureActiveGameAsync(Guid gameId, CancellationToken cancellationToken)
        {
            if (!await _db.Games.AsNoTracking().AnyAsync(
                    game => game.Id == gameId && game.Status == "active", cancellationToken))
            {
                throw new BusinessException(ApiErrorCode.GameUnavailable);
            }
        }

        private static void EnsurePhysical(Product product)
        {
            if (product.ProductType == "digital")
            {
                throw new BusinessException(ApiErrorCode.DigitalProductPhotosNotAllowed);
            }
        }

        private PhotoMutationResponse MapMutation(Product product, IReadOnlyCollection<ProductPhoto> photos)
        {
            return new PhotoMutationResponse
            {
                ProductId = product.Id,
                Revision = product.Revision,
                Photos = MapPhotos(photos)
            };
        }

        private void EnsurePhotoReader(IReadOnlyCollection<ProductPhoto> photos)
        {
            foreach (ProductPhoto photo in photos)
            {
                _photos.GetReadUrl(photo.StorageKey);
            }
        }

        private string? MakeShareUrl(string? token)
        {
            if (token == null)
            {
                return null;
            }

            string? baseUrl = _configuration["Sure:PublicBaseUrl"];
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0)
            {
                throw new InvalidOperationException("A trusted HTTPS public URL is required.");
            }

            return new Uri(uri, "/deals/" + Uri.EscapeDataString(token)).AbsoluteUri;
        }

        private ProductCursorCodec GetCursorCodec()
        {
            string? key = _configuration["Sure:QuoteSigningKey"];
            if (string.IsNullOrEmpty(key))
            {
                throw new InvalidOperationException("A quote signing key is required for pagination.");
            }

            return new ProductCursorCodec(key);
        }

        private static string? NormalizeCaption(string? caption)
        {
            string? trimmed = caption?.Trim();
            if (trimmed != null && trimmed.Length > 100)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoCaptionInvalid);
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                return null;
            }

            return trimmed;
        }

        private static void BumpRevision(Product product, DateTimeOffset now)
        {
            product.Revision = checked(product.Revision + 1);
            product.UpdatedAt = now;
        }

        private async Task EnsureEditableAsync(
            Product product, int expectedRevision, CancellationToken cancellationToken)
        {
            bool hasLiveOrder = await _db.Orders.AsNoTracking()
                .AnyAsync(order => order.ProductId == product.Id && order.Status != "cancelled",
                    cancellationToken);
            ProductRules.ValidateEditable(product, expectedRevision, hasLiveOrder);
        }

        private async Task<User> GetActiveMemberAsync(Guid memberId, CancellationToken cancellationToken)
        {
            User member = await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(user => user.Id == memberId, cancellationToken)
                ?? throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            if (member.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            return member;
        }

        private async Task<Product> GetOwnedProductAsync(
            Guid memberId, Guid productId, bool lockRow, CancellationToken cancellationToken)
        {
            IQueryable<Product> query;
            if (lockRow)
            {
                query = _db.Products.FromSqlInterpolated(
                    $"SELECT * FROM products WHERE id = {productId} AND seller_id = {memberId} FOR UPDATE");
            }
            else
            {
                query = _db.Products.AsNoTracking()
                    .Where(product => product.Id == productId && product.SellerId == memberId);
            }

            return await query.SingleOrDefaultAsync(cancellationToken)
                ?? throw new BusinessException(ApiErrorCode.ProductNotFound);
        }

        private async Task<List<ProductPhoto>> LoadPhotosAsync(
            Guid productId, CancellationToken cancellationToken)
        {
            return await _db.ProductPhotos.Where(photo => photo.ProductId == productId)
                .OrderBy(photo => photo.SortOrder).ToListAsync(cancellationToken);
        }
    }
}
