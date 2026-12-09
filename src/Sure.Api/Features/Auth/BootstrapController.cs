using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Products;

namespace Sure.Api.Features.Auth
{
    [ApiController]
    [AllowAnonymous]
    [Route("api/v1/bootstrap")]
    public sealed class BootstrapController : ControllerBase
    {
        private readonly IAntiforgery _antiforgery;
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly DigitalTradingGate _digitalGate;
        private readonly ILogger<BootstrapController> _logger;

        public BootstrapController(
            IAntiforgery antiforgery,
            IConfiguration configuration,
            IHostEnvironment environment,
            DigitalTradingGate digitalGate,
            ILogger<BootstrapController> logger)
        {
            _antiforgery = antiforgery;
            _configuration = configuration;
            _environment = environment;
            _digitalGate = digitalGate;
            _logger = logger;
        }

        [HttpGet]
        public IActionResult Get()
        {
            try
            {
                BootstrapPolicies policies = new BootstrapPolicies(
                    GetPolicy(
                        "Sure:Policies:Terms:Version",
                        "Sure:Policies:Terms:Url"),
                    GetPolicy(
                        "Sure:Policies:Privacy:Version",
                        "Sure:Policies:Privacy:Url"),
                    GetDealTermsPolicy());
                BootstrapPricing pricing = new BootstrapPricing(
                    _configuration.GetValue<int?>("Sure:Pricing:BuyerFeeBasisPoints") ?? 200,
                    _configuration.GetValue<int?>("Sure:Pricing:SellerFeeBasisPoints") ?? 0,
                    _configuration.GetValue<int?>("Sure:InspectionHours") ?? 24);

                AntiforgeryTokenSet tokens = _antiforgery.GetAndStoreTokens(HttpContext);
                Response.Headers.CacheControl = "no-store";
                bool digitalTradingEnabled =
                    (_environment.IsDevelopment() || _environment.IsEnvironment("Test")) &&
                    _digitalGate.IsEnabled;
                return Ok(new ApiSuccessResponse<BootstrapResponse>(
                    new BootstrapResponse(tokens.RequestToken!, policies, pricing, GetCarriers(),
                        new BootstrapCapabilities(digitalTradingEnabled))));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to issue bootstrap configuration.");
                throw new RequestProcessingException("Failed to issue bootstrap configuration.", ex);
            }
        }

        private PolicyDocument GetPolicy(string versionKey, string urlKey)
        {
            string? version = _configuration[versionKey];
            string? url = _configuration[urlKey];

            if (string.IsNullOrWhiteSpace(version) ||
                string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException(
                    $"A version and immutable HTTPS URL are required for {versionKey} and {urlKey}.");
            }

            return new PolicyDocument(version, url);
        }

        private PolicyDocument GetDealTermsPolicy()
        {
            Sure.Api.Features.Deals.PolicyDocument active =
                DealTermsConfiguration.GetRequired(_configuration);
            return new PolicyDocument(active.Version, active.Url);
        }

        private CarrierResponse[] GetCarriers()
        {
            IConfigurationSection section = _configuration.GetSection("Sure:Carriers");
            if (section.Value != null)
            {
                throw new InvalidOperationException("Sure:Carriers must be a list of supported carriers.");
            }

            List<CarrierResponse> carriers = new List<CarrierResponse>();
            HashSet<string> codes = new HashSet<string>(StringComparer.Ordinal);
            int index = 0;
            foreach (IConfigurationSection entry in section.GetChildren())
            {
                string? code = entry["Code"];
                string? label = entry["Label"];
                string? tracking = entry["DeliveryTrackingSupported"];
                if (entry.Key != index.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
                    entry.Value != null ||
                    code == null ||
                    code.Length > 40 ||
                    !Regex.IsMatch(code, "^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant) ||
                    string.IsNullOrWhiteSpace(label) ||
                    label.Length > 100 ||
                    label != label.Trim() ||
                    !bool.TryParse(tracking, out bool trackingSupported) ||
                    trackingSupported ||
                    !codes.Add(code))
                {
                    throw new InvalidOperationException(
                        "Sure:Carriers requires unique carrier codes, labels and tracking disabled.");
                }

                foreach (IConfigurationSection field in entry.GetChildren())
                {
                    if (field.Key != "Code" &&
                        field.Key != "Label" &&
                        field.Key != "DeliveryTrackingSupported")
                    {
                        throw new InvalidOperationException("Sure:Carriers contains an unsupported field.");
                    }
                }

                carriers.Add(new CarrierResponse(code, label, false));
                index++;
            }

            return carriers.ToArray();
        }
    }
}
