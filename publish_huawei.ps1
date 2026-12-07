# ==============================================================================
# Script: publish_huawei.ps1
# Description: Uploads Khadamat (خدماوي) APK or AAB to Huawei AppGallery Connect
#              via the official Publishing API v2 (OBS upload flow).
#
# Credentials lookup order (first non-empty wins):
#   1. Script parameters: -ClientId / -ClientSecret / -AppId
#   2. Environment variables: HUAWEI_CLIENT_ID / HUAWEI_CLIENT_SECRET / HUAWEI_APP_ID
#   3. Local gitignored file: .huawei.secrets.json (copy from .huawei.secrets.example.json)
#
# Usage:
#   # Upload APK to draft only:
#   powershell -ExecutionPolicy Bypass -File .\publish_huawei.ps1
#
#   # Build fresh APK first, upload, and submit for review:
#   powershell -ExecutionPolicy Bypass -File .\publish_huawei.ps1 -BuildFirst -Submit
#
#   # Upload AAB instead (requires App Signing enabled in AppGallery Connect):
#   powershell -ExecutionPolicy Bypass -File .\publish_huawei.ps1 -PackageType aab -Submit
# ==============================================================================

param(
    [ValidateSet("apk", "aab")]
    [string]$PackageType = "apk",
    [string]$PackagePath = "",
    [string]$AppId = $env:HUAWEI_APP_ID,
    [string]$ClientId = $env:HUAWEI_CLIENT_ID,
    [string]$ClientSecret = $env:HUAWEI_CLIENT_SECRET,
    [string]$PackageName = "com.nassar84.khadamawy",
    [ValidateSet(1, 3)]
    [int]$ReleaseType = 1,
    [ValidateSet(0, 1)]
    [int]$ChineseMainlandFlag = 0,
    [switch]$BuildFirst,
    [switch]$Submit,
    [int]$ParseWaitSeconds = 120
)

$ErrorActionPreference = "Stop"

$baseUrl = "https://connect-api.cloud.huawei.com"
$secretsFile = Join-Path $PSScriptRoot ".huawei.secrets.json"

if (Test-Path $secretsFile -PathType Leaf) {
    try {
        $localSecrets = Get-Content -Path $secretsFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ([string]::IsNullOrWhiteSpace($ClientId) -and $localSecrets.ClientId) {
            $ClientId = [string]$localSecrets.ClientId
        }
        if ([string]::IsNullOrWhiteSpace($ClientSecret) -and $localSecrets.ClientSecret) {
            $ClientSecret = [string]$localSecrets.ClientSecret
        }
        if ([string]::IsNullOrWhiteSpace($AppId) -and $localSecrets.AppId) {
            $AppId = [string]$localSecrets.AppId
        }
    }
    catch {
        Write-Error "Failed to parse ${secretsFile}: $($_.Exception.Message)"
        exit 1
    }
}

if ([string]::IsNullOrWhiteSpace($AppId)) {
    $AppId = "120086739"
}

if ([string]::IsNullOrWhiteSpace($ClientId) -or
    [string]::IsNullOrWhiteSpace($ClientSecret) -or
    $ClientId -like "PUT_YOUR_*" -or
    $ClientSecret -like "PUT_YOUR_*") {
    Write-Error @"
Missing Huawei Connect API credentials.
Option A (recommended local file, gitignored):
  Copy '.huawei.secrets.example.json' to '.huawei.secrets.json' and fill ClientId & ClientSecret.
Option B (environment variables):
  `$env:HUAWEI_CLIENT_ID = '<your_client_id>'
  `$env:HUAWEI_CLIENT_SECRET = '<your_client_secret>'
"@
    exit 1
}

if ($BuildFirst) {
    $buildScript = Join-Path $PSScriptRoot "build_mobile_release.ps1"
    if (-not (Test-Path $buildScript -PathType Leaf)) {
        Write-Error "Build script not found: $buildScript"
        exit 1
    }
    Write-Host "Building release $PackageType via build_mobile_release.ps1..." -ForegroundColor Cyan
    & powershell -ExecutionPolicy Bypass -File $buildScript -Target $PackageType
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Build failed with exit code $LASTEXITCODE"
        exit $LASTEXITCODE
    }
}

if ([string]::IsNullOrWhiteSpace($PackagePath)) {
    $defaultFile = if ($PackageType -eq "aab") { "Khadamawy.aab" } else { "khadamat.apk" }
    $PackagePath = Join-Path $PSScriptRoot $defaultFile
}

if (-not (Test-Path $PackagePath -PathType Leaf)) {
    Write-Error "Package file not found: $PackagePath"
    exit 1
}

$fileItem = Get-Item $PackagePath
$fileName = $fileItem.Name
$fileSize = [long]$fileItem.Length
$fileSha256 = (Get-FileHash -Path $PackagePath -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " Huawei AppGallery Connect Publishing API Upload" -ForegroundColor Cyan
Write-Host " App ID  : $AppId ($PackageName)" -ForegroundColor Cyan
Write-Host " Package : $fileName ($([Math]::Round($fileSize / 1MB, 2)) MB)" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# ------------------------------------------------------------------------------
# Step 1: Obtain OAuth2 Access Token
# ------------------------------------------------------------------------------
Write-Host "[1/4] Obtaining OAuth2 access token..." -ForegroundColor Yellow
$tokenBody = @{
    grant_type    = "client_credentials"
    client_id     = $ClientId
    client_secret = $ClientSecret
} | ConvertTo-Json

$tokenResp = Invoke-RestMethod `
    -Method Post `
    -Uri "$baseUrl/api/oauth2/v1/token" `
    -ContentType "application/json" `
    -Body $tokenBody

if ([string]::IsNullOrWhiteSpace($tokenResp.access_token)) {
    Write-Error "Failed to obtain access_token from Huawei OAuth endpoint."
    exit 1
}

$accessToken = $tokenResp.access_token
$apiHeaders = @{
    "Authorization" = "Bearer $accessToken"
    "client_id"     = $ClientId
}

# ------------------------------------------------------------------------------
# Step 2: Request OBS Upload URL
# ------------------------------------------------------------------------------
Write-Host "[2/4] Requesting OBS upload URL..." -ForegroundColor Yellow
$queryParams = @(
    "appId=$([Uri]::EscapeDataString($AppId))",
    "fileName=$([Uri]::EscapeDataString($fileName))",
    "contentLength=$fileSize",
    "sha256=$fileSha256",
    "releaseType=$ReleaseType",
    "chineseMainlandFlag=$ChineseMainlandFlag"
) -join "&"

$uploadUrlResp = Invoke-RestMethod `
    -Method Get `
    -Uri "$baseUrl/api/publish/v2/upload-url/for-obs?$queryParams" `
    -Headers $apiHeaders

if ($uploadUrlResp.ret.code -ne 0 -or -not $uploadUrlResp.urlInfo) {
    Write-Error "Failed to get OBS upload URL (code $($uploadUrlResp.ret.code)): $($uploadUrlResp.ret.msg)"
    exit 1
}

$obsUrl = $uploadUrlResp.urlInfo.url
$objectId = $uploadUrlResp.urlInfo.objectId
$obsHeaders = $uploadUrlResp.urlInfo.headers

if ([string]::IsNullOrWhiteSpace($obsUrl) -or [string]::IsNullOrWhiteSpace($objectId)) {
    Write-Error "OBS upload response missing url or objectId."
    exit 1
}

# ------------------------------------------------------------------------------
# Step 3: Upload Binary via HTTP PUT to OBS
# ------------------------------------------------------------------------------
Write-Host "[3/4] Uploading $fileName to Huawei OBS..." -ForegroundColor Yellow
Add-Type -AssemblyName System.Net.Http

$httpClient = [System.Net.Http.HttpClient]::new()
$httpClient.Timeout = [TimeSpan]::FromMinutes(20)
$fileStream = [System.IO.File]::OpenRead($PackagePath)

try {
    $streamContent = [System.Net.Http.StreamContent]::new($fileStream)
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Put, $obsUrl)
    $request.Content = $streamContent

    $contentTypeSet = $false
    foreach ($prop in $obsHeaders.PSObject.Properties) {
        $headerName = $prop.Name
        $headerValue = [string]$prop.Value
        if ($headerName -ieq "Content-Type") {
            $streamContent.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse($headerValue)
            $contentTypeSet = $true
        }
        elseif ($headerName -ieq "Host" -or $headerName -ieq "Content-Length") {
            # Managed automatically by HttpClient / StreamContent
            continue
        }
        else {
            [void]$request.Headers.TryAddWithoutValidation($headerName, $headerValue)
        }
    }

    if (-not $contentTypeSet) {
        $streamContent.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse("application/octet-stream")
    }

    $putResponse = $httpClient.SendAsync($request).GetAwaiter().GetResult()
    if (-not $putResponse.IsSuccessStatusCode) {
        $errBody = $putResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        Write-Error "OBS upload failed with HTTP $([int]$putResponse.StatusCode) ($($putResponse.ReasonPhrase)): $errBody"
        exit 1
    }
    Write-Host "      Upload to OBS completed (objectId: $objectId)" -ForegroundColor Green
}
finally {
    $fileStream.Dispose()
    $httpClient.Dispose()
}

# ------------------------------------------------------------------------------
# Step 4: Link Uploaded Package to App Version (app-file-info)
# ------------------------------------------------------------------------------
Write-Host "[4/4] Linking package to AppGallery draft (app-file-info)..." -ForegroundColor Yellow
$fileInfoPayload = @{
    fileType = 5
    files    = @(
        @{
            fileName    = $fileName
            fileDestUrl = $objectId
            size        = $fileSize
        }
    )
} | ConvertTo-Json -Depth 5

$fileInfoHeaders = @{
    "Authorization" = "Bearer $accessToken"
    "client_id"     = $ClientId
    "Content-Type"  = "application/json"
}

$fileInfoUri = "$baseUrl/api/publish/v2/app-file-info?appId=$([Uri]::EscapeDataString($AppId))&releaseType=$ReleaseType"
$fileInfoResp = Invoke-RestMethod `
    -Method Put `
    -Uri $fileInfoUri `
    -Headers $fileInfoHeaders `
    -Body $fileInfoPayload

if ($fileInfoResp.ret.code -ne 0) {
    Write-Error "app-file-info failed (code $($fileInfoResp.ret.code)): $($fileInfoResp.ret.msg)"
    exit 1
}

Write-Host "Package successfully attached to AppGallery draft!" -ForegroundColor Green

# ------------------------------------------------------------------------------
# Optional Step 5: Submit App for Review
# ------------------------------------------------------------------------------
if ($Submit) {
    Write-Host "Waiting $ParseWaitSeconds seconds for Huawei async package parsing..." -ForegroundColor Yellow
    Start-Sleep -Seconds $ParseWaitSeconds

    Write-Host "Submitting app for AppGallery review..." -ForegroundColor Yellow
    $submitUri = "$baseUrl/api/publish/v2/app-submit?appId=$([Uri]::EscapeDataString($AppId))"
    $submitResp = Invoke-RestMethod `
        -Method Post `
        -Uri $submitUri `
        -Headers $fileInfoHeaders `
        -Body "{}"

    if ($submitResp.ret.code -ne 0) {
        Write-Error "app-submit failed (code $($submitResp.ret.code)): $($submitResp.ret.msg)"
        exit 1
    }

    Write-Host "App submitted for Huawei AppGallery review successfully!" -ForegroundColor Green
}
else {
    Write-Host ""
    Write-Host "Draft updated. Review in AppGallery Connect Console or re-run with -Submit." -ForegroundColor Cyan
}
