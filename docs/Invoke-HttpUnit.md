# Invoke-HttpUnit

This is not a 100% accurate port of httpunit. The goal of this module is to utilize Net.Http.HttpClient to more closely simulate a .Net client application. It also provides easy access to the Windows Certificate store for client certificate authentication.

## Parameters

### Parameter Set 1

- `[String]` **Url** _The URL to retrieve._ Mandatory
- `[String]` **Code** _For http/https, the expected status code, default 200._ 
- `[String]` **String** _For http/https, a string we expect to find in the result._ 
- `[String]` **Regex** _For http/https, a regular expression we expect to match the result._ 
- `[Hashtable]` **Headers** _For http/https, a hashtable to validate the response headers._ 
- `[TimeSpan]` **Timeout** _A timeout for the test, as a TimeSpan or a number of seconds. Default is 3 seconds._ 
- `[X509Certificate]` **Certificate** _For http/https, specifies the client certificate that is used for a secure web request. Enter a variable that contains a certificate._ 
- `[String]` **Method** _For http/https, the HTTP method to send._ 
- `[String[]]` **IPAddress** _Provide one or more IPAddresses to target. Pass `'*'` to test all resolved addresses. Default is first resolved address. Other values are expanded with IPMap._ 
- `[Switch]` **Quiet** _Do not output ErrorRecords for failed tests._ 

### Parameter Set 2

- `[String[]]` **Path** _Specifies a path to a configuration file with a list of tests. Supported types are .toml, .yaml, .yml, .json, and .psd1._ Mandatory, ValueFromPipeline
- `[String[]]` **Tag** _If specified, only runs plans that are tagged with one of the tags specified._ 
- `[TimeSpan]` **Timeout** _The timeout for plans that do not set their own, as a TimeSpan or a number of seconds. Default is 3 seconds._ 
- `[Switch]` **Quiet** _Do not output ErrorRecords for failed tests._ 

### Both Parameter Sets

- `[Hashtable]` **IPMap** _A hashtable of address patterns (regular expressions) and their replacements, used to expand IP addresses. Entries replace those with the same key in the IPs table of a configuration file._ 
- `[String]` **IPFilter** _Only test this IP address. If the value ends with `.`, test addresses that start with it._ 
- `[Switch]` **No10** _Do not test IP addresses that start with 10._ 
- `[String[]]` **Protocol** _Only run plans whose URL uses one of these protocols, such as https or tcp._ 
- `[Int32]` **ThrottleLimit** _The maximum number of tests to run at the same time. Default is 32._ 
- `[Switch]` **SkipVerify** _Allow testing of untrusted or self-signed certificates._ 

## Examples

### Example 1

Run an ad-hoc test against one Url.

```powershell
Invoke-HttpUnit -Url https://www.google.com -Code 200
Label                                     Result Connected GotCode GotText GotHeaders InvalidCert TimeTotal
-----                                     ------ --------- ------- ------- ---------- ----------- ---------
https://www.google.com/ (142.250.190.132)        True      True    False   False      False       00:00:00.2840173
```
### Example 2

Run all of the tests in a given config file.

```powershell
Invoke-HttpUnit -Path .\example.toml
Label                    Result           Connected GotCode GotText GotHeaders InvalidCert TimeTotal
-----                    ------           --------- ------- ------- ---------- ----------- ---------
google (142.250.190.132)                  True      True    False   False      False       00:00:00.2064638
redirect (93.184.216.34) InvalidResult    True      False   False   False      False       00:00:00.0953043
redirect (10.11.22.33)   OperationTimeout False     False   False   False      False       00:00:03.0100917
redirect (10.99.88.77)   OperationTimeout False     False   False   False      False       00:00:03.0067049
```
### Example 3

Test specific servers behind one host name, and match the response with a regular expression.

```powershell
Invoke-HttpUnit -Url https://www.example.com -IPAddress 16, 17 -IPMap @{ '^(\d+)$' = '10.0.0.$1' } -Regex 'build \d+'
```

## Links

- [https://github.com/StackExchange/httpunit](https://github.com/StackExchange/httpunit)
- [https://github.com/cdhunt/Import-ConfigData](https://github.com/cdhunt/Import-ConfigData)
- [https://github.com/cdhunt/potel](https://github.com/cdhunt/potel)

## Notes

A `$null` Results property signifies no error and all specified test criteria passed.

You can use the common variable _OutVariable_ to save the test results.
Each TestResult object has a Response property with the raw response from the server.
For HTTPS tests, the TestResult object will have the ServerCertificate populated with the certificate presented by the server.

In PowerShell 7.5 and later, each check emits an OpenTelemetry client span and metrics from the source and meter `httpunitPS`.
They are only recorded when something collects them, such as the potel module. See [Telemetry](../README.md#telemetry).
