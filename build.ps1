# Builds ED Toolbox as one self-contained exe and zips it for a GitHub release.
# Usage (PowerShell, in the repo folder):   .\build.ps1 2.2.40
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = "Stop"

(Get-Content src/App/EDToolbox.csproj) -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>" |
    Set-Content src/App/EDToolbox.csproj

Remove-Item -Recurse -Force publish -ErrorAction SilentlyContinue
dotnet publish src/App -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish/bin

$folder = "publish/ED Toolbox $Version"
New-Item -ItemType Directory -Force $folder | Out-Null
Copy-Item publish/bin/EDToolbox.exe $folder
Compress-Archive -Path $folder -DestinationPath "publish/ED-Toolbox-$Version.zip" -Force
Get-FileHash "publish/ED-Toolbox-$Version.zip" -Algorithm SHA256
Write-Host "Done: publish/ED-Toolbox-$Version.zip"
