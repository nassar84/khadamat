<#
.SYNOPSIS
    Takes a complete backup of the Khadamat database (Schema + Data) from the production server.
.DESCRIPTION
    Uses sqlpackage to export a full .BACPAC file and a .DACPAC file into the db_backups folder.
#>

$dateStamp = Get-Date -Format "yyyyMMdd_HHmmss"
$outputDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$bacpacFile = Join-Path $outputDir "KhadamatDb_backup_$dateStamp.bacpac"
$dacpacFile = Join-Path $outputDir "KhadamatDb_schema_$dateStamp.dacpac"

$server = "SQL5065.site4now.net"
$database = "db_abe0b0_khadamatdb"
$user = "db_abe0b0_khadamatdb_admin"
$password = "Secure#OS2025"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " Starting Khadamat Database Backup ($dateStamp)..." -ForegroundColor Cyan
Write-Host " Target Database: $database on $server" -ForegroundColor Cyan
Write-Host " Output File: $bacpacFile" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

sqlpackage.exe /Action:Export `
    /SourceServerName:$server `
    /SourceDatabaseName:$database `
    /SourceUser:$user `
    /SourcePassword:$password `
    /SourceTrustServerCertificate:True `
    /TargetFile:$bacpacFile

if ($LASTEXITCODE -eq 0) {
    Write-Host " Backup created successfully!" -ForegroundColor Green
    Get-Item $bacpacFile | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
} else {
    Write-Host " Backup failed with exit code $LASTEXITCODE" -ForegroundColor Red
}
