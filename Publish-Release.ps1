$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $version = ([xml](Get-Content RibbonEditor.csproj -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid release version: $version" }
    $output = Join-Path $PSScriptRoot 'bin\releases'
    $stage = Join-Path $output ([guid]::NewGuid().ToString())
    $archive = Join-Path $output "Tekla-Ribbon-Editor-v$version-win-x64.zip"
    dotnet publish RibbonEditor.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:UseSharedCompilation=false -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    $exe = Get-Item (Join-Path $stage 'RibbonEditor.exe')
    if ($exe.VersionInfo.ProductVersion -ne $version) { throw 'Executable version mismatch' }
    Copy-Item README.md $stage
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive)
    Get-FileHash $archive -Algorithm SHA256 | Format-List
}
finally {
    Pop-Location
}
