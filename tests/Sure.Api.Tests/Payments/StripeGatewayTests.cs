using System.Net;
using System.Security.Cryptography;
using System.Text;
using Sure.Api.Contracts;
using Sure.Api.Features.Payments;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Payments
{
    public sealed class StripeGatewayTests
    {
        [Theory]
        [InlineData("requires_payment_method", true)]
        [InlineData("canceled", true)]
        [InlineData("processing", false)]
        public async Task GetSessionAsync_WhenCompletedUnpaid_RequiresTerminalPaymentIntent(
            string intentStatus, bool expectedFailure)
        {
            FakeHandler handler = new FakeHandler(request =>
            {
                string json = UnpaidCompletedSession(intentStatus);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            });
            StripeGateway gateway = new StripeGateway(new HttpClient(handler),
                "sk_test_dummy", false, "https://sure.example/success", "https://sure.example/cancel");

            StripeSession session = await gateway.GetSessionAsync("cs_test", CancellationToken.None);

            Assert.Equal(expectedFailure, session.ConfirmedFailure);
        }

        [Fact]
        public async Task SignedAsyncFailure_WhenProviderIntentIsTerminal_ClosesAttemptWithoutReceipt()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string body = """
                {"id":"evt_failed","type":"checkout.session.async_payment_failed",
                "api_version":"2024-06-20","livemode":false,"created":1234567890,
                "data":{"object":{"id":"cs_test","object":"checkout.session"}}}
                """;
            byte[] raw = Encoding.UTF8.GetBytes(body);
            long timestamp = now.ToUnixTimeSeconds();
            byte[] signed = Encoding.UTF8.GetBytes(timestamp + "." + body);
            string signature = "t=" + timestamp + ",v1=" +
                Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_test"), signed));
            StripeWebhookVerifier verifier = new StripeWebhookVerifier(
                "whsec_test", false, TimeProvider.System);
            StripeWebhookEvent stripeEvent = verifier.Verify(raw, signature);
            FakeHandler handler = new FakeHandler(request =>
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        UnpaidCompletedSession("requires_payment_method"),
                        Encoding.UTF8, "application/json")
                });
            });
            StripeGateway gateway = new StripeGateway(new HttpClient(handler),
                "sk_test_dummy", false, "https://sure.example/success", "https://sure.example/cancel");
            StripeSession session = await gateway.GetSessionAsync(
                stripeEvent.ObjectId, CancellationToken.None);
            Guid orderId = Guid.Parse("00000000-0000-0000-0000-000000000002");
            Payment payment = new Payment
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
                OrderId = orderId,
                Method = "card",
                Currency = "THB",
                AmountMinor = 1000,
                ProviderPaymentId = stripeEvent.ObjectId,
                Status = "pending"
            };
            Order order = new Order { Id = orderId, Status = "awaiting_payment" };
            Product product = new Product { Status = "reserved" };

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, now);

            Assert.Equal("checkout.session.async_payment_failed", stripeEvent.Type);
            Assert.Equal("failed", payment.Status);
            Assert.Null(payment.PaidAt);
            Assert.Null(payment.AppliedAt);
        }

        private static string UnpaidCompletedSession(string intentStatus)
        {
            return """
                {"id":"cs_test","object":"checkout.session","mode":"payment","livemode":false,
                "payment_status":"unpaid","status":"complete","amount_total":1000,"currency":"thb",
                "expires_at":1764633600,
                "metadata":{"paymentId":"00000000-0000-0000-0000-000000000001",
                "orderId":"00000000-0000-0000-0000-000000000002","method":"card"},
                "payment_intent":{"status":"REPLACE","currency":"thb","amount_received":0}}
                """.Replace("REPLACE", intentStatus, StringComparison.Ordinal);
        }

        [Fact]
        public async Task CreateSessionAsync_UsesStableProviderKeyAndServerOnlyReturnUrls()
        {
            string? captured = null;
            string? key = null;
            FakeHandler handler = new FakeHandler(async request =>
            {
                captured = await request.Content!.ReadAsStringAsync();
                key = request.Headers.GetValues("Idempotency-Key").Single();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"id":"cs_test","object":"checkout.session","mode":"payment","livemode":false,"payment_status":"unpaid","status":"open","amount_total":100,"currency":"thb","url":"https://checkout.stripe.com/c/test","expires_at":1764633600,"metadata":{"paymentId":"00000000-0000-0000-0000-000000000001","orderId":"00000000-0000-0000-0000-000000000002","method":"card"}}""",
                        Encoding.UTF8, "application/json")
                };
            });
            StripeGateway gateway = new StripeGateway(new HttpClient(handler),
                "sk_test_dummy", false, "https://sure.example/success", "https://sure.example/cancel");
            Payment payment = new Payment
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
                OrderId = Guid.Parse("00000000-0000-0000-0000-000000000002"),
                Method = "card",
                AmountMinor = 100,
                Currency = "THB"
            };

            StripeSession session = await gateway.CreateSessionAsync(payment,
                DateTimeOffset.FromUnixTimeSeconds(1764633600), CancellationToken.None);

            Assert.Equal("cs_test", session.Id);
            Assert.Equal("sure:checkout:00000000000000000000000000000001", key);
            Assert.Contains("success_url=", captured);
            Assert.Contains("https%3A%2F%2Fsure.example%2Fsuccess", captured);
            Assert.Contains("payment_method_types%5B0%5D=card", captured);
            Assert.Contains("expires_at=1764633600", captured);
        }

        [Fact]
        public async Task GetSessionForRefundAsync_WhenAnotherRefundIsPending_DoesNotVerifyFullRefund()
        {
            FakeHandler handler = new FakeHandler(request =>
            {
                string path = request.RequestUri!.PathAndQuery;
                string json;
                if (path.Contains("/refunds/re_test", StringComparison.Ordinal))
                {
                    json = """{"id":"re_test","payment_intent":"pi_test","amount":70,"currency":"thb","status":"succeeded"}""";
                }
                else if (path.Contains("/checkout/sessions?payment_intent=", StringComparison.Ordinal))
                {
                    json = """{"data":[{"id":"cs_test"}]}""";
                }
                else if (path.Contains("/checkout/sessions/cs_test", StringComparison.Ordinal))
                {
                    json = """{"id":"cs_test","object":"checkout.session","mode":"payment","livemode":false,"payment_status":"paid","status":"complete","amount_total":100,"currency":"thb","expires_at":1764633600,"metadata":{"paymentId":"00000000-0000-0000-0000-000000000001","orderId":"00000000-0000-0000-0000-000000000002","method":"card"},"payment_intent":{"status":"succeeded","currency":"thb","amount_received":100,"latest_charge":{"amount_refunded":100}}}""";
                }
                else if (path.Contains("/refunds?payment_intent=", StringComparison.Ordinal))
                {
                    json = """{"has_more":false,"data":[{"amount":70,"status":"succeeded"},{"amount":30,"status":"pending"}]}""";
                }
                else
                {
                    throw new InvalidOperationException("Unexpected Stripe path.");
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            });
            StripeGateway gateway = new StripeGateway(new HttpClient(handler),
                "sk_test_dummy", false, "https://sure.example/success", "https://sure.example/cancel");

            StripeSession result = await gateway.GetSessionForRefundAsync("re_test", CancellationToken.None);

            Assert.False(result.VerifiedFullRefund);
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handle;

            public FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle)
            {
                _handle = handle;
            }

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return await _handle(request);
            }
        }
    }
}
