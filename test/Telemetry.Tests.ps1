# Tests of the spans and metrics that Invoke-HttpUnit emits. They need no network access.
BeforeDiscovery {
    # potel needs PowerShell 7.7
    $version = $PSVersionTable.PSVersion
    $unsupported = [version]::new($version.Major, $version.Minor) -lt '7.7'
}

Describe 'Telemetry' -Skip:$unsupported {
    BeforeAll {
        Import-Module "$PSScriptRoot/../publish/HttpUnitPS" -Force
        . "$PSScriptRoot/TestServer.ps1"
        . "$PSScriptRoot/TestTelemetry.ps1"

        $server = Start-TestServer
        $port = $server.Port
        $base = $server.Url
        $collecting = Start-TestTelemetry
        if (!$collecting) { throw 'These tests need the module potel: Install-PSResource potel' }

        function Get-Metric([string]$Name, [string]$Label) {
            Receive-OtelData -Signal Metric | Where-Object { $_.Name -eq $Name -and $_.Tags['httpunit.label'] -eq $Label }
        }
    }

    BeforeEach { $null = Receive-OtelData }

    Context 'Spans' {
        It 'Describes a check that passes' {
            Invoke-HttpUnit -Url "$base/missing" -Code 404
            $span = Receive-OtelData -Signal Trace
            @($span).Count | Should -Be 1
            $span.Name | Should -Be 'httpunit GET'
            $span.Source | Should -Be 'httpunitPS'
            $span.Kind | Should -Be 'Client'
            $span.Status | Should -Be 'Unset'
            $span.Tags['url.full'] | Should -Be "$base/missing"
            $span.Tags['url.scheme'] | Should -Be 'http'
            $span.Tags['server.address'] | Should -Be 'localhost'
            $span.Tags['server.port'] | Should -Be $port
            $span.Tags['network.peer.address'] | Should -Be '127.0.0.1'
            $span.Tags['http.request.method'] | Should -Be 'GET'
            $span.Tags['http.response.status_code'] | Should -Be 404
            $span.Tags['httpunit.result'] | Should -Be 'pass'
            $span.Tags.Keys | Should -Not -Contain 'error.type'
            $span.Tags.Keys | Should -Not -Contain 'httpunit.label'
        }

        It 'Reports <errorType>' -ForEach @(
            @{ errorType = 'status_code'; path = '/missing'; check = @{} }
            @{ errorType = 'text'; path = '/'; check = @{ String = 'Goodbye' } }
            @{ errorType = 'regex'; path = '/'; check = @{ Regex = '^build' } }
            @{ errorType = 'headers'; path = '/'; check = @{ Headers = @{ Server = 'other' } } }
            @{ errorType = 'timeout'; path = '/slow/1500'; check = @{ Timeout = 0.5 } }
        ) {
            Invoke-HttpUnit -Url "$base$path" -Quiet @check
            $span = Receive-OtelData -Signal Trace
            $span.Status | Should -Be 'Error'
            $span.StatusDescription | Should -Not -BeNullOrEmpty
            $span.Tags['error.type'] | Should -Be $errorType
            $span.Tags['httpunit.result'] | Should -Be 'fail'
        }

        It 'Reports an invalid certificate' {
            $tls = Start-TestServer -WorkerCount 2 -Certificate (New-TestCertificate)
            try { Invoke-HttpUnit -Url $tls.Url -Timeout 15 -Quiet } finally { Stop-TestServer $tls }
            $span = Receive-OtelData -Signal Trace
            $span.Status | Should -Be 'Error'
            $span.Tags['error.type'] | Should -Be 'invalid_certificate'
        }

        It 'Reports a host name that does not resolve' {
            Invoke-HttpUnit -Url 'tcp://app.invalid:80' -Quiet
            $span = Receive-OtelData -Signal Trace
            $span.Tags['error.type'] | Should -Be 'connection'
            $span.Tags.Keys | Should -Not -Contain 'network.peer.address'
        }

        It 'Describes a TCP check' {
            Invoke-HttpUnit -Url "tcp://localhost:$port"
            $span = Receive-OtelData -Signal Trace
            $span.Name | Should -Be 'httpunit tcp'
            $span.Kind | Should -Be 'Client'
            $span.Tags['server.port'] | Should -Be $port
            $span.Tags.Keys | Should -Not -Contain 'http.request.method'
        }

        It 'Puts concurrent checks under the activity of the caller' {
            Set-Content "$TestDrive/two.yaml" "plan:`n- {label: one, url: '$base/slow/200'}`n- {label: two, url: '$base/slow/200'}"
            $parent = New-ActivitySource 'httpunitPS-tests' | Start-Activity 'parent'
            try { Invoke-HttpUnit -Path "$TestDrive/two.yaml" } finally { $parent.Stop() }

            $spans = Receive-OtelData -Signal Trace | Where-Object Source -EQ 'httpunitPS'
            $spans.ForEach({ $_.Tags['httpunit.label'] }) | Sort-Object | Should -Be 'one', 'two'
            $spans.ParentSpanId | Should -Be "$($parent.SpanId)", "$($parent.SpanId)"
        }

        It 'Leaves out credentials, query values and the response' {
            $url = "http://user:hunter2@localhost:$port/page?token=opensesame"
            Invoke-HttpUnit -Url $url -String 'Goodbye' -Quiet
            Invoke-HttpUnit -Url $url -Regex '^build' -Quiet
            Invoke-HttpUnit -Url $url -Headers @{ Server = 'other' } -Quiet
            $data = @(Receive-OtelData)
            @($data | Where-Object Signal -EQ 'Trace').Count | Should -Be 3
            $data[0].Tags['url.full'] | Should -Be "http://localhost:$port/page?*"
            $data | ConvertTo-Json -Depth 5 | Should -Not -Match 'hunter2|opensesame|Hello|demo/1\.0'
        }
    }

    Context 'Metrics' {
        It 'Counts checks by result and records their duration' {
            Set-Content "$TestDrive/metrics.yaml" "plan:`n- {label: good, url: '$base/slow/200'}`n- {label: bad, url: '$base/missing'}"
            1..2 | ForEach-Object { Invoke-HttpUnit -Path "$TestDrive/metrics.yaml" }

            $good = Get-Metric 'httpunit.checks' 'good'
            $good.Value | Should -Be 2
            $good.Unit | Should -Be '{check}'
            $good.Tags['httpunit.result'] | Should -Be 'pass'
            $good.Tags['server.address'] | Should -Be 'localhost'
            $good.Tags.Keys | Should -Not -Contain 'url.full'

            $bad = Get-Metric 'httpunit.checks' 'bad'
            $bad.Value | Should -Be 2
            $bad.Tags['httpunit.result'] | Should -Be 'fail'
            $bad.Tags['error.type'] | Should -Be 'status_code'

            $duration = Get-Metric 'httpunit.check.duration' 'good'
            $duration.Type | Should -Be 'Histogram'
            $duration.Unit | Should -Be 's'
            $duration.Count | Should -Be 2
            $duration.Min | Should -BeGreaterThan 0.19
            $duration.Max | Should -BeLessThan 3
            $duration.Buckets.UpperBound | Should -Contain 0.005
        }
    }

    AfterAll {
        if ($collecting) { Stop-TestTelemetry }
        if ($server) { Stop-TestServer $server }
        Remove-Module httpunitPS
    }
}
