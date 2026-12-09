namespace Sure.Api.Features.Products
{
    public sealed class ProductPhotoCleanupWorker : BackgroundService
    {
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly TimeProvider _clock;
        private readonly ILogger<ProductPhotoCleanupWorker> _logger;

        public ProductPhotoCleanupWorker(
            IConfiguration configuration,
            IHostEnvironment environment,
            IServiceScopeFactory scopeFactory,
            TimeProvider clock,
            ILogger<ProductPhotoCleanupWorker> logger)
        {
            _configuration = configuration;
            _environment = environment;
            _scopeFactory = scopeFactory;
            _clock = clock;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_environment.IsDevelopment() ||
                string.IsNullOrWhiteSpace(_configuration["Sure:PhotoStorageRoot"]) ||
                string.IsNullOrWhiteSpace(_configuration.GetConnectionString("Sure")))
            {
                return;
            }

            using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromHours(1), _clock);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    try
                    {
                        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                        PhotoOrphanReconciler reconciler = scope.ServiceProvider
                            .GetRequiredService<PhotoOrphanReconciler>();
                        await reconciler.ReconcileAsync(stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to reconcile immutable product photos.");
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
        }
    }
}
