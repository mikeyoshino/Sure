using System.Text.Json;
using System.Text.Json.Serialization;
using Sure.Api.Contracts;

namespace Sure.Api.Tests.Contracts
{
    public sealed class ApiResponseTests
    {
        [Fact]
        public void Failure_WhenEnumConverterIsConfigured_UsesNumericCode()
        {
            JsonSerializerOptions options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(new JsonStringEnumConverter());

            string json = JsonSerializer.Serialize(
                new ApiFailureResponse(ApiErrorCode.OtpInvalid),
                options);

            Assert.Equal("{\"success\":false,\"code\":1001}", json);
        }

        [Fact]
        public void Success_WithObjectData_UsesRequiredEnvelope()
        {
            string json = JsonSerializer.Serialize(
                new ApiSuccessResponse<EmptyResponse>(new EmptyResponse()),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));

            Assert.Equal("{\"success\":true,\"data\":{}}", json);
        }

        [Fact]
        public void Success_WithNullData_RejectsMissingObject()
        {
            Assert.Throws<ArgumentNullException>(() =>
            {
                new ApiSuccessResponse<EmptyResponse>(null!);
            });
        }

        [Theory]
        [InlineData(ApiErrorCode.OtpInvalid, 422)]
        [InlineData(ApiErrorCode.OtpExpired, 410)]
        [InlineData(ApiErrorCode.ProductNotFound, 404)]
        [InlineData(ApiErrorCode.PaymentAlreadyApplied, 409)]
        [InlineData(ApiErrorCode.RequestBodyTooLarge, 413)]
        [InlineData(ApiErrorCode.UnexpectedSystemError, 500)]
        public void HttpStatus_WhenKnownCode_ReturnsContractStatus(
            ApiErrorCode code,
            int expectedStatus)
        {
            Assert.Equal(expectedStatus, BusinessErrorHttpStatus.Get(code));
        }

        [Fact]
        public void HttpStatus_EveryErrorCode_HasMappingAndUniqueValue()
        {
            ApiErrorCode[] codes = Enum.GetValues<ApiErrorCode>();

            Assert.Equal(93, codes.Length);
            Assert.Equal(codes.Length, codes.Select(code => (int)code).Distinct().Count());

            foreach (ApiErrorCode code in codes)
            {
                int status = BusinessErrorHttpStatus.Get(code);

                Assert.InRange(status, 400, 500);
            }
        }

        [Theory]
        [InlineData("DigitalDeliveryReauthenticationRequired", 1013, 403)]
        [InlineData("DigitalProductPhotosNotAllowed", 3018, 409)]
        [InlineData("GameNameInvalid", 3101, 422)]
        [InlineData("GameUnavailable", 3102, 409)]
        [InlineData("DigitalTradingNotEnabled", 4012, 409)]
        [InlineData("DigitalDeliveryContentRequired", 6101, 422)]
        [InlineData("DigitalDeliveryContentInvalid", 6102, 422)]
        [InlineData("DigitalDeliveryUnavailable", 6103, 409)]
        [InlineData("DigitalDeliveryNotReady", 6104, 409)]
        [InlineData("DigitalDeliveryRetentionExpired", 6105, 410)]
        [InlineData("DigitalDeliveryNotApplicable", 6106, 409)]
        public void HttpStatus_WhenV13Code_ReturnsContractStatus(string name, int number, int status)
        {
            ApiErrorCode code = Enum.Parse<ApiErrorCode>(name);
            Assert.Equal(number, (int)code);
            Assert.Equal(status, BusinessErrorHttpStatus.Get(code));
        }

        [Fact]
        public void ProcessingException_PreservesOriginalException()
        {
            InvalidOperationException original = new InvalidOperationException("db unavailable");

            RequestProcessingException wrapper = new RequestProcessingException(
                "Failed to process request.",
                original);

            Assert.Same(original, wrapper.InnerException);
        }

        [Fact]
        public void BusinessException_WhenRateLimitedWithoutRetryDelay_RejectsMissingHeaderValue()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                new BusinessException(ApiErrorCode.OtpResendTooSoon);
            });
        }

        [Fact]
        public void BusinessException_WhenNotRateLimited_RejectsRetryDelay()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                new BusinessException(
                    ApiErrorCode.ProductNotFound,
                    TimeSpan.FromSeconds(10));
            });
        }

        [Fact]
        public void BusinessException_WhenSystemCodeIsUsed_RejectsUnloggedSystemFailure()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                new BusinessException(ApiErrorCode.UnexpectedSystemError);
            });
        }

        public sealed class EmptyResponse
        {
        }
    }
}
