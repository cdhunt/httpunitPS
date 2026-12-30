# Collects the telemetry of Invoke-HttpUnit with potel while the tests run.
# Dot-source this file in BeforeAll. It does nothing if potel, or PowerShell 7.7 that potel needs, is missing.
# Set OTEL_EXPORTER_OTLP_ENDPOINT to send the telemetry to a server as well.

function Start-TestTelemetry {
    <# .SYNOPSIS Starts collecting. Returns whether telemetry is available. #>
    $version = $PSVersionTable.PSVersion
    if ([version]::new($version.Major, $version.Minor) -lt '7.7') { return $false }
    if (!(Get-Module potel -ListAvailable)) { return $false }
    Import-Module potel -ErrorAction Stop

    $resource = @{
        ServiceName = 'httpunitPS-tests'
        # The metrics start again from zero every time, so they must not share their series.
        Attribute   = @{ 'service.instance.id' = [guid]::NewGuid().ToString() }
    }
    $tracer = New-TracerProviderBuilder |
        Add-TracerSource -Name 'httpunitPS', 'httpunitPS-tests' |
        Add-ResourceConfiguration @resource |
        Add-ExporterPowerShell
    $meter = New-MeterProviderBuilder 'httpunitPS' |
        Add-ResourceConfiguration @resource |
        Add-ExporterPowerShell

    # The protocol and the headers come from the other OTEL_EXPORTER_OTLP variables.
    if ($env:OTEL_EXPORTER_OTLP_ENDPOINT) {
        $tracer = $tracer | Add-ExporterOtlpTrace $env:OTEL_EXPORTER_OTLP_ENDPOINT
        $meter = $meter | Add-ExporterOtlpTrace $env:OTEL_EXPORTER_OTLP_ENDPOINT
    }

    $null = Receive-OtelData # left over from an earlier run
    $tracer | Start-Tracer
    $meter | Start-Meter
    $true
}

function Stop-TestTelemetry {
    <# .SYNOPSIS Sends what is waiting, and writes a summary of the checks. #>
    $metrics = @(Receive-OtelData -Signal Metric)
    Stop-Meter
    Stop-Tracer
    $null = Receive-OtelData

    $checks = @($metrics | Where-Object Name -EQ 'httpunit.checks')
    $total = ($checks | Measure-Object Value -Sum).Sum
    $failed = ($checks | Where-Object { $_.Tags['httpunit.result'] -eq 'fail' } | Measure-Object Value -Sum).Sum
    $slowest = ($metrics | Where-Object Name -EQ 'httpunit.check.duration' | Measure-Object Max -Maximum).Maximum
    Write-Host ('Telemetry: {0} checks, {1} failed, slowest {2:N2}s' -f [int]$total, [int]$failed, [double]$slowest)
}
