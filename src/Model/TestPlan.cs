using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace HttpUnitPS
{
    /// <summary>A test definition. It expands to one test case per target IP address.</summary>
    public class TestPlan
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

        public string Label { get; set; }
        public string URL { get; set; }
        public string Method { get; set; } = "Get";
        public string[] IPs { get; set; }
        public string[] Tags { get; set; }

        /// <summary>Expected status code, as a number or name. Empty means 200.</summary>
        public string Code { get; set; }

        public string Text { get; set; }
        public string Regex { get; set; }
        public Hashtable Headers { get; set; }
        public bool InsecureSkipVerify { get; set; }
        public X509Certificate ClientCertificate { get; set; }
        public TimeSpan? Timeout { get; set; }

        internal string CertificateReference { get; set; }

        internal static bool IsHttp(string scheme) => scheme == "http" || scheme == "https";

        internal static bool IsTcp(string scheme) => scheme == "tcp" || scheme == "tcp4" || scheme == "tcp6";

        internal static bool IsUdp(string scheme) => scheme == "udp" || scheme == "udp4" || scheme == "udp6";

        /// <summary>Builds the test cases. Throws when the plan itself is invalid.</summary>
        internal List<TestCase> Cases(IPMap map, CaseFilter filter)
        {
            var cases = new List<TestCase>();

            if (!Uri.TryCreate(URL, UriKind.Absolute, out var uri))
            {
                throw new FormatException($"'{URL}' is not a valid absolute URL");
            }
            if (!filter.IncludesProtocol(uri.Scheme)) { return cases; }

            var isSocket = IsTcp(uri.Scheme) || IsUdp(uri.Scheme);
            if (!isSocket && !IsHttp(uri.Scheme))
            {
                // Reported by the runner as a failed result.
                cases.Add(new TestCase { URL = uri, Plan = this });
                return cases;
            }

            if (isSocket) { ValidateSocketPlan(uri); }

            var timeout = Timeout ?? DefaultTimeout;
            if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue)
            {
                throw new FormatException($"Timeout '{timeout}' is out of range");
            }

            var code = HttpStatusCode.OK;
            if (!string.IsNullOrWhiteSpace(Code) && !Enum.TryParse(Code.Trim(), true, out code))
            {
                throw new FormatException($"Bad status code '{Code}'");
            }

            Regex regex = null;
            if (!string.IsNullOrEmpty(Regex))
            {
                try { regex = new Regex(Regex, RegexOptions.CultureInvariant); }
                catch (ArgumentException e) { throw new FormatException($"Bad regex: {e.Message}", e); }
            }

            void Add(IPAddress ip, bool fromDns, Exception error)
            {
                if (ip != null && !filter.IncludesAddress(ip)) { return; }
                cases.Add(new TestCase
                {
                    URL = uri,
                    IP = ip,
                    Port = uri.Port,
                    Plan = this,
                    FromDNS = fromDns,
                    Error = error,
                    ExpectCode = code,
                    ExpectText = Text,
                    ExpectRegex = regex,
                    ExpectHeaders = Headers,
                    Timeout = timeout
                });
            }

            void AddResolved(bool all)
            {
                IPAddress[] addresses;
                try
                {
                    addresses = Resolve(uri);
                }
                catch (Exception e) when (e is SocketException || e is ArgumentException)
                {
                    Add(null, true, e);
                    return;
                }
                foreach (var ip in all ? addresses : addresses.Take(1)) { Add(ip, true, null); }
            }

            if (IPs == null || IPs.Length == 0)
            {
                AddResolved(false);
                return cases;
            }

            foreach (var address in IPs.SelectMany(map.Expand))
            {
                if (address == "*")
                {
                    AddResolved(true);
                    continue;
                }

                var ip = IPAddress.Parse(address);
                var family = RequiredFamily(uri.Scheme);
                if (family != null && ip.AddressFamily != family)
                {
                    throw new FormatException($"Address '{ip}' cannot be used with '{uri.Scheme}'");
                }
                Add(ip, false, null);
            }
            return cases;
        }

        private void ValidateSocketPlan(Uri uri)
        {
            if (uri.Port <= 0) { throw new FormatException($"'{URL}' must specify a port"); }
            if (uri.AbsolutePath.Trim('/').Length > 0 || uri.Query.Length > 0)
            {
                throw new FormatException($"Path and query are not allowed for {uri.Scheme}");
            }
            if (!string.IsNullOrWhiteSpace(Code) || !string.IsNullOrEmpty(Text) ||
                !string.IsNullOrEmpty(Regex) || Headers?.Count > 0)
            {
                throw new FormatException($"Code, text, regex and headers are not allowed for {uri.Scheme}");
            }
        }

        private static AddressFamily? RequiredFamily(string scheme)
        {
            if (scheme.EndsWith("4", StringComparison.Ordinal)) { return AddressFamily.InterNetwork; }
            if (scheme.EndsWith("6", StringComparison.Ordinal)) { return AddressFamily.InterNetworkV6; }
            return null;
        }

        private static IPAddress[] Resolve(Uri uri)
        {
            var family = RequiredFamily(uri.Scheme);
            var resolved = IPAddress.TryParse(uri.DnsSafeHost, out var literal)
                ? new[] { literal }
                : Dns.GetHostAddresses(uri.DnsSafeHost);

            var matches = resolved.Where(ip => ip.AddressFamily == (family ?? AddressFamily.InterNetwork)).ToArray();

            // IPv4 is preferred, but an IPv6-only host is still testable.
            if (matches.Length == 0 && family == null) { matches = resolved; }
            if (matches.Length == 0) { throw new SocketException((int)SocketError.NoData); }
            return matches;
        }
    }

    /// <summary>Command line filters applied while cases are generated.</summary>
    internal class CaseFilter
    {
        public string Address { get; set; }
        public bool No10 { get; set; }
        public string[] Protocols { get; set; }

        public bool IncludesProtocol(string scheme) =>
            Protocols == null || Protocols.Length == 0 ||
            Protocols.Contains(scheme, StringComparer.OrdinalIgnoreCase);

        public bool IncludesAddress(IPAddress ip)
        {
            var value = ip.ToString();
            if (No10 && value.StartsWith("10.", StringComparison.Ordinal)) { return false; }
            if (string.IsNullOrEmpty(Address)) { return true; }
            return Address.EndsWith(".", StringComparison.Ordinal)
                ? value.StartsWith(Address, StringComparison.Ordinal)
                : string.Equals(value, Address, StringComparison.OrdinalIgnoreCase);
        }
    }
}
