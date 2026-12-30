# Changelog

## v2.1.0

- Feature: Checks emit OpenTelemetry client spans and metrics, which [potel](https://github.com/cdhunt/potel) can collect. This needs PowerShell 7.5 or later, and potel needs 7.7. See [Telemetry](README.md#telemetry).

## v2.0.0

- The module is now a compiled C# module. Existing parameters and aliases are unchanged.
- Change: `Get-SSLCertificate`, `Test-SSLCertificate` and `Show-SSLCertificateUI` come from the [PoshSSL](https://github.com/cdhunt/PoshSSL) module, which is installed and loaded with this one.
- Feature: Regular expression checks with `-Regex` or the `regex` plan key.
- Feature: Expand address shorthand with an `IPs` table in the config file or `-IPMap`.
- Feature: Select tests with `-IPFilter`, `-No10` and `-Protocol`.
- Feature: Test `udp` URLs, and choose the address family with `tcp4`, `tcp6`, `udp4` and `udp6`.
- Feature: Tests run concurrently. Set the maximum with `-ThrottleLimit`.
- Feature: `-Timeout` sets the default for plans in a config file. Numeric timeouts are seconds.
- Feature: `text` is accepted as well as `string` in a plan.
- Change: Redirects are no longer followed, so a plan can check for a 301. Plans that relied on the redirect target need its URL.
- Change: An invalid plan, such as one with a duplicate label or an invalid IP address, writes an error and is skipped.
- Change: TCP tests honor the timeout, report the underlying socket error, and cannot set `code`, `string` or `headers`.
- Change: `Get-SSLCertificate` writes connection failures to the error stream instead of the output stream.
- Fix: `-SkipVerify` applies to config files.
- Fix: `ServerCertificate` is the certificate from the tested address.
- Fix: The Host header includes a non-default port.
- Fix: Content headers such as `Content-Type` can be checked.
- Fix: JSON config files.
- Fix: The module can be loaded by name on Linux when installed from the PowerShell Gallery. The first 2.0.0 build, 2.0.0.1, does not have this fix.
- Requires Import-ConfigData 0.2.1.1 and PoshSSL 0.2.0 or later.

## v1.0.0

- Fix: `certficate` typo in config parser.
- Improvement: Invoke-HttpUnit pipeline input.
- Feature: Add ServerCertificate property to the TestResult object.
- Feature: Add TCP connection test.
- Feature: Add a type format file for `TestResult`

## v0.6.0

- Adds IPs functionality

## v0.5.1

- Improves support for batching in SSLCertificate commands

## v0.5

- Adds SSLCertificate commands

## v0.4

- Switch to [Import-ConfigData](https://github.com/cdhunt/Import-ConfigData) for Toml parsing
  - Which also brings PSD1 and YAML support
- Better handle of SSL failures
- Adds basic functional tests
- Updates CI
- Updates Docs

## v0.3

- Initial release
