# httpunitPS

<img src="httpunitps_small.png" style="float:right;width:90px;height:90px;padding:20px"/>

A PowerShell port of [httpunit](https://github.com/StackExchange/httpunit).

This is not a 100% accurate port of [httpunit](https://github.com/StackExchange/httpunit).
The goal of this module is to utilize `Net.Http.HttpClient` to more closely simulate a .Net client application.
It also provides easy access to the Windows Certificate store for client certificate authentication.

## CI

![GitHub Workflow Status (with event)](https://img.shields.io/github/actions/workflow/status/cdhunt/httpunitps/powershell.yml?style=flat&logo=github)
[![Testspace pass ratio](https://img.shields.io/testspace/pass-ratio/cdhunt/cdhunt%3AhttpunitPS/main)](https://cdhunt.testspace.com/projects/67973/spaces)
[![PowerShell Gallery](https://img.shields.io/powershellgallery/v/httpunitps.svg?color=%235391FE&label=PowerShellGallery&logo=powershell&style=flat)](https://www.powershellgallery.com/packages/httpunitPS)

![Build history](https://buildstats.info/github/chart/cdhunt/httpunitPS?branch=main)


## Install

`Install-Module -Name httpunitPS` or `Install-PSResource -Name httpunitPS`

![PowerShell Gallery](https://img.shields.io/powershellgallery/dt/httpunitps?color=%235391FE&style=flat)

## Docs

[Full Docs](docs)

### Config File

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

#### A sample TOML config file

```toml
[[plan]]
  label = "google"
  url = "https://www.google.com"
  code = 200
  timeout = "0:0:10"
  [plan.headers]
  Server = "gws"
```

#### A sample YAML config file

```yaml
Plan:
- code: 200
  label: google
  timeout: "0:0:10"
  url: https://www.google.com
  tags: [run]
```

#### IP address map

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

### Differences from httpunit

- The default timeout is 3 seconds, and only the first address in DNS is tested unless `ips` contains `'*'`.
- Results are objects, so there are no equivalents of the `-v`, `-vv` and `-header` output options, and failed tests do not set an exit code.
- The `-hiera` option and the `ip` protocol are not supported.
- An invalid plan is reported and skipped instead of ending the run.

### Building

`./build.ps1 Build` needs PowerShell 7.6 or later and the [.NET SDK](https://dotnet.microsoft.com/download) 8.0 or later. `./build.ps1 Test` runs the tests, and `./build.ps1 Test -TestShell powershell` runs them in Windows PowerShell 5.1. The build uses [bob.builder](https://github.com/cdhunt/bob), and installs it if it is missing.

### SSL certificates

The SSLCertificate commands are now in the [PoshSSL](https://github.com/cdhunt/PoshSSL) module, which is installed and loaded with this one.

- [Get-SSLCertificate](https://github.com/cdhunt/PoshSSL/blob/main/docs/Get-SSLCertificate.md) _Get the SSL Certificate for given host._
- [Show-SSLCertificateUI](https://github.com/cdhunt/PoshSSL/blob/main/docs/Show-SSLCertificateUI.md) _Displays a dialog box with detailed information about the specified x509 certificate._
- [Test-SSLCertificate](https://github.com/cdhunt/PoshSSL/blob/main/docs/Test-SSLCertificate.md) _Test the validitiy of a given certificate._

```powershell
PS > Get-SSLCertificate expired.badssl.com | Test-SSLCertificate -ErrorVariable validation
False
```

Validation failures produces an error message.

```text
Test-SSLCertificate: Certificate failed chain validation:
A required certificate is not within its validity period when verifying against the current system clock or the timestamp in the signed file.
```

Inspect the [certificate chain](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.x509chain) inside the ErrorRecord.

```powershell
PS > $validation.TargetObject.ChainElements.Certificate
Thumbprint                                Subject              EnhancedKeyUsageList
----------                                -------              --------------------
404BBD2F1F4CC2FDEEF13AABDD523EF61F1C71F3  CN=*.badssl.com, OU… {Server Authentication, Client Authentication}
339CDD57CFD5B141169B615FF31428782D1DA639  CN=COMODO RSA Domai… {Server Authentication, Client Authentication}
AFE5D244A8D1194230FF479FE2F897BBCD7A8CB4  CN=COMODO RSA Certi…
```
