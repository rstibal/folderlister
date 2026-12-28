# Builds FolderLister into .\dist, together with the 7-Zip files it uses.
# Needs the .NET SDK, and 7-Zip installed (https://www.7-zip.org).
param([string]$SevenZipFolder = "$env:ProgramFiles\7-Zip")

$ErrorActionPreference = 'Stop'
$dist = Join-Path $PSScriptRoot 'dist'

foreach ($file in '7z.exe', '7z.dll', 'License.txt') {
    if (-not (Test-Path (Join-Path $SevenZipFolder $file))) {
        throw "$file not found in $SevenZipFolder. Install 7-Zip, or pass -SevenZipFolder."
    }
}

dotnet build (Join-Path $PSScriptRoot 'src\FolderLister.csproj') -c Release -o $dist --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

Copy-Item (Join-Path $SevenZipFolder '7z.exe'), (Join-Path $SevenZipFolder '7z.dll') $dist -Force
Copy-Item (Join-Path $SevenZipFolder 'License.txt') (Join-Path $dist '7-Zip-License.txt') -Force
Write-Host "Built $dist\FolderLister.exe"
