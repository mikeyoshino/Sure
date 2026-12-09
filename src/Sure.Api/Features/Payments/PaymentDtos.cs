namespace Sure.Api.Features.Payments
{
    public sealed class CreatePaymentRequest
    {
        public string? Method { get; set; }
    }

    public sealed class PaymentSummaryResponse
    {
        public Guid Id { get; }
        public string Method { get; }
        public string Status { get; }
        public long AmountMinor { get; }
        public string Currency { get; }
        public DateTimeOffset? PaidAt { get; }
        public DateTimeOffset? AppliedAt { get; }
        public DateTimeOffset? RefundedAt { get; }

        public PaymentSummaryResponse(Guid id, string method, string status, long amountMinor,
            string currency, DateTimeOffset? paidAt, DateTimeOffset? appliedAt, DateTimeOffset? refundedAt)
        {
            Id = id;
            Method = method;
            Status = status;
            AmountMinor = amountMinor;
            Currency = currency;
            PaidAt = paidAt;
            AppliedAt = appliedAt;
            RefundedAt = refundedAt;
        }
    }

    public sealed class PaymentNextActionResponse
    {
        public string Type { get; }
        public string Url { get; }
        public DateTimeOffset ExpiresAt { get; }

        public PaymentNextActionResponse(string url, DateTimeOffset expiresAt)
        {
            Type = "redirect";
            Url = url;
            ExpiresAt = expiresAt;
        }
    }

    public sealed class PaymentActionResponse
    {
        public PaymentSummaryResponse Payment { get; }
        public PaymentNextActionResponse? NextAction { get; }
        public int? RetryAfterSeconds { get; }

        public PaymentActionResponse(PaymentSummaryResponse payment,
            PaymentNextActionResponse? nextAction, int? retryAfterSeconds)
        {
            Payment = payment;
            NextAction = nextAction;
            RetryAfterSeconds = retryAfterSeconds;
        }
    }

    public sealed class PaymentCreateResult
    {
        public PaymentActionResponse Response { get; }
        public int StatusCode { get; }

        public PaymentCreateResult(PaymentActionResponse response, int statusCode)
        {
            Response = response;
            StatusCode = statusCode;
        }
    }

    public sealed class WebhookReceiptResponse
    {
        public bool Received { get; } = true;
    }
}
