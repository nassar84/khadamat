# ==============================================================================
# Script: publish_huawei.ps1
# Description: Uploads Khadamat (خدماوي) AAB or APK to Huawei AppGallery Connect
#              via the official Publishing API v2 (OBS upload flow).
#
# Prerequisites:
#   1. Create the app once in AppGallery Connect Console (My apps -> New app)
#      with Package name: com.nassar84.khadamawy
#   2. Create a Connect API client (Users and permissions -> API key ->
#      Connect API -> Create) with Project = N/A and Administrator/Operations role.
#   3. Set environment variables (do NOT commit secrets to git):
#        $env:HUAWEI_CLIENT_ID     = "<your_client_id>"
#        $env:HUAWEI_CLIENT_SECRET = "<your_client_secret>"
#        $env:HUAWEI_APP_ID        = "<optional_app_id>"
#
# Usage:
#   # Upload AAB to draft only (recommended for first release):
#   powershell -ExecutionPolicy Bypass -File .\publish_huawei.ps1
#
#   # Upload AAB and submit for review:
#   powershell -ExecutionPolicy Bypass -File .\publish_huawei.ps1 -Submit
#
#   # Upload APK instead of AAB:
#   powershell -ExecutionPolicy Bypass -File .\publish_huawei.ps1 -PackageType apk
# ==============================================================================

param(
    [ValidateSet("aab", "apk")]
    [string]$PackageType = "aab",
    [string]$PackagePath = "",
    [string]$AppId = $env:HUAWEI_APP_ID,
    [string]$ClientId = $env:HUAWEI_CLIENT_ID,
    [string]$ClientSecret = $env:HUAWEI_CLIENT_SECRET,
    [string]$PackageName = "com.nassar84.khadamawy",
    [ValidateSet(1, 3)]
    [int]$ReleaseType = 1,
    [ValidateSet(0, 1)]
    [int]$ChineseMainlandFlag = 0,
    [switch]$Submit,
    [int]$ParseWaitSeconds = 120
)

$ErrorActionPreference = "Stop"

$baseUrl = "https://connect-api.cloud.huawei.com"

if ([string]::IsNullOrWhiteSpace($ClientId) -or [string]::IsNullOrWhiteSpace($ClientSecret)) {
    Write-Error @"
Missing Huawei Connect API credentials.
Set environment variables first:
  `$env:HUAWEI_CLIENT_ID = '<your_client_id>'
  `$env:HUAWEI_CLIENT_SECRET = '<your_client_secret>'
Optional:
  `$env:HUAWEI_APP_ID = '<your_app_id>'
"@
    exit 1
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
Write-Host " Package : $fileName ($([Math]::Round($fileSize / 1MB, 2)) MB)" -ForegroundColor Cyan
Write-Host " Pkg ID  : $PackageName" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# ------------------------------------------------------------------------------
# Step 1: Obtain OAuth2 Access Token
# ------------------------------------------------------------------------------
Write-Host "[1/5] Obtaining OAuth2 access token..." -ForegroundColor Yellow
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
# Step 2: Resolve App ID if not provided
# ------------------------------------------------------------------------------
if ([string]::IsNullOrWhiteSpace($AppId)) {
    Write-Host "[2/5] Resolving App ID for package '$PackageName'..." -ForegroundColor Yellow
    $appIdUri = "$baseUrl/api/publish/v2/appid-list?packageName=$([Uri]::EscapeDataString($PackageName))"
    $appIdResp = Invoke-RestMethod -Method Get -Uri $appIdUri -Headers $apiHeaders

    if ($appIdResp.ret.code -ne 0) {
        Write-Error "Huawei appid-list failed (code $($appIdResp.ret.code)): $($appIdResp.ret.msg)"
        exit 1
    }

    if (-not $appIdResp.appids -or $appIdResp.appids.Count -eq 0) {
        Write-Error "No App ID found in AppGallery Connect for package '$PackageName'. Create the app in the console first."
        exit 1
    }

    $AppId = $appIdResp.appids[0].value
    Write-Host "      Resolved App ID: $AppId" -ForegroundColor Green
}
else {
    Write-Host "[2/5] Using provided App ID: $AppId" -ForegroundColor Green
}

# ------------------------------------------------------------------------------
# Step 3: Request OBS Upload URL
# ------------------------------------------------------------------------------
Write-Host "[3/5] Requesting OBS upload URL..." -ForegroundColor Yellow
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
# Step 4: Upload Binary via HTTP PUT to OBS
# ------------------------------------------------------------------------------
Write-Host "[4/5] Uploading $fileName to Huawei OBS..." -ForegroundColor Yellow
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
# Step 5: Link Uploaded Package to App Version (app-file-info)
# ------------------------------------------------------------------------------
Write-Host "[5/5] Linking package to AppGallery draft (app-file-info)..." -ForegroundColor Yellow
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
# Optional Step 6: Submit App for Review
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
    Write-Host "Draft updated. Review store listing/screenshots in AppGallery Connect Console," -ForegroundColor Cyan
    Write-Host "or re-run with -Submit once ready to send for review." -ForegroundColor Cyan
}
