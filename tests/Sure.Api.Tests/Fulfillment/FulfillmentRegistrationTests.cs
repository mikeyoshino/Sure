using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sure.Api.Features.Fulfillment;

namespace Sure.Api.Tests.Fulfillment
{
    public sealed class FulfillmentRegistrationTests
    {
        [Fact]
        public void AddFulfillmentFeature_ByDefault_RegistersServicesWithoutStartingWorker()
        {
            ServiceCollection services = new ServiceCollection();

            services.AddFulfillmentFeature();

            Assert.Single(services, item => item.ServiceType == typeof(IFulfillmentService));
            Assert.Single(services, item => item.ServiceType == typeof(IInspectionExpiryService));
            Assert.DoesNotContain(services, item =>
                item.ServiceType == typeof(IHostedService) &&
                item.ImplementationType == typeof(InspectionExpiryWorker));
        }

        [Fact]
        public void AddFulfillmentFeature_WhenWorkerOptedIn_RegistersInspectionWorkerOnce()
        {
            ServiceCollection services = new ServiceCollection();

            services.AddFulfillmentFeature(runInspectionWorker: true);

            Assert.Single(services, item =>
                item.ServiceType == typeof(IHostedService) &&
                item.ImplementationType == typeof(InspectionExpiryWorker));
            Assert.Single(services, item => item.ServiceType == typeof(IFulfillmentService));
            Assert.Single(services, item => item.ServiceType == typeof(IInspectionExpiryService));
        }
    }
}
