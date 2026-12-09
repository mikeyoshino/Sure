using Sure.Api.Contracts;
using Sure.Api.Features.Settlement;

namespace Sure.Api.Features.Products
{
    public sealed class DigitalTradingGate
    {
        private readonly IConfiguration _configuration;
        private readonly IDigitalKeyWrapper _keys;
        private readonly ISettlementMoneyInspector? _money;

        public DigitalTradingGate(IConfiguration configuration, IDigitalKeyWrapper keys,
            ISettlementMoneyInspector? money = null)
        {
            _configuration = configuration;
            _keys = keys;
            _money = money;
        }

        public bool IsEnabled
        {
            get
            {
                return bool.TryParse(_configuration["Sure:Capabilities:DigitalTradingEnabled"],
                        out bool enabled) && enabled &&
                    bool.TryParse(_configuration["Sure:Digital:PolicyApproved"],
                        out bool policyApproved) && policyApproved &&
                    bool.TryParse(_configuration["Sure:Digital:PaymentApproved"],
                        out bool paymentApproved) && paymentApproved &&
                    _keys.IsAvailable && _money?.SupportsDurablePayoutHold == true &&
                    _money.SupportsFinalPaymentSessionClosure;
            }
        }

        public void EnsureEnabled()
        {
            if (!IsEnabled)
            {
                throw new BusinessException(ApiErrorCode.DigitalTradingNotEnabled);
            }
        }
    }
}
