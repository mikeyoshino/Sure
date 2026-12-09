$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$asset = Join-Path $root 'src\Sure.Mobile\Resources\Raw\dev-cert.sha256'
$directory = Split-Path -Parent $asset

if (-not (Test-Path $directory)) {
    throw 'Create the Sure.Mobile project before generating its development certificate pin.'
}

$fingerprint = & python -c "import hashlib,ssl; certificate=ssl.get_server_certificate(('localhost',7285)); print(hashlib.sha256(ssl.PEM_cert_to_DER_cert(certificate)).hexdigest().upper())"

if ($LASTEXITCODE -ne 0 -or
    $fingerprint -notmatch '^[A-F0-9]{64}$') {
    throw 'Could not read the public HTTPS certificate from the local Sure API.'
}

Set-Content -Path $asset -Value $fingerprint -NoNewline
Write-Output "Updated the ignored Android development certificate pin at $asset."
