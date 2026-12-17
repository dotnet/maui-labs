[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PackageDirectory,
    [string[]] $PackageIds = @(
        'Microsoft.Maui.DevFlow.Agent',
        'Microsoft.Maui.DevFlow.Agent.Core',
        'Microsoft.Maui.DevFlow.Agent.Native.Essentials',
        'Microsoft.Maui.DevFlow.Blazor'
    ),
    [string] $ConsumerFramework
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
[xml] $versions = Get-Content (Join-Path $repo 'eng/Versions.props') -Raw
$net10Version = $versions.SelectSingleNode('//MicrosoftMauiControlsNet10Version').InnerText
$net11Version = $versions.SelectSingleNode('//PropertyGroup[@Label="Dotnet MAUI"]/MicrosoftMauiControlsVersion').InnerText
$jsonVersion = $versions.SelectSingleNode('//PropertyGroup[@Label="Dotnet Runtime / Extensions"]/SystemTextJsonVersion').InnerText
$extensionsVersion = $versions.SelectSingleNode('//MicrosoftExtensionsCompatibilityVersion').InnerText
$packageVersions = @{}

foreach ($id in $PackageIds) {
    $packages = @(Get-ChildItem -LiteralPath $PackageDirectory -Filter "$id.*.nupkg" | Where-Object {
        $_.Name -match "^$([regex]::Escape($id))\.\d" -and $_.Name -notlike '*.symbols.nupkg'
    })
    if ($packages.Count -ne 1) {
        throw "Expected one $id package in $PackageDirectory; found $($packages.Count)."
    }
    $packageVersions[$id] = $packages[0].BaseName.Substring($id.Length + 1)

    $archive = [IO.Compression.ZipFile]::OpenRead($packages[0].FullName)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry("$id.nuspec").Open())
        try {
            [xml] $nuspec = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }

        # .NET 10 SDK apps get WinRT.Runtime 2.2.0.0 by default; a net10 assembly that references a newer
        # one crashes those apps at start-up (https://github.com/dotnet/maui-labs/issues/1002).
        $net10WindowsEntries = @($archive.Entries | Where-Object { $_.FullName -match '^lib/net10\.0-windows[^/]*/[^/]+\.dll$' })
        if ($ConsumerFramework -like '*-windows*' -and $id -eq 'Microsoft.Maui.DevFlow.Agent' -and
            @($net10WindowsEntries | Where-Object { $_.FullName -match "^lib/net10\.0-windows10\.0\.19041[^/]*/$([regex]::Escape($id))\.dll$" }).Count -eq 0) {
            throw "$id has no net10.0-windows10.0.19041 $id.dll to check."
        }
        foreach ($entry in $net10WindowsEntries) {
            $stream = [IO.MemoryStream]::new()
            try {
                $entryStream = $entry.Open()
                try {
                    $entryStream.CopyTo($stream)
                } finally {
                    $entryStream.Dispose()
                }
                $stream.Position = 0
                $peReader = [Reflection.PortableExecutable.PEReader]::new($stream)
                try {
                    $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($peReader)
                    foreach ($handle in $metadata.AssemblyReferences) {
                        $reference = $metadata.GetAssemblyReference($handle)
                        if ($metadata.GetString($reference.Name) -eq 'WinRT.Runtime' -and $reference.Version -gt [Version] '2.2.0.0') {
                            throw "$id $($entry.FullName) references WinRT.Runtime $($reference.Version); .NET 10 SDK apps only provide 2.2.0.0."
                        }
                    }
                } finally {
                    $peReader.Dispose()
                }
            } finally {
                $stream.Dispose()
            }
        }
    } finally {
        $archive.Dispose()
    }

    $dependencies = if ($id -eq 'Microsoft.Maui.DevFlow.Agent.Native.Essentials') {
        @('Microsoft.Maui.Essentials')
    } else {
        @('Microsoft.Maui.Controls', 'Microsoft.Maui.Core', 'Microsoft.Maui.Essentials')
    }
    foreach ($framework in @('net10.0', 'net11.0')) {
        $groups = @($nuspec.SelectNodes("//*[local-name()='dependencies']/*[local-name()='group' and starts-with(@targetFramework, '$framework')]"))
        if ($groups.Count -eq 0) {
            throw "$id has no $framework dependency group."
        }
        # Windows produces the full shipping package, including AppKit.
        if ($ConsumerFramework -like 'net11.0-windows*' -and $framework -eq 'net11.0' -and
            $id -in @('Microsoft.Maui.DevFlow.Agent', 'Microsoft.Maui.DevFlow.Blazor') -and
            @($groups | Where-Object { $_.targetFramework -like 'net11.0-macos*' }).Count -eq 0) {
            throw "$id has no net11.0-macos dependency group."
        }
        foreach ($group in $groups) {
            $expected = if ($framework -eq 'net10.0') {
                $net10Version
            } elseif ($group.targetFramework -like 'net11.0-macos*' -and
                      $id -in @('Microsoft.Maui.DevFlow.Agent', 'Microsoft.Maui.DevFlow.Blazor')) {
                $net11Version
            } else {
                '11.0.0'
            }
            # net10 restore prunes 10.0.x copies, so only 11.x ships patched JSON to older runtimes (#1006).
            $json = $group.SelectSingleNode("*[local-name()='dependency' and @id='System.Text.Json']")
            if ($framework -eq 'net10.0' -and $id -in @('Microsoft.Maui.DevFlow.Agent', 'Microsoft.Maui.DevFlow.Agent.Core') -and
                (-not $json -or $json.version -ne $jsonVersion)) {
                throw "$id has an incorrect System.Text.Json dependency for $($group.targetFramework); expected $jsonVersion."
            }
            foreach ($dependencyId in $dependencies) {
                $dependency = $group.SelectSingleNode("*[local-name()='dependency' and @id='$dependencyId']")
                if (-not $dependency -or $dependency.version -ne $expected) {
                    throw "$id has an incorrect $dependencyId dependency for $($group.targetFramework); expected $expected."
                }
            }
        }
    }
    Write-Host "PASS: $id has the expected MAUI dependency floors."
}

# Transitive pinning writes central versions into nuspecs; net10 assets must not require .NET 11 Extensions packages.
foreach ($package in Get-ChildItem -LiteralPath $PackageDirectory -Filter 'Microsoft.Maui.DevFlow.*.nupkg' | Where-Object { $_.Name -notlike '*.symbols.nupkg' }) {
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $reader = [IO.StreamReader]::new(@($archive.Entries | Where-Object { $_.FullName -like '*.nuspec' })[0].Open())
        try {
            [xml] $nuspec = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }
    } finally {
        $archive.Dispose()
    }
    foreach ($dependency in $nuspec.SelectNodes("//*[local-name()='group' and starts-with(@targetFramework, 'net10.0')]/*[local-name()='dependency']")) {
        if ($dependency.id.StartsWith('Microsoft.Extensions.') -and $dependency.version -ne $extensionsVersion) {
            throw "$($package.Name) declares $($dependency.id) $($dependency.version) for $($dependency.ParentNode.targetFramework); expected $extensionsVersion."
        }
    }
}
Write-Host 'PASS: DevFlow net10 dependency groups use the .NET 10 Extensions versions.'

if ($ConsumerFramework) {
    $agent = 'Microsoft.Maui.DevFlow.Agent'
    $blazor = 'Microsoft.Maui.DevFlow.Blazor'
    if (-not $packageVersions.ContainsKey($agent) -or -not $packageVersions.ContainsKey($blazor)) {
        throw 'A consumer build requires both the Agent and Blazor packages.'
    }

    $PSNativeCommandUseErrorActionPreference = $true
    $work = Join-Path ([IO.Path]::GetTempPath()) "devflow-maui-floor-$([Guid]::NewGuid().ToString('N'))"
    $app = Join-Path $work 'app'
    $project = Join-Path $app 'DevFlowFloorSmoke.csproj'
    $packageSource = (Resolve-Path -LiteralPath $PackageDirectory).Path
    try {
        dotnet new maui-blazor -n DevFlowFloorSmoke -o $app --framework net11.0
        foreach ($id in @($agent, $blazor)) {
            dotnet add $project package $id --version $packageVersions[$id] --no-restore
        }
        $program = Join-Path $app 'MauiProgram.cs'
        $source = Get-Content $program -Raw
        $marker = 'return builder.Build();'
        if (-not $source.Contains($marker)) {
            throw 'The MAUI template does not contain the expected builder return.'
        }
        $registration = @'
Microsoft.Maui.DevFlow.Agent.AgentServiceExtensions.AddMauiDevFlowAgent(builder);
        Microsoft.Maui.DevFlow.Blazor.BlazorDevFlowExtensions.AddMauiBlazorDevFlowTools(builder);
        return builder.Build();
'@
        Set-Content $program ($source.Replace($marker, $registration))
        # Persistent build servers can lock the temporary packages on Windows.
        dotnet restore $project --disable-build-servers --configfile (Join-Path $repo 'NuGet.config') `
            --packages (Join-Path $work 'packages') "-p:RestoreAdditionalProjectSources=$packageSource" `
            "-p:TargetFrameworks=$ConsumerFramework" -p:Configuration=Release -p:MauiVersion=11.0.0
        $assets = Get-Content (Join-Path $app 'obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
        foreach ($library in $assets.libraries.GetEnumerator()) {
            if (-not $library.Key.StartsWith('Microsoft.Maui.DevFlow.', [StringComparison]::OrdinalIgnoreCase)) {
                continue
            }
            $package = Join-Path $packageSource "$($library.Key.Replace('/', '.')).nupkg"
            $hash = [Convert]::ToBase64String([Convert]::FromHexString((Get-FileHash -LiteralPath $package -Algorithm SHA512).Hash))
            if ($library.Value.sha512 -ne $hash) {
                throw "The consumer did not use the locally packed $($library.Key)."
            }
        }
        $frameworks = @($assets.project.frameworks.GetEnumerator() | Where-Object { $_.Value.targetAlias -eq $ConsumerFramework })
        if ($frameworks.Count -ne 1) {
            throw "The consumer did not restore $ConsumerFramework."
        }
        $framework = $frameworks[0].Key
        $targets = @($assets.targets.Keys | Where-Object { $_ -eq $framework -or $_.StartsWith("$framework/") })
        if ($targets.Count -eq 0) {
            throw "The consumer has no $ConsumerFramework dependency graph."
        }
        foreach ($target in $targets) {
            foreach ($id in @('Microsoft.Maui.Controls', 'Microsoft.Maui.Core', 'Microsoft.Maui.Essentials')) {
                if (-not $assets.targets[$target].ContainsKey("$id/11.0.0")) {
                    throw "The $target consumer did not resolve $id 11.0.0."
                }
            }
            foreach ($id in @($agent, $blazor)) {
                if (-not $assets.targets[$target].ContainsKey("$id/$($packageVersions[$id])")) {
                    throw "The $target consumer did not resolve the packed $id."
                }
            }
        }
        dotnet build $project -c Release -f $ConsumerFramework --no-restore --disable-build-servers `
            "-p:TargetFrameworks=$ConsumerFramework" -p:MauiVersion=11.0.0
        Write-Host "PASS: MAUI 11.0.0 $ConsumerFramework consumer built with the packaged Agent and Blazor."
    } finally {
        if (Test-Path -LiteralPath $work) {
            Remove-Item -LiteralPath $work -Recurse -Force
        }
    }
}
