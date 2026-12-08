# Builds Vermix as one portable exe.
# Usage:  .\publish.ps1        -> self-tests, then Vermix.exe (+ Versions\Archive\Vermix-<version>.exe)
#                                  A running Vermix is closed and restarted on the new version.
#         .\publish.ps1 -Test  -> builds and self-tests into dist only; nothing is archived or replaced
# Refuses a version that's already archived: raise <Version> in src\Vermix\Vermix.csproj first.
param([switch]$Test)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root "src\Vermix\Vermix.csproj"
$out  = Join-Path $root "dist"
# The x64 SDK; the dotnet on PATH can be the x86 one, which has no SDK on some PCs.
$dotnet = if (Test-Path "$env:ProgramFiles\dotnet\dotnet.exe") { "$env:ProgramFiles\dotnet\dotnet.exe" } else { "dotnet" }

$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$archive = Join-Path $root "Versions\Archive\Vermix-$version.exe"
if (-not $Test -and (Test-Path $archive)) { throw "Version $version is already archived. Raise <Version> in the csproj, then publish again." }

# Compressed: Vermix is opened briefly, so the smaller download beats the extra RAM at start.
& $dotnet publish $proj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $out
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }
Get-ChildItem $out -File | Where-Object { $_.Name -ne "Vermix.exe" } | Remove-Item -Force

$exe = Join-Path $out "Vermix.exe"
$check = [Diagnostics.Process]::Start($exe, "--selftest")
$check.WaitForExit()
if ($check.ExitCode -ne 0) {
    Get-Content (Join-Path $env:TEMP "vermix-selftest.log") | Write-Host -ForegroundColor Red
    throw "Self-test failed; nothing was archived."
}
if ($Test) { Write-Host "Test build $version passed its self-test: $exe" -ForegroundColor Green; return }

New-Item -ItemType Directory -Force (Split-Path $archive) | Out-Null
Copy-Item $exe $archive
Write-Host ("Built Vermix {0} ({1} MB), copy kept in Versions\Archive" -f $version, [math]::Round((Get-Item $exe).Length / 1MB, 1)) -ForegroundColor Green

# A running Vermix only holds settings, saved as they change, so closing it loses nothing.
$top = Join-Path $root "Vermix.exe"
$running = @(Get-Process Vermix -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $top })
foreach ($p in $running) { $p.Kill(); $p.WaitForExit(10000) | Out-Null }
Copy-Item $exe $top
Write-Host "Vermix.exe is now $version." -ForegroundColor Green
if ($running.Count -gt 0) {
    Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = "`"$top`""; CurrentDirectory = $root } | Out-Null
}
