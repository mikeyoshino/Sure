param(
    [switch]$NoSeed
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$environmentFile = Join-Path $root '.env.local'

if (-not (Test-Path $environmentFile)) {
    throw 'Create an ignored .env.local with SURE_DB_PASSWORD, Sure__QuoteSigningKey and Sure__DevelopmentAuth__OtpCode.'
}

$settings = @{}
foreach ($line in Get-Content $environmentFile) {
    if ([string]::IsNullOrWhiteSpace($line) -or $line.StartsWith('#')) {
        continue
    }

    $parts = $line -split '=', 2
    if ($parts.Length -ne 2 -or [string]::IsNullOrWhiteSpace($parts[0])) {
        throw 'The local environment file contains an invalid entry.'
    }

    $settings[$parts[0]] = $parts[1]
}

foreach ($required in @(
    'SURE_DB_PASSWORD',
    'Sure__QuoteSigningKey',
    'Sure__DevelopmentAuth__OtpCode'
)) {
    if (-not $settings.ContainsKey($required) -or
        [string]::IsNullOrWhiteSpace($settings[$required])) {
        throw "The local environment file is missing $required."
    }
}

$port = 55432
if ($settings.ContainsKey('SURE_DB_PORT')) {
    $port = [int]$settings['SURE_DB_PORT']
}

$env:SURE_DB_PASSWORD = $settings['SURE_DB_PASSWORD']
$env:ConnectionStrings__Sure =
    "Host=127.0.0.1;Port=$port;Database=sure;Username=sure;Password=$($settings['SURE_DB_PASSWORD'])"
$env:Sure__QuoteSigningKey = $settings['Sure__QuoteSigningKey']
$env:Sure__DevelopmentAuth__OtpCode = $settings['Sure__DevelopmentAuth__OtpCode']
$env:Sure__DevelopmentAuth__Enabled = 'true'
$env:Sure__PhotoStorageRoot = Join-Path $root '.local\photos'
$env:Sure__RunInspectionWorker = 'true'
$env:Sure__RunPhotoCleanup = 'true'
$env:ASPNETCORE_ENVIRONMENT = 'Development'

if ($NoSeed) {
    $env:Sure__DevelopmentFixtures__SeedOnStartup = 'false'
}
else {
    $env:Sure__DevelopmentFixtures__SeedOnStartup = 'true'
}

$project = Join-Path $root 'src\Sure.Api\Sure.Api.csproj'

Push-Location $root
try {
    docker compose --env-file $environmentFile up -d --wait db
    if ($LASTEXITCODE -ne 0) {
        throw 'Development PostgreSQL did not become healthy.'
    }

    foreach ($context in @('SureDbContext', 'DevelopmentAuthDbContext')) {
        dotnet ef database update --context $context --project $project --startup-project $project
        if ($LASTEXITCODE -ne 0) {
            throw "Migration failed for $context."
        }
    }

    dotnet run --project $project --no-launch-profile --urls https://localhost:7285
    if ($LASTEXITCODE -ne 0) {
        throw 'The development API stopped with an error.'
    }
}
finally {
    Pop-Location
}
