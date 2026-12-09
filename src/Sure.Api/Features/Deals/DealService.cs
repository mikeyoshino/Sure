using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Deals
{
    public sealed class DealService : IDealService
    {
        private readonly SureDbContext _db;
        private readonly ProductService _products;
        private readonly IConfiguration _configuration;
        private readonly QuoteAmountsCalculator _calculator;
        private readonly TimeProvider _clock;
        private readonly DigitalTradingGate _digitalGate;

        public DealService(
            SureDbContext db,
            ProductService products,
            IConfiguration configuration,
            QuoteAmountsCalculator calculator,
            TimeProvider clock, DigitalTradingGate? digitalGate = null)
        {
            _db = db;
            _products = products;
            _configuration = configuration;
            _calculator = calculator;
            _clock = clock;
            _digitalGate = digitalGate ?? new DigitalTradingGate(configuration,
                new UnavailableDigitalKeyWrapper());
        }

        public async Task<DealResponse> GetPublicAsync(
            string shareToken, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(shareToken) || shareToken.Length > 256)
            {
                throw new BusinessException(ApiErrorCode.ProductNotFound);
            }

            await using IDbContextTransaction transaction = await _db.Database
                .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            Product product = await _db.Products.AsNoTracking().SingleOrDefaultAsync(
                item => item.ShareToken == shareToken &&
                    (item.Status == "active" || item.Status == "reserved" || item.Status == "sold"),
                cancellationToken) ?? throw new BusinessException(ApiErrorCode.ProductNotFound);
            User seller = await _db.Users.AsNoTracking()
                .SingleAsync(user => user.Id == product.SellerId, cancellationToken);
            List<ProductPhoto> photos = await _db.ProductPhotos.AsNoTracking()
                .Where(photo => photo.ProductId == product.Id)
                .OrderBy(photo => photo.SortOrder).ToListAsync(cancellationToken);
            ProductRules.ValidatePublish(product, photos);
            DigitalDetailsResponse? digitalDetails = null;
            bool digitalAvailable = true;
            if (product.ProductType == "digital")
            {
                string? gameName = null;
                if (product.GameId.HasValue)
                {
                    Game? game = await _db.Games.AsNoTracking().SingleOrDefaultAsync(
                        item => item.Id == product.GameId, cancellationToken);
                    if (game?.Status != "active")
                    {
                        digitalAvailable = false;
                    }
                    gameName = game?.Name;
                }
                digitalDetails = new DigitalDetailsResponse
                {
                    DigitalCategory = product.DigitalCategory, GameId = product.GameId,
                    GameName = gameName
                };
                DigitalDeliveryPayload? payload = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == product.DigitalPayloadId &&
                        item.ProductId == product.Id && item.OrderId == null, cancellationToken);
                digitalAvailable = digitalAvailable && payload?.Ciphertext != null &&
                    payload.PurgedAt == null;
            }
            PhotoResponse[] publicPhotos = _products.MapPhotos(photos);
            QuoteAmounts amounts = _calculator.Calculate(
                product.ItemPriceMinor!.Value, product.ShippingFeeMinor!.Value,
                _products.BuyerFeeBasisPoints, _products.SellerFeeBasisPoints);
            PolicyDocument dealTerms = DealTermsConfiguration.GetRequired(_configuration);

            ApiErrorCode? block = ApiErrorCode.ProductUnavailable;
            QuoteResponse? quote = null;
            if (product.Status == "active")
            {
                if (product.ProductType == "digital" && !_digitalGate.IsEnabled)
                {
                    block = ApiErrorCode.DigitalTradingNotEnabled;
                }
                else if (product.ProductType == "digital" && !digitalAvailable)
                {
                    block = ApiErrorCode.DigitalDeliveryUnavailable;
                }
                else
                {
                    block = await _products.GetCheckoutBlockAsync(seller, cancellationToken);
                }
                if (block == null)
                {
                    string? key = _configuration["Sure:QuoteSigningKey"];
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        throw new InvalidOperationException("A quote signing key is required.");
                    }

                    DateTimeOffset expiresAt = _clock.GetUtcNow().AddMinutes(5);
                    QuoteTokenPayload payload = new QuoteTokenPayload(
                        product.Id, product.Revision, amounts.ItemPriceMinor,
                        amounts.ShippingFeeMinor, amounts.BuyerFeeMinor, amounts.SellerFeeMinor,
                        amounts.BuyerTotalMinor, amounts.SellerTotalMinor, amounts.Currency,
                        product.InspectionHours, dealTerms.Version, expiresAt);
                    quote = new QuoteResponse
                    {
                        Token = new QuoteTokenSigner(key).Sign(payload),
                        ExpiresAt = expiresAt,
                        AvailablePaymentMethods = _products.GetPaymentMethods()
                    };
                }
            }

            int? checkoutBlockCode = null;
            if (block.HasValue)
            {
                checkoutBlockCode = (int)block.Value;
            }

            DealResponse response = new DealResponse
            {
                ProductId = product.Id,
                Revision = product.Revision,
                Status = product.Status,
                Product = new ProductSnapshotResponse
                {
                    ProductType = product.ProductType,
                    DigitalDetails = digitalDetails,
                    Title = product.Title!,
                    Description = product.Description!,
                    Condition = product.Condition,
                    HasDefects = product.HasDefects!.Value,
                    DefectsDescription = product.DefectsDescription,
                    Seller = new PublicSellerResponse
                    {
                        DisplayName = seller.DisplayName,
                        VerificationStatus = seller.SellerStatus
                    },
                    Photos = publicPhotos
                },
                Amounts = amounts,
                InspectionHours = product.InspectionHours,
                DealTerms = dealTerms,
                CanCheckout = block == null,
                CheckoutBlockCode = checkoutBlockCode,
                Quote = quote
            };
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
    }
}
