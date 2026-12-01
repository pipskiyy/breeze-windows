# Breeze for Windows — Build & Publish Script
param(
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

Write-Host "=== Building Breeze for Panasonic AC (Windows x64) ===" -ForegroundColor Cyan

if ($SelfContained) {
    Write-Host "Mode: Self-Contained (tanpa perlu install .NET 8 Runtime)" -ForegroundColor Yellow
    dotnet publish Breeze.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o dist\Breeze-win-x64-standalone
    Write-Host "`nSelesai! Jalankan: dist\Breeze-win-x64-standalone\Breeze.exe" -ForegroundColor Green
} else {
    Write-Host "Mode: Ringan / Framework-Dependent (.NET 8 Desktop Runtime)" -ForegroundColor Yellow
    dotnet publish Breeze.csproj -c Release -r win-x64 --self-contained false -o dist\Breeze-win-x64
    Write-Host "`nSelesai! Jalankan: dist\Breeze-win-x64\Breeze.exe" -ForegroundColor Green
}
