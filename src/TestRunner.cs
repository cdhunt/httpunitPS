using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Management.Automation;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace HttpUnitPS
{
    /// <summary>Executes test cases. Nothing here may use the PowerShell pipeline or session.</summary>
    internal static class TestRunner
    {
        private const SecurityProtocolType Tls12 = (SecurityProtocolType)3072;
        private const SecurityProtocolType Tls13 = (SecurityProtocolType)12288;

        /// <summary>Windows PowerShell may still default to obsolete TLS versions.</summary>
        public static void EnableModernTls()
        {
            if (!RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal))
            {
                return;
            }
            try { ServicePointManager.SecurityProtocol = Tls12 | Tls13; }
            catch (NotSupportedException) { ServicePointManager.SecurityProtocol = Tls12; }
        }

        public static async Task<TestResult> RunAsync(TestCase test, SemaphoreSlim throttle, CancellationToken cancel)
        {
            await throttle.WaitAsync(cancel).ConfigureAwait(false);
            IDisposable span = null;
            try
            {
                var label = string.IsNullOrEmpty(test.Plan.Label) ? test.URL.ToString() : test.Plan.Label;
                var result = new TestResult($"{label} ({test.IP})");
                var scheme = test.URL.Scheme;
                var isHttp = TestPlan.IsHttp(scheme);
                var isSocket = TestPlan.IsTcp(scheme) || TestPlan.IsUdp(scheme);
                if (isHttp || isSocket) { span = Telemetry.Start(test); }
                var clock = Stopwatch.StartNew();

                if (isHttp)
                {
                    await TestHttpAsync(test, result, cancel).ConfigureAwait(false);
                }
                else if (isSocket)
                {
                    await TestSocketAsync(test, result, cancel).ConfigureAwait(false);
                }
                else
                {
                    var message = test.URL.IsFile
                        ? $"URL Scheme '{scheme}' is not supported. Did you mean to use the -Path parameter?"
                        : $"no test function implemented for URL Scheme '{scheme}'";
                    result.Label = label;
                    result.Result = Failure(message, "100", ErrorCategory.InvalidData, test.URL);
                }

                result.TimeTotal = clock.Elapsed;
                if (isHttp || isSocket) { Telemetry.Record(span, test, result); }
                return result;
            }
            finally
            {
                span?.Dispose();
                throttle.Release();
            }
        }

        private static async Task TestSocketAsync(TestCase test, TestResult result, CancellationToken cancel)
        {
            if (test.Error != null)
            {
                result.Result = new ErrorRecord(test.Error, "10", ErrorCategory.ConnectionError, test.URL);
                return;
            }

            var udp = TestPlan.IsUdp(test.URL.Scheme);
            using (var socket = new Socket(test.IP.AddressFamily,
                udp ? SocketType.Dgram : SocketType.Stream,
                udp ? ProtocolType.Udp : ProtocolType.Tcp))
            using (var delayCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                try
                {
                    var connect = Task.Factory.FromAsync(
                        socket.BeginConnect(test.IP, test.Port, null, null), socket.EndConnect);
                    var delay = Task.Delay(test.Timeout, delayCancel.Token);

                    if (await Task.WhenAny(connect, delay).ConfigureAwait(false) != connect)
                    {
                        // Closing the socket faults the pending connect, so observe that exception.
                        _ = connect.ContinueWith(t => t.Exception, TaskScheduler.Default);
                        cancel.ThrowIfCancellationRequested();
                        result.Result = Timeout("Connection", test, test.URL);
                        return;
                    }

                    delayCancel.Cancel();
                    await connect.ConfigureAwait(false);
                    result.Connected = true;
                }
                catch (SocketException e)
                {
                    result.Result = new ErrorRecord(e, "10", ErrorCategory.ConnectionError, test.URL);
                }
            }
        }

        private static async Task TestHttpAsync(TestCase test, TestResult result, CancellationToken cancel)
        {
            string certificateError = null;

            using (var handler = new HttpClientHandler())
            using (var client = new HttpClient(handler))
            {
                handler.AllowAutoRedirect = false;
                // .NET Framework shares a limit of two connections per server by default.
                handler.MaxConnectionsPerServer = int.MaxValue;
                handler.ServerCertificateCustomValidationCallback = (message, certificate, chain, errors) =>
                {
                    if (certificate != null) { result.ServerCertificate = new X509Certificate2(certificate); }
                    if (errors == SslPolicyErrors.None || test.Plan.InsecureSkipVerify) { return true; }
                    certificateError = DescribeCertificateErrors(chain, errors);
                    return false;
                };
                if (test.Plan.ClientCertificate != null)
                {
                    handler.ClientCertificates.Add(test.Plan.ClientCertificate);
                }
                client.Timeout = test.Timeout;

                var request = CreateRequest(test);
                try
                {
                    // The body is buffered here, so the timeout covers it too.
                    var response = await client.SendAsync(request, cancel).ConfigureAwait(false);
                    result.Response = response;
                    result.Connected = true;
                    await CheckResponseAsync(test, result, response).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    result.Result = Timeout("Request", test, request);
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    result.InvalidCert = certificateError != null;
                    var cause = certificateError != null
                        ? new System.Security.Authentication.AuthenticationException(certificateError, e)
                        : e.GetBaseException();
                    result.Result = new ErrorRecord(cause, "5", ErrorCategory.ConnectionError, request);
                }
            }
        }

        private static HttpRequestMessage CreateRequest(TestCase test)
        {
            var method = new HttpMethod(test.Plan.Method.ToUpperInvariant());

            // Without an address the URL is used as is. A proxy may still be able to resolve it.
            if (test.IP == null || test.URL.DnsSafeHost == test.IP.ToString())
            {
                return new HttpRequestMessage(method, test.URL);
            }

            // Connect to the chosen address. .NET takes the TLS server name from the Host header.
            var target = new UriBuilder(test.URL) { Host = test.IP.ToString() }.Uri;
            var request = new HttpRequestMessage(method, target);
            request.Headers.Host = test.URL.HostNameType == UriHostNameType.Dns
                ? test.URL.IdnHost + (test.URL.IsDefaultPort ? string.Empty : ":" + test.URL.Port)
                : test.URL.Authority;
            return request;
        }

        /// <summary>Runs every requested check. The last failure is the one reported.</summary>
        private static async Task CheckResponseAsync(TestCase test, TestResult result, HttpResponseMessage response)
        {
            if (response.StatusCode == test.ExpectCode)
            {
                result.GotCode = true;
            }
            else
            {
                result.Result = Failure($"Unexpected status code: {response.StatusCode}", "1",
                    ErrorCategory.InvalidResult, response);
            }

            var checkText = !string.IsNullOrEmpty(test.ExpectText);
            if (checkText || test.ExpectRegex != null)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var excerpt = body.Length > 250 ? body.Substring(0, 250) : body;

                if (checkText)
                {
                    result.GotText = body.Contains(test.ExpectText);
                    if (!result.GotText)
                    {
                        result.Result = Failure($"Response does not contain text [{test.ExpectText}]: {excerpt}", "2",
                            ErrorCategory.InvalidResult, response);
                    }
                }

                if (test.ExpectRegex != null)
                {
                    result.GotRegex = test.ExpectRegex.IsMatch(body);
                    if (!result.GotRegex)
                    {
                        result.Result = Failure($"Response does not match regex [{test.ExpectRegex}]: {excerpt}", "6",
                            ErrorCategory.InvalidResult, response);
                    }
                }
            }

            if (test.ExpectHeaders != null)
            {
                var mismatches = CheckHeaders(test.ExpectHeaders, response).ToList();
                result.GotHeaders = mismatches.Count == 0;
                if (!result.GotHeaders)
                {
                    result.Result = Failure($"Response headers do not match: {string.Join("; ", mismatches)}", "3",
                        ErrorCategory.InvalidResult, response.Headers);
                }
            }
        }

        private static IEnumerable<string> CheckHeaders(Hashtable expected, HttpResponseMessage response)
        {
            foreach (DictionaryEntry entry in expected)
            {
                var name = entry.Key.ToString();
                var pattern = Convert.ToString(entry.Value, CultureInfo.InvariantCulture);
                var values = Find(response.Headers, name) ?? Find(response.Content?.Headers, name);

                if (values == null)
                {
                    yield return $"Header '{name}' does not exist";
                    continue;
                }

                // .NET splits some headers, such as Server, so also try the whole value.
                var wildcard = new WildcardPattern(pattern, WildcardOptions.IgnoreCase | WildcardOptions.CultureInvariant);
                if (!values.Any(wildcard.IsMatch) &&
                    !wildcard.IsMatch(string.Join(" ", values)) &&
                    !wildcard.IsMatch(string.Join(", ", values)))
                {
                    yield return $"{name}={string.Join(", ", values)}, Expecting {pattern}";
                }
            }
        }

        private static string[] Find(HttpHeaders headers, string name) =>
            headers?.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase))
                .Select(h => h.Value.ToArray())
                .FirstOrDefault();

        private static string DescribeCertificateErrors(X509Chain chain, SslPolicyErrors errors)
        {
            if ((errors & SslPolicyErrors.RemoteCertificateChainErrors) != 0 && chain?.ChainStatus.Length > 0)
            {
                var statuses = string.Join(", ", chain.ChainStatus.Select(s => s.Status));
                return $"The remote certificate is invalid because of errors in the certificate chain: {statuses}";
            }
            return $"The remote certificate is invalid according to the validation procedure: {errors}";
        }

        private static ErrorRecord Timeout(string what, TestCase test, object target)
        {
            var seconds = test.Timeout.TotalSeconds.ToString("N2", CultureInfo.CurrentCulture);
            return new ErrorRecord(new TimeoutException($"{what} timed out after {seconds}s"), "4",
                ErrorCategory.OperationTimeout, target);
        }

        private static ErrorRecord Failure(string message, string id, ErrorCategory category, object target) =>
            new ErrorRecord(new Exception(message), id, category, target);
    }
}
