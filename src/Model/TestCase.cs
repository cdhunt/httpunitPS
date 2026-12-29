using System;
using System.Collections;
using System.Net;
using System.Text.RegularExpressions;

namespace HttpUnitPS
{
    /// <summary>One plan aimed at one IP address.</summary>
    public class TestCase
    {
        public Uri URL { get; set; }

        /// <summary>The address to connect to, or null when the host name did not resolve.</summary>
        public IPAddress IP { get; set; }

        public int Port { get; set; }
        public TestPlan Plan { get; set; }
        public bool FromDNS { get; set; }

        /// <summary>The DNS failure, if any.</summary>
        public Exception Error { get; set; }

        public HttpStatusCode ExpectCode { get; set; }
        public string ExpectText { get; set; }
        public Regex ExpectRegex { get; set; }
        public Hashtable ExpectHeaders { get; set; }
        public TimeSpan Timeout { get; set; }
    }
}
