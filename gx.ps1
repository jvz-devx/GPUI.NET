# The file-based dev loop needs the pinned SDK before it can start.
$ErrorActionPreference = 'Stop'
$gxArgs = @($args)
if ($gxArgs.Count -and $gxArgs[0] -eq 'preview') { $env:GPX_PREVIEW_CWD = $PWD.Path }
Push-Location -LiteralPath $PSScriptRoot
try {
    $pin = (Get-Content -LiteralPath global.json -Raw | ConvertFrom-Json).sdk.version
    $install = Join-Path $PSScriptRoot ".tools/dotnet-sdk-$pin"
    $dotnet = Join-Path $install 'dotnet.exe'
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.cache/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.cache/nuget'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $PSScriptRoot '.cache/nuget-http'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    $env:UseSharedCompilation = 'false'
    if (!(Test-Path -LiteralPath $dotnet)) {
        $system = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($system -and ((& $system.Source --list-sdks) -match ('^' + [regex]::Escape($pin) + ' '))) {
            $dotnet = $system.Source
        } elseif ($gxArgs.Count -gt 0 -and $gxArgs[0] -eq 'bootstrap') {
            # Pinned Microsoft .NET 11 release metadata, SDK 11.0.100, win-x64 ZIP.
            if ($pin -ne '11.0.100') { throw 'Update the Windows SDK archive pin for the version in global.json.' }
            $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
            if ($arch -ne 'AMD64') { throw 'The Windows SDK archive is pinned for x64.' }
            $drive = [System.IO.DriveInfo]::new([System.IO.Path]::GetPathRoot($PSScriptRoot))
            $minimumGiB = 30
            if ($null -ne $env:GPX_MIN_FREE_GIB -and
                (!([int]::TryParse($env:GPX_MIN_FREE_GIB, [Globalization.NumberStyles]::None, [Globalization.CultureInfo]::InvariantCulture, [ref]$minimumGiB)) -or $minimumGiB -lt 10)) {
                throw 'GPX_MIN_FREE_GIB must be an integer of at least 10 GiB.'
            }
            if ($drive.AvailableFreeSpace -lt ($minimumGiB * 1GB)) { throw "SDK bootstrap needs $minimumGiB GiB free on the checkout volume." }
            $hash = '5cdd9122c84873f090038548ebe8a4786e5c50a6b1b9792ca2c6dab82fd74a0d7f1d6cdf59e7dcd25e4903dd44f37af5d7ed73ecd3bca4d0cce948b5572452c3'
            $stage = Join-Path $PSScriptRoot ('.tools/sdk-stage-' + [guid]::NewGuid())
            $null = [System.IO.Directory]::CreateDirectory($stage)
            try {
                $zip = Join-Path $stage 'sdk.zip'
                Invoke-WebRequest -UseBasicParsing -Uri "https://builds.dotnet.microsoft.com/dotnet/Sdk/$pin/dotnet-sdk-$pin-win-x64.zip" -OutFile $zip
                if ((Get-FileHash -LiteralPath $zip -Algorithm SHA512).Hash -ne $hash) { throw 'SDK archive SHA-512 mismatch.' }
                $expanded = Join-Path $stage 'sdk'
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                [System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $expanded)
                [System.IO.Directory]::Move($expanded, $install)
            } finally { Remove-Item -LiteralPath $stage -Recurse -Force }
        } else { throw "SDK $pin is required. Run .\gx.cmd bootstrap." }
    }
    $env:DOTNET_ROOT = Split-Path -Parent $dotnet
    $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    & $dotnet run --file scripts/gx.cs -- @gxArgs
    $rc = $LASTEXITCODE
} finally { Pop-Location }
exit $rc
