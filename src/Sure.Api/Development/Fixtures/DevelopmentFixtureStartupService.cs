using Npgsql;

namespace Sure.Api.Development.Fixtures
{
    public sealed class DevelopmentFixtureStartupService : IHostedLifecycleService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly ILogger<DevelopmentFixtureStartupService> _logger;
        private Task? _seedTask;

        public DevelopmentFixtureStartupService(
            IServiceScopeFactory scopes,
            IConfiguration configuration,
            IHostEnvironment environment,
            ILogger<DevelopmentFixtureStartupService> logger)
        {
            _scopes = scopes;
            _configuration = configuration;
            _environment = environment;
            _logger = logger;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await SeedOnceAsync(cancellationToken);
        }

        public async Task StartingAsync(CancellationToken cancellationToken)
        {
            await SeedOnceAsync(cancellationToken);
        }

        private Task SeedOnceAsync(CancellationToken cancellationToken)
        {
            if (_seedTask == null)
            {
                _seedTask = SeedCoreAsync(cancellationToken);
            }

            return _seedTask;
        }

        private async Task SeedCoreAsync(CancellationToken cancellationToken)
        {
            if (!_environment.IsDevelopment() ||
                !_configuration.GetValue<bool>("Sure:DevelopmentFixtures:Enabled") ||
                !_configuration.GetValue<bool>("Sure:DevelopmentFixtures:SeedOnStartup"))
            {
                throw new InvalidOperationException(
                    "Development fixture startup requires explicit Development opt-in.");
            }

            string? connectionString = _configuration.GetConnectionString("Sure");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                _logger.LogError(
                    "Development fixture startup requires ConnectionStrings:Sure.");
                throw new InvalidOperationException(
                    "Development fixture startup requires ConnectionStrings:Sure.");
            }

            try
            {
                NpgsqlConnectionStringBuilder connection =
                    new NpgsqlConnectionStringBuilder(connectionString);
                if (string.IsNullOrWhiteSpace(connection.Host) ||
                    string.IsNullOrWhiteSpace(connection.Database))
                {
                    throw new ArgumentException("Missing database or host.");
                }
            }
            catch (ArgumentException)
            {
                _logger.LogError(
                    "Development fixture startup requires a valid ConnectionStrings:Sure.");
                throw new InvalidOperationException(
                    "Development fixture startup requires a valid ConnectionStrings:Sure.");
            }

            if (string.IsNullOrWhiteSpace(
                    _configuration["Sure:PhotoStorageRoot"]))
            {
                _logger.LogError(
                    "Development fixture startup requires Sure:PhotoStorageRoot.");
                throw new InvalidOperationException(
                    "Development fixture startup requires Sure:PhotoStorageRoot.");
            }

            try
            {
                await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DevelopmentFixtureSeeder>()
                    .SeedAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "Development fixture startup failed; {ErrorType}.",
                    exception.GetType().Name);
                throw;
            }
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StartedAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StoppingAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StoppedAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
