#Requires -Version 5.1
<#
.SYNOPSIS
    Registriert GeminiQuotaMonitor.exe als nativen Google Antigravity Sidecar
    fuer den aktuell angemeldeten Windows-Benutzer.
#>

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $scriptDir "GeminiQuotaMonitor.exe"

if (-not (Test-Path -LiteralPath $exePath)) {
    throw "GeminiQuotaMonitor.exe wurde nicht gefunden unter: $exePath"
}

$sidecarDir = Join-Path $env:USERPROFILE ".gemini\config\sidecars\gemini-quota-monitor"
$sidecarFile = Join-Path $sidecarDir "sidecar.json"

New-Item -ItemType Directory -Path $sidecarDir -Force | Out-Null

$config = [ordered]@{
    command        = (Resolve-Path -LiteralPath $exePath).Path
    args           = @()
    restart_policy = "on-failure"
    description    = "Gemini Quota Monitor Desktop Widget"
}

$json = $config | ConvertTo-Json -Depth 3
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($sidecarFile, $json + [Environment]::NewLine, $utf8NoBom)

Write-Host "Antigravity-Sidecar registriert:"
Write-Host "  Konfiguration : $sidecarFile"
Write-Host "  Anwendung     : $($config.command)"
Write-Host "Antigravity jetzt einmal neu starten, damit der Monitor automatisch mitstartet."
