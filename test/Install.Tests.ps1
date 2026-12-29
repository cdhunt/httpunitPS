# The PowerShell Gallery installs the module to HttpUnitPS/<version>. On Linux the manifest name must match
# that folder's case, or the module installs but cannot be loaded.
Describe 'Installed module' {
    BeforeAll {
        $build = Get-ChildItem "$PSScriptRoot/../publish" -Directory | Select-Object -First 1
        $manifest = Get-ChildItem $build.FullName -Filter *.psd1
        $version = (Import-PowerShellDataFile $manifest.FullName).ModuleVersion

        $modules = Join-Path $TestDrive 'Modules'
        $target = [IO.Path]::Combine($modules, 'HttpUnitPS', $version)
        New-Item $target -ItemType Directory | Out-Null
        Copy-Item "$($build.FullName)/*" $target -Recurse

        # Use a new process, because this one may have loaded the module from the build folder.
        function Invoke-WithInstalledModule([string]$Command) {
            $modulePath = $env:PSModulePath
            try {
                $env:PSModulePath = $modules + [IO.Path]::PathSeparator + $modulePath
                & (Get-Process -Id $PID).Path -NoProfile -Command $Command
            }
            finally {
                $env:PSModulePath = $modulePath
            }
        }
    }

    It 'Should load as <name>' -TestCases @(
        @{ name = 'HttpUnitPS' }
        @{ name = 'httpunitPS' }
    ) {
        $base = Invoke-WithInstalledModule "(Import-Module $name -PassThru -ErrorAction Stop).ModuleBase"
        $base | Should -Be $target
    }

    It 'Should load when a command is used' {
        $base = Invoke-WithInstalledModule '(Get-Command Invoke-HttpUnit -ErrorAction Stop).Module.ModuleBase'
        $base | Should -Be $target
    }
}
