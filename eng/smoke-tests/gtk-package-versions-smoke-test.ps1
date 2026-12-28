param(
    [Parameter(Mandatory)] [string]$CorePackage,
    [Parameter(Mandatory)] [string]$EssentialsPackage,
    [Parameter(Mandatory)] [string]$ArtifactsDirectory,
    [string]$DotNetSdkPath
)

$ErrorActionPreference = 'Stop'
$packageId = 'Microsoft.Maui.Platforms.Linux.Gtk4'
$essentialsId = "$packageId.Essentials"
$old = '0.1.0-preview.probe.1'
$new = '0.1.0-preview.probe.2'
$dotnetPrefix = @()
if ($DotNetSdkPath) { $dotnetPrefix = @(Join-Path $DotNetSdkPath 'dotnet.dll') }

# Copy the real build assets and compile assemblies into an otherwise dependency-free local feed.
function New-ProbePackage($source, $id, $version, [bool]$current, $dependency) {
    $from = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $source).Path)
    try {
        $to = [IO.Compression.ZipFile]::Open((Join-Path $feed "$id.$version.nupkg"), 'Create')
        try {
            $manifest = $to.CreateEntry("$id.nuspec")
            $writer = [IO.StreamWriter]::new($manifest.Open())
            try {
                $writer.Write("<package><metadata><id>$id</id><version>$version</version><authors>Test</authors><description>GTK version probe</description>$dependency</metadata></package>")
            }
            finally { $writer.Dispose() }
            foreach ($entry in $from.Entries) {
                if ($entry.FullName -eq "lib/net11.0/$id.dll" -or
                    ($current -and $entry.Name -and $entry.FullName -like 'buildTransitive/*')) {
                    $inputStream = $entry.Open()
                    try {
                        $outputStream = $to.CreateEntry($entry.FullName).Open()
                        try { $inputStream.CopyTo($outputStream) }
                        finally { $outputStream.Dispose() }
                    }
                    finally { $inputStream.Dispose() }
                }
            }
        }
        finally { $to.Dispose() }
    }
    finally { $from.Dispose() }
}

$feed = Join-Path $ArtifactsDirectory 'feed'
New-Item -ItemType Directory -Path $feed | Out-Null
foreach ($file in @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props')) {
    '<Project />' | Set-Content (Join-Path $ArtifactsDirectory $file)
}

New-ProbePackage $CorePackage $packageId $old $false "<dependencies><dependency id='$essentialsId' version='$old' /></dependencies>"
New-ProbePackage $CorePackage $packageId $new $true "<dependencies><dependency id='$essentialsId' version='$new' /></dependencies>"
New-ProbePackage $EssentialsPackage $essentialsId $old $false ''
New-ProbePackage $EssentialsPackage $essentialsId $new $true ''

$cases = @(
    @{ Name = 'matching'; Core = $new; Essentials = $new; Fail = $false },
    @{ Name = 'transitive-essentials'; Core = $new; Essentials = ''; Fail = $false },
    @{ Name = 'standalone-essentials'; Core = ''; Essentials = $new; Fail = $false },
    @{ Name = 'essentials-upgraded'; Core = $old; Essentials = $new; Fail = $true },
    @{ Name = 'core-upgraded'; Core = $new; Essentials = $old; Fail = $true }
)
foreach ($case in $cases) {
    $dir = Join-Path $ArtifactsDirectory $case.Name
    New-Item -ItemType Directory -Path $dir | Out-Null
    $project = Join-Path $dir 'Probe.csproj'
    $core = if ($case.Core) { "<PackageReference Include='$packageId' Version='$($case.Core)' />" }
    $essentials = if ($case.Essentials) { "<PackageReference Include='$essentialsId' Version='$($case.Essentials)' />" }
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework><NoWarn>NU1605</NoWarn></PropertyGroup>
  <ItemGroup>$core$essentials</ItemGroup>
</Project>
"@ | Set-Content $project

    & dotnet @dotnetPrefix restore $project --source $feed --packages (Join-Path $ArtifactsDirectory 'packages') -p:NuGetAudit=false -v:q
    if ($LASTEXITCODE -ne 0) { throw "Restore failed for $($case.Name)" }
    $output = & dotnet @dotnetPrefix msbuild $project -t:ResolvePackageAssets -nologo -v:q 2>&1 | Out-String
    if ($case.Fail ? ($LASTEXITCODE -eq 0 -or $output -notmatch 'MAUIGTK001') : ($LASTEXITCODE -ne 0)) {
        throw "Unexpected package validation result for $($case.Name): $output"
    }
    Write-Host "PASS GTK package versions/$($case.Name)"
}
