using Sure.Api.Contracts;
using Sure.Api.Persistence;
using Sure.Api.Features.Deals;

namespace Sure.Api.Features.Products
{
    public static class ProductRules
    {
        public static void ValidateEditable(Product product, int expectedRevision, bool hasLiveOrder)
        {
            if (expectedRevision <= 0)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            if (product.Revision != expectedRevision)
            {
                throw new BusinessException(ApiErrorCode.ProductRevisionConflict);
            }

            if ((product.Status != "draft" && product.Status != "active") || hasLiveOrder)
            {
                throw new BusinessException(ApiErrorCode.ProductNotEditable);
            }
        }

        public static void ValidateUpdate(
            Product product,
            ProductUpdateRequest request,
            IReadOnlyCollection<ProductPhoto> photos,
            QuoteAmountsCalculator calculator,
            int buyerFeeBasisPoints = 200,
            int sellerFeeBasisPoints = 0)
        {
            if (request.DefectPhotoIds == null ||
                request.DefectPhotoIds.Length != request.DefectPhotoIds.Distinct().Count())
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            string type = request.ProductType ?? product.ProductType;
            if (type != "physical" && type != "digital")
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
            if (type == "physical" && request.DigitalDetails != null)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
            if (type == "digital")
            {
                if (request.Condition != null)
                {
                    throw new BusinessException(ApiErrorCode.ProductConditionInvalid);
                }
                if (photos.Count != 0 || request.DefectPhotoIds.Length != 0)
                {
                    throw new BusinessException(ApiErrorCode.DigitalProductPhotosNotAllowed);
                }
                if (request.ShippingFeeMinor != 0)
                {
                    throw new BusinessException(ApiErrorCode.ProductPriceInvalid);
                }
                if (request.DigitalDetails == null ||
                    (request.DigitalDetails.DigitalCategory != null &&
                     request.DigitalDetails.DigitalCategory != "game_account" &&
                     request.DigitalDetails.DigitalCategory != "game_item" &&
                     request.DigitalDetails.DigitalCategory != "digital_code") ||
                    (request.DigitalDetails.DigitalCategory == "digital_code" &&
                     request.DigitalDetails.GameId != null))
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
                if (request.HasDefects == true &&
                    string.IsNullOrWhiteSpace(request.DefectsDescription))
                {
                    throw new BusinessException(ApiErrorCode.ProductDefectsInvalid);
                }
            }

            if (request.Title != null && (request.Title.Trim().Length < 1 || request.Title.Trim().Length > 100))
            {
                throw new BusinessException(ApiErrorCode.ProductTitleInvalid);
            }

            if (request.Description != null &&
                (request.Description.Trim().Length < 1 || request.Description.Trim().Length > 1500))
            {
                throw new BusinessException(ApiErrorCode.ProductDescriptionInvalid);
            }

            if (request.Condition != null &&
                request.Condition != "like_new" && request.Condition != "good" && request.Condition != "fair")
            {
                throw new BusinessException(ApiErrorCode.ProductConditionInvalid);
            }

            if (request.DefectsDescription != null && request.DefectsDescription.Trim().Length > 1000)
            {
                throw new BusinessException(ApiErrorCode.ProductDefectsInvalid);
            }

            if (request.HasDefects != true &&
                (!string.IsNullOrWhiteSpace(request.DefectsDescription) || request.DefectPhotoIds.Length != 0))
            {
                throw new BusinessException(ApiErrorCode.ProductDefectsInvalid);
            }

            foreach (Guid photoId in request.DefectPhotoIds)
            {
                if (!photos.Any(photo => photo.Id == photoId))
                {
                    throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
                }
            }

            if (request.ItemPriceMinor.HasValue && request.ItemPriceMinor <= 0 ||
                request.ShippingFeeMinor.HasValue && request.ShippingFeeMinor < 0)
            {
                throw new BusinessException(ApiErrorCode.ProductPriceInvalid);
            }

            if (request.ItemPriceMinor.HasValue && request.ShippingFeeMinor.HasValue)
            {
                calculator.Calculate(request.ItemPriceMinor.Value, request.ShippingFeeMinor.Value,
                    buyerFeeBasisPoints, sellerFeeBasisPoints);
            }
            else if (request.ItemPriceMinor > 9007199254740991 ||
                     request.ShippingFeeMinor > 9007199254740991)
            {
                throw new BusinessException(ApiErrorCode.ProductPriceInvalid);
            }
        }

        public static void ValidatePublish(Product product, IReadOnlyCollection<ProductPhoto> photos)
        {
            if (string.IsNullOrWhiteSpace(product.Title) ||
                string.IsNullOrWhiteSpace(product.Description) ||
                (product.ProductType == "physical" && product.Condition == null) ||
                product.HasDefects == null ||
                product.ItemPriceMinor == null ||
                product.ShippingFeeMinor == null)
            {
                throw new BusinessException(ApiErrorCode.ProductIncomplete);
            }

            if (product.HasDefects == true && string.IsNullOrWhiteSpace(product.DefectsDescription))
            {
                throw new BusinessException(ApiErrorCode.ProductDefectsInvalid);
            }

            if (product.ProductType == "digital")
            {
                if (photos.Count != 0)
                {
                    throw new BusinessException(ApiErrorCode.DigitalProductPhotosNotAllowed);
                }
                if (product.DigitalCategory == null ||
                    (product.DigitalCategory != "digital_code" && product.GameId == null))
                {
                    throw new BusinessException(ApiErrorCode.ProductIncomplete);
                }
                if (product.DigitalPayloadId == null)
                {
                    throw new BusinessException(ApiErrorCode.DigitalDeliveryContentRequired);
                }
                return;
            }

            if (photos.Count == 0)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoRequired);
            }

            if (photos.Count > 6)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoLimitExceeded);
            }

            if (product.HasDefects == true && !photos.Any(photo => photo.IsDefect))
            {
                throw new BusinessException(ApiErrorCode.ProductDefectPhotoRequired);
            }
        }
    }
}
