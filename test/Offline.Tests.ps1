# Tests that need no network access. They run against a small HTTP server on the loopback interface.
BeforeAll {
    Import-Module "$PSScriptRoot/../publish/httpunitPS" -Force

    function Get-FreePort {
        $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
        $probe.Start()
        $probe.LocalEndpoint.Port
        $probe.Stop()
    }

    # Raw sockets are used because HttpListener needs admin rights to accept any Host header.
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $base = "http://localhost:$port"

    $pool = [runspacefactory]::CreateRunspacePool(1, 16)
    $pool.Open()
    $workers = foreach ($i in 1..16) {
        $worker = [powershell]::Create()
        $worker.RunspacePool = $pool
        $null = $worker.AddScript({
                param($listener)
                while ($true) {
                    try { $client = $listener.AcceptTcpClient() } catch { return }
                    try {
                        $stream = $client.GetStream()
                        $reader = [IO.StreamReader]::new($stream)
                        $path = $reader.ReadLine().Split(' ')[1]
                        $hostHeader = ''
                        while ($line = $reader.ReadLine()) {
                            if ($line -like 'Host:*') { $hostHeader = $line.Substring(5).Trim() }
                        }
                        $status = '200 OK'
                        $extra = ''
                        $body = "Hello build 42 host=[$hostHeader]"
                        if ($path -eq '/redirect') { $status = '301 Moved Permanently'; $extra = "Location: /`r`n" }
                        if ($path -eq '/missing') { $status = '404 Not Found' }
                        if ($path -match '^/slow/(\d+)') { Start-Sleep -Milliseconds $Matches[1] }
                        $text = "HTTP/1.1 $status`r`nServer: demo/1.0 (test)`r`nContent-Type: text/plain`r`n${extra}Content-Length: $($body.Length)`r`nConnection: close`r`n`r`n$body"
                        $bytes = [Text.Encoding]::ASCII.GetBytes($text)
                        $stream.Write($bytes, 0, $bytes.Length)
                    } catch {
                        # The client went away, which the timeout tests do on purpose.
                    } finally {
                        $client.Close()
                    }
                }
            }).AddArgument($listener)
        $null = $worker.BeginInvoke()
        $worker
    }
}

Describe 'Module' {
    It 'Loads <_> from PoshSSL' -ForEach 'Get-SSLCertificate', 'Test-SSLCertificate', 'Show-SSLCertificateUI' {
        (Get-Command $_).Source | Should -Be 'PoshSSL'
    }
}

Describe 'Invoke-HttpUnit offline' {
    Context 'Checks' {
        It 'Matches text' {
            $result = Invoke-HttpUnit -Url $base -String 'Hello'
            $result.Result | Should -BeNullOrEmpty
            $result.GotText | Should -BeTrue
            $result.GotRegex | Should -BeFalse
        }

        It 'Reports missing text' {
            $result = Invoke-HttpUnit -Url $base -String 'Goodbye' -Quiet
            $result.GotText | Should -BeFalse
            $result.Result.Exception.Message | Should -BeLike '*does not contain text `[Goodbye`]*'
        }

        It 'Matches a regex' {
            $result = Invoke-HttpUnit -Url $base -Regex 'build \d+'
            $result.Result | Should -BeNullOrEmpty
            $result.GotRegex | Should -BeTrue
        }

        It 'Reports a regex mismatch' {
            $result = Invoke-HttpUnit -Url $base -Regex '^build' -Quiet
            $result.GotRegex | Should -BeFalse
            $result.Result.CategoryInfo.Category | Should -Be 'InvalidResult'
        }

        It 'Matches response and content headers with wildcards' {
            $result = Invoke-HttpUnit -Url $base -Headers @{ server = 'demo/1.0 (test)'; 'Content-Type' = 'text/*' }
            $result.Result | Should -BeNullOrEmpty
            $result.GotHeaders | Should -BeTrue
        }

        It 'Reports header mismatches' {
            $result = Invoke-HttpUnit -Url $base -Headers @{ Server = 'other'; 'X-None' = '1' } -Quiet
            $result.GotHeaders | Should -BeFalse
            $result.Result.Exception.Message | Should -BeLike "*Header 'X-None' does not exist*"
        }

        It 'Accepts a status code by name' {
            (Invoke-HttpUnit -Url "$base/missing" -Code NotFound).GotCode | Should -BeTrue
        }

        It 'Does not follow redirects' {
            $result = Invoke-HttpUnit -Url "$base/redirect" -Code 301
            $result.Result | Should -BeNullOrEmpty
            $result.GotCode | Should -BeTrue
        }

        It 'Writes an error unless Quiet is used' {
            Invoke-HttpUnit -Url "$base/missing" -ErrorVariable failure -ErrorAction SilentlyContinue | Out-Null
            $failure.Count | Should -Be 1
            Invoke-HttpUnit -Url "$base/missing" -Quiet -ErrorVariable failure | Out-Null
            $failure.Count | Should -Be 0
        }

        It 'Assumes http when the URL has no scheme' {
            (Invoke-HttpUnit -Url "localhost:$port").GotCode | Should -BeTrue
        }
    }

    Context 'Targeting' {
        It 'Sends the original host and port to the chosen address' {
            $result = Invoke-HttpUnit -Url "http://app.invalid:$port/" -IPAddress 127.0.0.1 -String "host=[app.invalid:$port]"
            $result.Result | Should -BeNullOrEmpty
            $result.Label | Should -Be "http://app.invalid:$port/ (127.0.0.1)"
        }

        It 'Expands addresses with IPMap' {
            $result = Invoke-HttpUnit -Url "http://app.invalid:$port/" -IPAddress 1 -IPMap @{ '^(\d+)$' = '127.0.0.$1' }
            $result.GotCode | Should -BeTrue
        }

        It 'Filters by <name>' -ForEach @(
            @{ name = 'exact address'; filter = @{ IPFilter = '127.0.0.1' }; expected = 1 }
            @{ name = 'address prefix'; filter = @{ IPFilter = '127.0.' }; expected = 1 }
            @{ name = 'partial address without a dot'; filter = @{ IPFilter = '127.0' }; expected = 0 }
            @{ name = 'No10'; filter = @{ No10 = $true }; expected = 1 }
            @{ name = 'other protocol'; filter = @{ Protocol = 'https', 'tcp' }; expected = 0 }
        ) {
            $results = @(Invoke-HttpUnit -Url "http://app.invalid:$port/" -IPAddress 127.0.0.1, 10.255.255.1 -Quiet -Timeout 1 @filter)
            $results.Count | Should -Be $expected
        }

        It 'Rejects an unknown address' {
            $result = Invoke-HttpUnit -Url $base -IPAddress nope -ErrorVariable failure -ErrorAction SilentlyContinue
            $result | Should -BeNullOrEmpty
            $failure[0].FullyQualifiedErrorId | Should -BeLike 'InvalidPlan*'
        }
    }

    Context 'Timeout' {
        It 'Times out after a number of seconds' {
            $result = Invoke-HttpUnit -Url "$base/slow/2500" -Timeout 1 -Quiet
            $result.Result.CategoryInfo.Category | Should -Be 'OperationTimeout'
            $result.TimeTotal.TotalSeconds | Should -BeGreaterThan 0.9
            $result.TimeTotal.TotalSeconds | Should -BeLessThan 2.4
        }
    }

    Context 'Sockets' {
        It 'Connects with <scheme>' -ForEach @(@{ scheme = 'tcp' }, @{ scheme = 'tcp4' }, @{ scheme = 'udp' }) {
            $result = Invoke-HttpUnit -Url "${scheme}://localhost:$port"
            $result.Result | Should -BeNullOrEmpty
            $result.Connected | Should -BeTrue
        }

        It 'Reports a closed port' {
            $result = Invoke-HttpUnit -Url "tcp://127.0.0.1:$(Get-FreePort)" -Quiet
            $result.Connected | Should -BeFalse
            $result.Result | Should -Not -BeNullOrEmpty
        }

        It 'Rejects <name>' -ForEach @(
            @{ name = 'a missing port'; arguments = @{ Url = 'tcp://localhost' } }
            @{ name = 'a text check'; arguments = @{ Url = 'tcp://localhost:1'; String = 'x' } }
            @{ name = 'an IPv6 address for tcp4'; arguments = @{ Url = 'tcp4://localhost:1'; IPAddress = '::1' } }
        ) {
            Invoke-HttpUnit @arguments -ErrorVariable failure -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
            $failure[0].FullyQualifiedErrorId | Should -BeLike 'InvalidPlan*'
        }
    }

    Context 'Configuration files' {
        BeforeAll {
            Set-Content "$TestDrive/plans.toml" @"
[[plan]]
  label = "mapped"
  url = "http://app.invalid:$port/"
  ips = ["1"]
  regex = "build [0-9]+"
  tags = ["fast"]

[[plan]]
  label = "slow"
  url = "$base/slow/2500"
  timeout = 1
  tags = ["slow"]

[IPs]
  '^(\d+)$' = ['BASEIP`$1']
  BASEIP = ["127.0.0."]
"@
            Set-Content "$TestDrive/plans.json" "{""plan"": [{""label"": ""json"", ""url"": ""$base"", ""text"": ""Hello"", ""timeout"": 5}]}"
            Set-Content "$TestDrive/duplicate.yaml" "plan:`n- {label: same, url: '$base'}`n- {label: same, url: '$base'}"
            $ordered = foreach ($i in 1..12) { "- {label: p$i, url: '$base/slow/$(650 - 50 * $i)', timeout: 10}" }
            Set-Content "$TestDrive/ordered.yaml" (@('plan:') + $ordered)
        }

        It 'Reads the IPs table and regex from TOML' {
            $result = Invoke-HttpUnit -Path "$TestDrive/plans.toml" -Tag fast
            $result.Label | Should -Be 'mapped (127.0.0.1)'
            $result.Result | Should -BeNullOrEmpty
            $result.GotRegex | Should -BeTrue
        }

        It 'Lets IPMap override the file' {
            $result = Invoke-HttpUnit -Path "$TestDrive/plans.toml" -Tag fast -IPMap @{ BASEIP = '10.0.0.' } -No10 -ErrorVariable failure
            $failure | Should -BeNullOrEmpty
            $result | Should -BeNullOrEmpty
        }

        It 'Reads integer timeouts as seconds, ahead of the Timeout parameter' {
            $result = Invoke-HttpUnit -Path "$TestDrive/plans.toml" -Tag slow -Timeout 30
            $result.Result.CategoryInfo.Category | Should -Be 'OperationTimeout'
        }

        It 'Reads JSON' {
            $result = Invoke-HttpUnit -Path "$TestDrive/plans.json"
            $result.GotText | Should -BeTrue
        }

        It 'Reports duplicate labels and runs the first' {
            $result = @(Invoke-HttpUnit -Path "$TestDrive/duplicate.yaml" -ErrorVariable failure -ErrorAction SilentlyContinue)
            $result.Count | Should -Be 1
            $failure[0].Exception.Message | Should -BeLike '*duplicate label*'
        }

        It 'Runs concurrently and keeps plan order' {
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $result = Invoke-HttpUnit -Path "$TestDrive/ordered.yaml"
            $clock.Stop()
            $result.Label -replace ' .*' | Should -Be (1..12 | ForEach-Object { "p$_" })
            $result.GotCode | Should -Not -Contain $false
            # One at a time the delays add up to 3.9 seconds.
            $clock.Elapsed.TotalSeconds | Should -BeLessThan 3
        }

        It 'Reports a missing file' {
            Invoke-HttpUnit -Path "$TestDrive/none.toml" -ErrorVariable failure -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
            $failure[0].FullyQualifiedErrorId | Should -BeLike 'ConfigNotFound*'
        }
    }
}

AfterAll {
    $listener.Stop()
    foreach ($worker in $workers) { $worker.Dispose() }
    $pool.Dispose()
    Remove-Module httpunitPS
}
