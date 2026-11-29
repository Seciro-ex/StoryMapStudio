<#
.SYNOPSIS
    Собирает готовый к раздаче архив Story Map Studio: dist\StoryMapStudio-<версия>-win-x64.zip

.DESCRIPTION
    По умолчанию — один самодостаточный StoryMapStudio.exe (.NET встроен, у получателя ничего ставить не нужно, ~70 МБ).
    С -FrameworkDependent — маленький exe (~2 МБ), но у получателя должен стоять .NET 9 Desktop Runtime.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
    powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -FrameworkDependent
#>
param([switch]$FrameworkDependent)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$appProj = Join-Path $root 'src\StoryMapStudio.App\StoryMapStudio.App.csproj'
$version = ([xml](Get-Content $appProj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { $version = '0.0.0' }

$kind = if ($FrameworkDependent) { 'win-x64-net9' } else { 'win-x64' }
$out = Join-Path $root "dist\publish-$kind"
$zip = Join-Path $root "dist\StoryMapStudio-$version-$kind.zip"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $root 'dist') | Out-Null

Write-Host "Story Map Studio $version ($kind)"
$pubArgs = @('publish', $appProj, '-c', 'Release', '-r', 'win-x64', '-o', $out, '-p:PublishSingleFile=true', '-p:DebugType=none')
if ($FrameworkDependent) { $pubArgs += '--self-contained', 'false' }
else { $pubArgs += '--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true' }
& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish завершился с кодом $LASTEXITCODE" }

# Понятное имя exe и документация рядом.
Move-Item (Join-Path $out 'StoryMapStudio.App.exe') (Join-Path $out 'StoryMapStudio.exe') -Force
Get-ChildItem $out -Filter *.pdb | Remove-Item -Force
foreach ($f in 'README.md', 'CHANGELOG.md', 'LICENSE') {
    if (Test-Path (Join-Path $root $f)) { Copy-Item (Join-Path $root $f) $out }
}

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Готово: $zip ($size МБ)"
