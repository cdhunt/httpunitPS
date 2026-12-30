# A small HTTP or HTTPS server on the loopback interface, for tests that need no network access.
# Dot-source this file in BeforeAll.

function New-TestCertificate {
    <# .SYNOPSIS Creates a self-signed server certificate for localhost. Nothing is added to a certificate store. #>
    param(
        [string]$Subject = 'CN=localhost',
        [DateTimeOffset]$NotBefore = [DateTimeOffset]::UtcNow.AddDays(-1),
        [DateTimeOffset]$NotAfter = [DateTimeOffset]::UtcNow.AddDays(1)
    )

    $key = [Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
            $Subject, $key, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $names = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $names.AddDnsName('localhost')
        $request.CertificateExtensions.Add($names.Build())
        $certificate = $request.CreateSelfSigned($NotBefore, $NotAfter)
        try {
            # Windows cannot serve TLS with an in-memory key, so load the certificate again from a PFX.
            $pfx = $certificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, 'test')
            [Security.Cryptography.X509Certificates.X509Certificate2]::new($pfx, 'test')
        } finally {
            $certificate.Dispose()
        }
    } finally {
        $key.Dispose()
    }
}

function Start-TestServer {
    <# .SYNOPSIS Starts a server on a free port. It uses TLS when a certificate is given. #>
    param(
        [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate,
        [int]$WorkerCount = 16
    )

    # Raw sockets are used because HttpListener needs admin rights to accept any Host header.
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port

    $pool = [runspacefactory]::CreateRunspacePool(1, $WorkerCount)
    $pool.Open()
    $workers = foreach ($i in 1..$WorkerCount) {
        $worker = [powershell]::Create()
        $worker.RunspacePool = $pool
        $null = $worker.AddScript({
                param($listener, $certificate)
                while ($true) {
                    try { $client = $listener.AcceptTcpClient() } catch { return }
                    $stream = $null
                    try {
                        $stream = $client.GetStream()
                        if ($certificate) {
                            $stream = [Net.Security.SslStream]::new($stream)
                            $stream.AuthenticateAsServer($certificate, $false, [Security.Authentication.SslProtocols]::Tls12, $false)
                        }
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
                        # The client went away, which the timeout and certificate tests do on purpose.
                    } finally {
                        if ($stream) { $stream.Dispose() }
                        $client.Close()
                    }
                }
            }).AddArgument($listener).AddArgument($Certificate)
        $null = $worker.BeginInvoke()
        $worker
    }

    [PSCustomObject]@{
        Port        = $port
        Url         = "$(if ($Certificate) { 'https' } else { 'http' })://localhost:$port"
        Certificate = $Certificate
        Listener    = $listener
        Workers     = $workers
        Pool        = $pool
    }
}

function Stop-TestServer {
    <# .SYNOPSIS Stops a server and disposes of its certificate. #>
    param([Parameter(Mandatory)]$Server)

    $Server.Listener.Stop()
    foreach ($worker in $Server.Workers) { $worker.Dispose() }
    $Server.Pool.Dispose()
    if ($Server.Certificate) { $Server.Certificate.Dispose() }
}
