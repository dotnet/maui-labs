#requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Package,
    [Parameter(Mandatory)]
    [string] $DotNetRoot,
    [Parameter(Mandatory)]
    [ValidateSet('net9.0', 'net11.0')]
    [string] $ExpectedFramework,
    [Parameter(Mandatory)]
    [int] $ExpectedRuntimeMajor
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Package = (Resolve-Path -LiteralPath $Package).Path
$DotNetRoot = (Resolve-Path -LiteralPath $DotNetRoot).Path
$dotnet = Join-Path $DotNetRoot $(if ($IsWindows) { 'dotnet.exe' } else { 'dotnet' })
$work = Join-Path ([IO.Path]::GetTempPath()) "cli-runtime-$([Guid]::NewGuid().ToString('N'))"
$names = @(
    'DOTNET_ROOT', 'DOTNET_ROOT_ARM64', 'DOTNET_ROOT_X64', 'DOTNET_ROOT_X86',
    'DOTNET_MULTILEVEL_LOOKUP', 'DOTNET_ROLL_FORWARD', 'DOTNET_ROLL_FORWARD_TO_PRERELEASE',
    'COREHOST_TRACE', 'COREHOST_TRACEFILE', 'DOTNET_HOST_TRACE', 'DOTNET_HOST_TRACEFILE',
    'DOTNET_CLI_HOME', 'NUGET_PACKAGES', 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE',
    'DOTNET_GENERATE_ASPNET_CERTIFICATE'
)
$saved = @{}
foreach ($name in $names) {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}

New-Item -ItemType Directory -Path $work | Out-Null
Push-Location $work
try {
    foreach ($name in $names) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    foreach ($name in @('DOTNET_ROOT', 'DOTNET_ROOT_ARM64', 'DOTNET_ROOT_X64', 'DOTNET_ROOT_X86')) {
        [Environment]::SetEnvironmentVariable($name, $DotNetRoot, 'Process')
    }
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $env:DOTNET_CLI_HOME = $work
    $env:NUGET_PACKAGES = Join-Path $work 'packages'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    & $dotnet --list-runtimes
    if ($LASTEXITCODE -ne 0) { throw "Runtime discovery failed: $LASTEXITCODE" }

    $archive = [IO.Compression.ZipFile]::OpenRead($Package)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('Microsoft.Maui.Cli.nuspec').Open())
        try {
            [xml] $nuspec = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }
    } finally {
        $archive.Dispose()
    }
    $version = $nuspec.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='version']").InnerText
    $source = Join-Path $work 'source'
    New-Item -ItemType Directory -Path $source | Out-Null
    Copy-Item -LiteralPath $Package -Destination $source
    '<configuration><packageSources><clear /><add key="local" value="source" /></packageSources></configuration>' |
        Set-Content -LiteralPath (Join-Path $work 'NuGet.config')
    $tools = Join-Path $work 'tools'
    & $dotnet tool install Microsoft.Maui.Cli --version $version --tool-path $tools --configfile (Join-Path $work 'NuGet.config')
    if ($LASTEXITCODE -ne 0) { throw "Tool install failed: $LASTEXITCODE" }

    $storedPackage = Join-Path $tools ".store/microsoft.maui.cli/$version/microsoft.maui.cli/$version"
    $installed = Join-Path $storedPackage "microsoft.maui.cli.$version.nupkg"
    if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $Package).Hash) {
        throw 'The installed package does not match the supplied package.'
    }
    $trace = Join-Path $work 'host.log'
    $env:COREHOST_TRACE = '1'
    $env:COREHOST_TRACEFILE = $trace
    $env:DOTNET_HOST_TRACE = '1'
    $env:DOTNET_HOST_TRACEFILE = $trace
    $tool = Join-Path $tools $(if ($IsWindows) { 'maui.exe' } else { 'maui' })
    & $tool --version
    $exitCode = $LASTEXITCODE
    Write-Host "RUN_EXIT=$exitCode"
    if ($exitCode -ne 0) { throw "CLI startup failed: $exitCode" }
    $hostLog = Get-Content -LiteralPath $trace -Raw
    $asset = "tools[\\/]$([regex]::Escape($ExpectedFramework))[\\/]any[\\/]maui.dll"
    if ($hostLog -notmatch $asset) { throw "The tool did not select $ExpectedFramework." }
    Write-Host "SELECTED_FRAMEWORK=$ExpectedFramework"
    $runtime = "CoreCLR path = '$([regex]::Escape($DotNetRoot))[\\/]shared[\\/]Microsoft\.NETCore\.App[\\/]$ExpectedRuntimeMajor\.[^\r\n]+"
    if ($hostLog -notmatch $runtime) { throw "The tool did not load runtime $ExpectedRuntimeMajor." }
    Write-Host $Matches[0]
    & $tool devflow --help | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "CLI command initialization failed: $LASTEXITCODE" }
    Write-Host "PASS: $ExpectedFramework starts on runtime $ExpectedRuntimeMajor without a roll-forward environment override."
} finally {
    Pop-Location
    foreach ($name in $names) {
        [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process')
    }
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
