namespace Sure.Api.Contracts
{
    public static class BusinessErrorHttpStatus
    {
        public static int Get(ApiErrorCode code)
        {
            switch (code)
            {
                case ApiErrorCode.OtpInvalid:
                case ApiErrorCode.PhoneNumberInvalid:
                case ApiErrorCode.TermsAcceptanceRequired:
                case ApiErrorCode.DisplayNameInvalid:
                case ApiErrorCode.ProductIncomplete:
                case ApiErrorCode.ProductTitleInvalid:
                case ApiErrorCode.ProductDescriptionInvalid:
                case ApiErrorCode.ProductConditionInvalid:
                case ApiErrorCode.ProductDefectsInvalid:
                case ApiErrorCode.ProductPriceInvalid:
                case ApiErrorCode.ProductPhotoRequired:
                case ApiErrorCode.ProductPhotoLimitExceeded:
                case ApiErrorCode.ProductPhotoInvalid:
                case ApiErrorCode.ProductPhotoOrderInvalid:
                case ApiErrorCode.ProductDefectPhotoRequired:
                case ApiErrorCode.ProductPhotoCaptionInvalid:
                case ApiErrorCode.GameNameInvalid:
                case ApiErrorCode.DigitalDeliveryContentRequired:
                case ApiErrorCode.DigitalDeliveryContentInvalid:
                case ApiErrorCode.CannotBuyOwnProduct:
                case ApiErrorCode.QuoteInvalid:
                case ApiErrorCode.AgreementAcceptanceRequired:
                case ApiErrorCode.RecipientNameInvalid:
                case ApiErrorCode.RecipientPhoneInvalid:
                case ApiErrorCode.RecipientAddressInvalid:
                case ApiErrorCode.PaymentMethodUnavailable:
                case ApiErrorCode.PaymentAmountUnsupported:
                case ApiErrorCode.PaymentFailed:
                case ApiErrorCode.ShipmentCarrierInvalid:
                case ApiErrorCode.ShipmentTrackingInvalid:
                case ApiErrorCode.OrderIssueDescriptionInvalid:
                case ApiErrorCode.OrderIssueResolutionInvalid:
                    return 422;

                case ApiErrorCode.OtpExpired:
                case ApiErrorCode.DigitalDeliveryRetentionExpired:
                    return 410;

                case ApiErrorCode.OtpAttemptsExceeded:
                case ApiErrorCode.OtpResendTooSoon:
                case ApiErrorCode.AuthRateLimitExceeded:
                case ApiErrorCode.RateLimitExceeded:
                    return 429;

                case ApiErrorCode.RegistrationTokenInvalid:
                case ApiErrorCode.AuthenticationRequired:
                    return 401;

                case ApiErrorCode.AccountUnavailable:
                case ApiErrorCode.DigitalDeliveryReauthenticationRequired:
                case ApiErrorCode.AccessDenied:
                case ApiErrorCode.CsrfValidationFailed:
                    return 403;

                case ApiErrorCode.ProductNotFound:
                case ApiErrorCode.ProductPhotoNotFound:
                case ApiErrorCode.OrderNotFound:
                case ApiErrorCode.PaymentNotFound:
                case ApiErrorCode.OrderIssueNotFound:
                case ApiErrorCode.RouteNotFound:
                    return 404;

                case ApiErrorCode.PolicyVersionChanged:
                case ApiErrorCode.SellerVerificationRequired:
                case ApiErrorCode.PayoutAccountRequired:
                case ApiErrorCode.PayoutAccountNotVerified:
                case ApiErrorCode.ProductUnavailable:
                case ApiErrorCode.ProductRevisionConflict:
                case ApiErrorCode.ProductNotEditable:
                case ApiErrorCode.DigitalProductPhotosNotAllowed:
                case ApiErrorCode.GameUnavailable:
                case ApiErrorCode.DigitalTradingNotEnabled:
                case ApiErrorCode.DigitalDeliveryUnavailable:
                case ApiErrorCode.DigitalDeliveryNotReady:
                case ApiErrorCode.DigitalDeliveryNotApplicable:
                case ApiErrorCode.QuoteExpired:
                case ApiErrorCode.OrderStateConflict:
                case ApiErrorCode.OrderReservationExpired:
                case ApiErrorCode.ExistingOrderConflict:
                case ApiErrorCode.PaymentAlreadyApplied:
                case ApiErrorCode.PaymentAttemptInProgress:
                case ApiErrorCode.PaymentIdempotencyConflict:
                case ApiErrorCode.PaymentOutcomeUnconfirmed:
                case ApiErrorCode.PaymentAmountMismatch:
                case ApiErrorCode.PaymentRefundNotAllowed:
                case ApiErrorCode.ShipmentAlreadySubmitted:
                case ApiErrorCode.ShipmentDeliveryUnverified:
                case ApiErrorCode.InspectionNotStarted:
                case ApiErrorCode.InspectionPeriodEnded:
                case ApiErrorCode.OrderIssueAlreadyOpen:
                case ApiErrorCode.OrderIssueAlreadyResolved:
                case ApiErrorCode.OrderIssueBlocksRelease:
                case ApiErrorCode.PayoutNotEligible:
                case ApiErrorCode.PayoutAlreadySucceeded:
                case ApiErrorCode.PayoutAttemptInProgress:
                case ApiErrorCode.PayoutOutcomeUnconfirmed:
                case ApiErrorCode.PayoutFailed:
                    return 409;

                case ApiErrorCode.RequestValidationFailed:
                case ApiErrorCode.WebhookSignatureInvalid:
                case ApiErrorCode.IntegrationEventInvalid:
                case ApiErrorCode.IdempotencyKeyRequired:
                    return 400;

                case ApiErrorCode.HttpMethodNotAllowed:
                    return 405;

                case ApiErrorCode.RequestBodyTooLarge:
                    return 413;

                case ApiErrorCode.UnsupportedMediaType:
                    return 415;

                case ApiErrorCode.UnexpectedSystemError:
                    return 500;

                default:
                    throw new ArgumentOutOfRangeException(nameof(code), code, "Unmapped API error code.");
            }
        }
    }
}
