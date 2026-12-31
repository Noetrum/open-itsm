<#
.SYNOPSIS
Builds the device agent's Windows installer (.msi). Needs Windows and the .NET SDK, which fetches WiX.
.PARAMETER Version
Such as 0.2.0. Windows Installer only compares these three numbers, so prereleases can't have a name of their own.
.PARAMETER Architecture
x64 or arm64.
.PARAMETER Output
Where the installer goes.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d{1,3}\.\d{1,3}\.\d{1,5}$')][string]$Version,
    [ValidateSet('x64', 'arm64')][string]$Architecture = 'x64',
    [string]$Output = 'artifacts/packages'
)
$ErrorActionPreference = 'Stop'

# Quote arguments with a colon: PowerShell splits a bare -p:Name=value in two when a function passes it on.
function Invoke-DotNet {
    $result = & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed: $result" }
    $result
}

$repository = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$project = Join-Path $repository 'src/Connectors/Noetrum.Connectors.Agent/Noetrum.Connectors.Agent.csproj'
$runtime = "win-$Architecture"
$outputDirectory = (New-Item -ItemType Directory -Path $Output -Force).FullName
$work = Join-Path ([IO.Path]::GetTempPath()) "noetrum-agent-$([guid]::NewGuid())"
$payload = (New-Item -ItemType Directory -Path (Join-Path $work 'payload')).FullName

try {
    Invoke-DotNet publish $project -c Release -r $runtime --self-contained '-p:PublishSingleFile=true' '-p:EnableCompressionInSingleFile=true' `
        '-p:DebugType=none' "-p:Version=$Version" '-p:Product=Noetrum Agent' -o (Join-Path $work 'publish') --nologo -v quiet | Out-Host
    Copy-Item (Join-Path $work 'publish/noetrum-agent.exe') $payload

    # The program contains .NET, whose licence asks for its notices to come along.
    $packages = Invoke-DotNet msbuild $project "-p:RuntimeIdentifier=$runtime" '-getProperty:NuGetPackageRoot'
    $dotnetVersion = Invoke-DotNet msbuild $project "-p:RuntimeIdentifier=$runtime" '-getProperty:BundledNETCoreAppPackageVersion'
    $dotnet = Join-Path $packages "microsoft.netcore.app.runtime.$runtime/$dotnetVersion"
    Copy-Item (Join-Path $repository 'LICENSE') (Join-Path $payload 'license.txt')
    Copy-Item (Join-Path $dotnet 'LICENSE.TXT') (Join-Path $payload 'dotnet-license.txt')
    Copy-Item (Join-Path $dotnet 'THIRD-PARTY-NOTICES.TXT') (Join-Path $payload 'dotnet-third-party-notices.txt')

    Invoke-DotNet build (Join-Path $PSScriptRoot 'Noetrum.Agent.Installer.wixproj') -c Release "-p:InstallerPlatform=$Architecture" `
        "-p:PackageVersion=$Version" "-p:PayloadDirectory=$payload" -o (Join-Path $work 'msi') --nologo -v minimal | Out-Host
    $msi = Join-Path $outputDirectory "noetrum-agent_${Version}_$Architecture.msi"
    Copy-Item (Join-Path $work 'msi/noetrum-agent.msi') $msi
    Get-Item $msi
}
finally {
    Remove-Item -Recurse -Force $work
}
