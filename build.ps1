#! /usr/bin/pwsh
#Requires -Version 7.6

<#
.SYNOPSIS
    Builds, tests and publishes httpunitPS with bob.builder.
.EXAMPLE
    ./build.ps1 Build, Test
#>
[CmdletBinding()]
param (
    # Version, Changelog, Module, Clean, Build, Test, Docs or Publish
    [Parameter(Position = 0)]
    [string[]] $Target = 'Build',

    # The default comes from nbgv, if it is installed
    [version] $Version,

    [string] $Prerelease,

    # Test or publish the module in publish/, instead of assembling it
    [switch] $Prebuilt,

    # Runs the tests in another shell: powershell for Windows PowerShell 5.1
    [string] $TestShell,

    [string] $Progress = 'Auto'
)

if (!(Get-Module bob.builder -ListAvailable | Where-Object { $_.Version -ge '1.1' -and $_.Version -lt '2.0' })) {
    Install-PSResource -Name bob.builder -Version '[1.1,2.0)' -Repository PSGallery -TrustRepository
}
Import-Module bob.builder -MinimumVersion 1.1 -MaximumVersion 1.999.999

# The telemetry tests collect with potel, which needs PowerShell 7.7
$shellVersion = [version]::new($PSVersionTable.PSVersion.Major, $PSVersionTable.PSVersion.Minor)
if ($Target -contains 'Test' -and !$TestShell -and $shellVersion -ge '7.7' -and
    !(Get-Module potel -ListAvailable | Where-Object { $_.Version -ge '1.0.10' -and $_.Version -lt '2.0' })) {
    Install-PSResource -Name potel -Version '[1.0.10,2.0)' -Repository PSGallery -TrustRepository
}

$PSBoundParameters.Remove('Target') | Out-Null
Invoke-ModuleBuild $Target @PSBoundParameters -Changelog Changelog.md -Settings @{
    # The PowerShell Gallery installs the module to a folder with this name. The manifest name must match
    # it exactly, or PowerShell cannot find the module on a case-sensitive file system.
    Name     = 'HttpUnitPS'
    Docs     = 'docs'
    DotNet   = @{ Project = 'src/httpunitPS.csproj'; Include = 'httpunitPS.dll' }
    Files    = 'src/httpunitPS.format.ps1xml', 'src/en-US'
    Manifest = @{
        Author               = 'Chris Hunt'
        CompanyName          = 'Chris Hunt'
        Copyright            = '(c) Chris Hunt. All rights reserved.'
        CompatiblePSEditions = 'Desktop', 'Core'
        Description          = 'A PowerShell port of httpunit.'
        GUID                 = '0e2a60bb-00a6-4eae-8806-55bfbb2a8ac3'
        LicenseUri           = 'https://github.com/cdhunt/httpunitPS/blob/main/LICENSE'
        PowerShellVersion    = '5.1'
        ProjectUri           = 'https://github.com/cdhunt/httpunitPS'
        RootModule           = 'httpunitPS.dll'
        Tags                 = 'test-automation'
        IconUri              = 'https://raw.githubusercontent.com/cdhunt/httpunitPS/main/httpunitps_small.png'
        RequiredModules      = @(
            @{ ModuleName = 'Import-ConfigData'; ModuleVersion = '0.2.1.1' }
            @{ ModuleName = 'PoshSSL'; ModuleVersion = '0.2.0' }
        )
        CmdletsToExport      = 'Invoke-HttpUnit'
        VariablesToExport    = @()
        AliasesToExport      = 'httpunit', 'Test-Http', 'ihu'
        FormatsToProcess     = 'httpunitPS.format.ps1xml'
    }
}
