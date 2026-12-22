<#
.SYNOPSIS
    Builds Holy Developer and packages the release zip.

.DESCRIPTION
    Produces dist\HolyDeveloper-v<version>.zip containing HolyDeveloper.exe,
    a short README.txt and the license. The version comes from src\HolyDeveloper.csproj.

.EXAMPLE
    .\build.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Join-Path $root "src\HolyDeveloper.csproj"

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw "No <Version> found in $project" }

Write-Host "Building Holy Developer $version ($Configuration)..."
dotnet build $project -c $Configuration -nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

$exe = Join-Path $root "src\bin\$Configuration\net48\HolyDeveloper.exe"
if (-not (Test-Path $exe)) { throw "Expected output not found: $exe" }

$dist = Join-Path $root "dist"
$stage = Join-Path $dist "HolyDeveloper"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

Copy-Item $exe $stage
Copy-Item (Join-Path $root "LICENSE") (Join-Path $stage "LICENSE.txt")

$readme = @"
Holy Developer $version
=======================

Set up a fresh Windows PC in one go: apps at the exact versions you want,
Windows tweaks, and a ready-to-code dev environment.

How to run
----------
1. Extract this folder anywhere (for example to your Desktop or a USB stick).
2. Run HolyDeveloper.exe and allow the administrator prompt.
   Nothing is installed: the exe is the whole program.
3. Tick the apps, tweaks and dev tasks you want, then press Start.

If Windows SmartScreen warns you, choose "More info", then "Run anyway".
The exe is not code-signed; the source code is public on GitHub.

Profiles
--------
Use the save icon in the header to store your picks as HolyDeveloper.profile.json.
Put that file next to HolyDeveloper.exe and it loads automatically next time.

Requirements
------------
Windows 10 (1809 or later) or Windows 11.
winget is installed automatically if it is missing.

Logs are kept in %TEMP%\HolyDeveloper.
"@
Set-Content -Path (Join-Path $stage "README.txt") -Value $readme -Encoding UTF8

$zip = Join-Path $dist "HolyDeveloper-v$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
Write-Host ""
Write-Host "Package: $zip"
Write-Host "SHA-256: $hash"
