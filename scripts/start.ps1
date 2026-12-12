Param(
  [switch]$Build
)
Set-Location $PSScriptRoot\..
if (-not (Test-Path .env)) {
    # Fill every empty secret with a random 64-hex value (VAPT F-3/F-4/F-5/F-6/F-2).
    (Get-Content .env.example) | ForEach-Object {
        if ($_ -match '^(POSTGRES_PASSWORD|REDIS_PASSWORD|NATS_TOKEN|JWT_KEY|INTERNAL_TOKEN|MEDIAMTX_API_PASSWORD|MEDIAMTX_PUBLISH_PASSWORD|MEDIAMTX_READ_PASSWORD)=$') {
            $bytes = New-Object byte[] 32
            [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
            "$($Matches[1])=" + (($bytes | ForEach-Object { $_.ToString('x2') }) -join '')
        } else { $_ }
    } | Set-Content .env
}
if ($Build) { docker compose up -d --build } else { docker compose up -d --build }
docker compose ps
