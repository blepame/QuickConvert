# Собирает архив для скачивания: dist\QuickConvert-<версия>-win-x64.zip
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not (Test-Path 'Converters\ffmpeg.exe')) {
    throw 'Put ffmpeg.exe into the Converters folder first (see README.md).'
}

$version = ([xml](Get-Content 'QuickConvert.csproj')).Project.PropertyGroup.Version |
    Where-Object { $_ }
$name = "QuickConvert-$version-win-x64"
$folder = Join-Path 'dist' 'QuickConvert'

if (Test-Path 'dist') { Remove-Item 'dist' -Recurse -Force }

dotnet publish -c Release -r win-x64 --self-contained --nologo -v quiet `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o $folder
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

Copy-Item 'THIRD-PARTY-NOTICES.md' $folder
Compress-Archive -Path $folder -DestinationPath "dist\$name.zip"
Get-Item "dist\$name.zip" | Select-Object Name, Length
