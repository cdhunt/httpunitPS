#! /usr/bin/pwsh

[CmdletBinding()]
param (
    [Parameter(Position = 0)]
    [ValidateSet('clean', 'build', 'test', 'changelog', 'publish', 'docs')]
    [string[]]
    $Task,

    [Parameter(Position = 1)]
    [int]
    $Major,

    [Parameter(Position = 2)]
    [int]
    $Minor,

    [Parameter(Position = 3)]
    [int]
    $Build,

    [Parameter(Position = 4)]
    [int]
    $Revision,

    [Parameter(Position = 5)]
    [string]
    $Prerelease
)

if ( (Get-Command 'nbgv' -CommandType Application -ErrorAction SilentlyContinue) ) {
    if (!$PSBoundParameters.ContainsKey('Major')) { $Major = $(nbgv get-version -v VersionMajor) }
    if (!$PSBoundParameters.ContainsKey('Minor')) { $Minor = $(nbgv get-version -v VersionMinor) }
    if (!$PSBoundParameters.ContainsKey('Build')) { $Build = $(nbgv get-version -v BuildNumber) }
    if (!$PSBoundParameters.ContainsKey('Revision')) { $Revision = $(nbgv get-version -v VersionRevision) }
}

$module = 'httpunitPS'
# The PowerShell Gallery installs the module to a folder with this name. The manifest name must match
# it exactly, or PowerShell cannot find the module on a case-sensitive file system.
$galleryName = 'HttpUnitPS'
$parent = $PSScriptRoot
$parent = if ([string]::IsNullOrEmpty($parent)) { $pwd.Path } else { $parent }
$src = Join-Path $parent -ChildPath "src"
$docs = Join-Path $parent -ChildPath "docs"
$publish = [System.IO.Path]::Combine($parent, "publish", $galleryName)

Write-Host "src: $src"
Write-Host "docs: $docs"
Write-Host "publish: $publish"
Write-Host "dotnet: $([Environment]::Version)"
Write-Host "ps: $($PSVersionTable.PSVersion)"

$manifest = @{
    Path                 = Join-Path -Path $publish -ChildPath "$galleryName.psd1"
    Author               = 'Chris Hunt'
    CompanyName          = 'Chris Hunt'
    Copyright            = '(c) Chris Hunt. All rights reserved.'
    CompatiblePSEditions = @("Desktop", "Core")
    Description          = 'A PowerShell port of httpunit.'
    GUID                 = '0e2a60bb-00a6-4eae-8806-55bfbb2a8ac3'
    LicenseUri           = "https://github.com/cdhunt/$module/blob/main/LICENSE"
    FunctionsToExport    = @()
    ModuleVersion        = [version]::new($Major, $Minor, $Build, $Revision)
    PowerShellVersion    = '5.1'
    ProjectUri           = "https://github.com/cdhunt/$module"
    RootModule           = "$module.dll"
    Tags                 = @('test-automation')
    IconUri              = 'https://raw.githubusercontent.com/cdhunt/httpunitPS/main/httpunitps_small.png'
    RequiredModules      = @(
        @{ModuleName = 'Import-ConfigData'; ModuleVersion = '0.2.1.1' }
        @{ModuleName = 'PoshSSL'; ModuleVersion = '0.2.0' }
    )
    CmdletsToExport      = @('Invoke-HttpUnit')
    VariablesToExport    = @()
    AliasesToExport      = @('httpunit', 'Test-Http', 'ihu')
    FormatsToProcess     = 'httpunitPS.format.ps1xml'
}

function Clean {
    param ()

    if (Test-Path $publish) {
        Remove-Item -Path $publish -Recurse -Force
    }
}

function Dependencies {
    param ()

    Foreach ($mod in $manifest.RequiredModules) {
        if ($null -eq (Get-Module -Name $mod.ModuleName -ListAvailable | Where-Object { [version]$_.Version -ge [version]$mod.ModuleVersion })) {
            Install-Module $mod.ModuleName -MinimumVersion $mod.ModuleVersion -Scope CurrentUser -Confirm:$false -Force
        }
    }

}

function Build {
    param ()

    New-Item -Path $publish -ItemType Directory -ErrorAction SilentlyContinue | Out-Null

    # Keep intermediate output out of $publish so only the module files ship.
    $output = [System.IO.Path]::Combine($src, 'bin', 'publish')
    if (Test-Path $output) { Remove-Item -Path $output -Recurse -Force }
    dotnet publish "$src/$module.csproj" --configuration Release --output $output "-p:Version=$($manifest.ModuleVersion)"
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    Copy-Item -Path "$output/$module.dll" -Destination $publish
    Copy-Item -Path "$src/$module.format.ps1xml" -Destination $publish
    Copy-Item -Path "$src/en-US" -Destination $publish -Recurse
    Copy-Item -Path @("$parent/LICENSE", "$parent/README.md") -Destination $publish -ErrorAction SilentlyContinue

    if ($PSBoundParameters.ContainsKey('Prerelease')) {
        $manifest.Add('Prerelease', $PreRelease)
    }

    New-ModuleManifest @manifest

}

function Test {
    param ()

    if ($null -eq (Get-Module Pester -ListAvailable | Where-Object { [version]$_.Version -ge [version]"5.5.0" })) {
        Install-Module -Name Pester -MinimumVersion 5.5.0 -Confirm:$false -Force
    }

    # Test in a child process. A loaded DLL cannot be unloaded and would block the next build.
    & (Get-Process -Id $PID).Path -NoProfile -Command {
        Import-Module Pester -MinimumVersion 5.5.0
        $config = New-PesterConfiguration -Hashtable @{
            Run        = @{ Path = "test"; Exit = $true }
            TestResult = @{
                Enabled      = $true
                OutputFormat = "NUnitXml"
            }
            Output     = @{ Verbosity = "Detailed" }
        }

        Invoke-Pester -Configuration $config
    }

    # Pass on the child's exit code when a test fails, so CI stops.
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}


function ChangeLog {
    param ()
    "# Changelog"

    # Start log at >0.1.11
    for ($m = $Minor; $m -ge 1; $m--) {
        for ($b = $Build; $b -gt 11; $b--) {
            "## v$Major.$m.$b"
            nbgv get-commits "$Major.$m.$b" | ForEach-Object {
                $hash, $ver, $message = $_.split(' ')
                $shortHash = $hash.Substring(0, 7)

                "- [$shortHash](https://github.com/cdhunt/potel/commit/$hash) $($message -join ' ')"
            }
        }
    }
}

function Commit {
    param ()

    git rev-parse --short HEAD
}

function Publish {
    param ()

    <# Disabled for now
    $docChanges = git status docs -s

    if ($docChanges.count -gt 0) {
        Write-Warning "There are pending Docs change. Run './build.ps1 docs', review and commit updated docs."
    }
    #>

    $repo = if ($env:PSPublishRepo) { $env:PSPublishRepo } else { 'PSGallery' }

    $notes = ChangeLog
    Publish-Module -Path $publish -Repository $repo -NuGetApiKey $env:PSPublishApiKey -ReleaseNotes $notes
}

function Docs {
    param ()

    Import-Module C:\source\Build-Docs\publish\Build-Docs\
    Import-Module $publish -Force

    $help = Get-HelpModuleData $module

    # docs/README.md
    $help | New-HelpDoc |
    Add-ModuleProperty Name -H1 |
    Add-ModuleProperty Description |
    Add-HelpDocText "Commands" -H2 |
    Add-ModuleCommands -AsLinks |
    Out-HelpDoc -Path 'docs/README.md'

    # Individual Commands
    foreach ($command in $help.Commands) {
        $name = $command.Name
        $doc = New-HelpDoc -HelpModuleData $help
        $doc.Text = $command.ToMD()
        $doc | Out-HelpDoc -Path "docs/$name.md"
    }

    ChangeLog | Set-Content -Path "$parent/Changelog.md"
}

switch ($Task) {
    { $_ -contains 'clean' } {
        Clean
    }
    { $_ -contains 'build' } {
        Clean
        Build
    }
    { $_ -contains 'test' } {
        Dependencies
        Test
    }
    { $_ -contains 'changelog' } {
        ChangeLog
    }
    { $_ -contains 'publish' } {
        Dependencies
        Publish
    }
    { $_ -contains 'docs' } {
        Dependencies
        Docs
    }
    Default {
        Clean
        Build
    }
}