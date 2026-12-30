# httpunitPS

<img src="httpunitps_small.png" alt="httpunitPS logo" align="right" width="90" height="90">

A PowerShell port of [httpunit](https://github.com/StackExchange/httpunit).

This is not an exact port. The goal of this module is to use `Net.Http.HttpClient` to more closely simulate a .NET client application.
It also provides easy access to the Windows Certificate store for client certificate authentication.

[![Build](https://github.com/cdhunt/httpunitPS/actions/workflows/powershell.yml/badge.svg?branch=main)](https://github.com/cdhunt/httpunitPS/actions/workflows/powershell.yml)
[![Tests](https://img.shields.io/testspace/pass-ratio/cdhunt/cdhunt%3AhttpunitPS/main?label=tests)](https://cdhunt.testspace.com/projects/67973/spaces)
[![PowerShell Gallery](https://img.shields.io/powershellgallery/v/httpunitPS)](https://www.powershellgallery.com/packages/httpunitPS)
[![Downloads](https://img.shields.io/powershellgallery/dt/httpunitPS)](https://www.powershellgallery.com/packages/httpunitPS)

## Install

```powershell
Install-PSResource httpunitPS
```

Works in Windows PowerShell 5.1 and in PowerShell 7. In Windows PowerShell, use `Install-Module httpunitPS` if `Install-PSResource` is not available.

## Documentation

The [documentation](docs/README.md) has a page for every command.

## Getting started

Test one URL:

```powershell
Invoke-HttpUnit -Url https://example.com -Code 200
```

Or run all the tests in a [config file](#config-file):

```powershell
Invoke-HttpUnit -Path ./tests.toml
```

## Config file

[TOML](https://github.com/toml-lang/toml), YAML, JSON, and PSD1 formats are supported for the config file.

Each `plan` can have:

- `label` A label for documentation purposes.
- `url` The URL to retrieve. Redirects are not followed. Use `tcp://host:port` to test a connection. `udp://host:port` is accepted too, but UDP has no handshake, so it only shows that the address is routable. `tcp4`, `tcp6`, `udp4` and `udp6` select the address family.
- `ips` A list of IPs to send the URL to. Default is the first address in DNS. Otherwise the connection is made to the IP address listed, ignoring DNS. Pass `'*'` to test all resolved IPv4 addresses. Other values are expanded with the [`IPs` table](#ip-address-map).
- `code` For http/https, the expected status code, default 200.
- `string` or `text` For http/https, a string we expect to find in the result.
- `regex` For http/https, a regular expression we expect to match the result.
- `timeout` An optional timeout for the test, in seconds or in the format `"hh:mm:ss"`. Default is 3 seconds.
- `certificate` For http/https, a path to a certificate in the Windows Store to pass as a Client Certificate. If just a Thumbprint is provided, it will look in `cert:\LocalMachine\My`.
- `tags` An optional list of tags for the test. Used for when you want to only run a subset of tests with the `-tags` flag.
- `insecureSkipVerify` Will allow testing of untrusted or self-signed certificates.
- `plan.headers` For http/https, a list of keys and values to validate the response headers.

### A sample TOML config file

```toml
[[plan]]
  label = "google"
  url = "https://www.google.com"
  code = 200
  timeout = "0:0:10"
  [plan.headers]
  Server = "gws"
```

### A sample YAML config file

```yaml
Plan:
- code: 200
  label: google
  timeout: "0:0:10"
  url: https://www.google.com
  tags: [run]
```

### IP address map

An optional `IPs` table expands shorthand in `ips`. Each key is a regular expression, and each value is a list of replacements. `(a+b)` is replaced by the sum. Expansion repeats until only IP addresses and `*` remain. If several keys match, the first in ordinal order is used.

```toml
[[plan]]
  label = "web servers"
  url = "https://www.example.com"
  ips = ["16", "17"]

[IPs]
  BASEIP = ["10.0.0."]
  '^(\d+)$' = ["BASEIP$1", "BASEIP($1+64)"]
```

This tests `10.0.0.16`, `10.0.0.80`, `10.0.0.17` and `10.0.0.81`. Use `-IPMap` to add or replace entries from the command line.

## Telemetry

Every check emits an OpenTelemetry client span and metrics. Nothing is recorded until something collects them, such as the [potel](https://github.com/cdhunt/potel) module, which needs PowerShell 7.7. The source and the meter are both named `httpunitPS`.

```powershell
Import-Module potel
$resource = @{ ServiceName = 'my-checks'; Attribute = @{ 'host.name' = hostname } }

New-TracerProviderBuilder |
    Add-TracerSource -Name 'httpunitPS' |
    Add-HttpClientInstrumentation |
    Add-ResourceConfiguration @resource |
    Add-ExporterOtlpTrace http://localhost:4317 |
    Start-Tracer

New-MeterProviderBuilder 'httpunitPS' |
    Add-ResourceConfiguration @resource |
    Add-ExporterOtlpTrace http://localhost:4317 |
    Start-Meter

Invoke-HttpUnit -Path ./tests.toml

Stop-Meter
Stop-Tracer
```

| Name | Type | Description |
|---|---|---|
| `httpunit GET`, `httpunit tcp`, … | Client span | One check, with its URL, IP address, status code and result. A failed check has the status Error. |
| `httpunit.checks` | Counter | Number of checks |
| `httpunit.check.duration` | Histogram, in seconds | Duration of the checks |

The metrics have the tags `httpunit.label`, `httpunit.result` (`pass` or `fail`), `error.type`, `url.scheme`, `server.address` and `server.port`. `error.type` is `timeout`, `invalid_certificate`, `connection`, `status_code`, `text`, `regex` or `headers`.

- `Add-HttpClientInstrumentation` adds a span for the web request inside the span of the check. Use it if the tested server is traced too: the server's spans refer to the request span, which is missing without it. The request span has the status Error for every status code from 400, even if the plan expects it.
- Credentials and query values in the URL are left out of the span of the check, and so is the content of the response. Labels and paths are included.

## Differences from httpunit

- The default timeout is 3 seconds, and only the first address in DNS is tested unless `ips` contains `'*'`.
- Results are objects, so there are no equivalents of the `-v`, `-vv` and `-header` output options, and failed tests do not set an exit code.
- The `-hiera` option and the `ip` protocol are not supported.
- An invalid plan is reported and skipped instead of ending the run.

## SSL certificates

The SSLCertificate commands are now in the [PoshSSL](https://github.com/cdhunt/PoshSSL) module, which is installed and loaded with this one.

- [Get-SSLCertificate](https://github.com/cdhunt/PoshSSL/blob/main/docs/Get-SSLCertificate.md) _Get the SSL Certificate for a given host._
- [Show-SSLCertificateUI](https://github.com/cdhunt/PoshSSL/blob/main/docs/Show-SSLCertificateUI.md) _Displays a dialog box with detailed information about the specified x509 certificate._
- [Test-SSLCertificate](https://github.com/cdhunt/PoshSSL/blob/main/docs/Test-SSLCertificate.md) _Test the validity of a given certificate._

```text
PS > Get-SSLCertificate expired.badssl.com | Test-SSLCertificate -ErrorVariable validation
False
```

A validation failure produces an error message.

```text
Test-SSLCertificate: Certificate failed chain validation for 'expired.badssl.com'.
A required certificate is not within its validity period when verifying against the current system clock or the timestamp in the signed file.
```

Inspect the [certificate chain](https://learn.microsoft.com/dotnet/api/system.security.cryptography.x509certificates.x509chain) inside the ErrorRecord.

```text
PS > $validation.TargetObject.ChainElements.Certificate
Thumbprint                                Subject              EnhancedKeyUsageList
----------                                -------              --------------------
404BBD2F1F4CC2FDEEF13AABDD523EF61F1C71F3  CN=*.badssl.com, OU… {Server Authentication, Client Authentication}
339CDD57CFD5B141169B615FF31428782D1DA639  CN=COMODO RSA Domai… {Server Authentication, Client Authentication}
AFE5D244A8D1194230FF479FE2F897BBCD7A8CB4  CN=COMODO RSA Certi…
```

## Build

```powershell
./build.ps1 Build, Test
```

The module is in `publish/httpunitPS`. The build needs PowerShell 7.6 or later and the [.NET SDK](https://dotnet.microsoft.com/download) 8.0 or later. `./build.ps1 Test -TestShell powershell` runs the tests in Windows PowerShell 5.1. In PowerShell 7.7, the tests also collect telemetry with potel, and send it to OTEL_EXPORTER_OTLP_ENDPOINT if that is set. The build uses [bob.builder](https://github.com/cdhunt/bob/blob/main/builder/readme.md), and installs it if it is missing.

## Changelog and license

See the [changelog](Changelog.md) for the changes in each version. Licensed under the [Apache License 2.0](LICENSE).
