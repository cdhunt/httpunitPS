using System;
using System.Management.Automation;
using System.Security.Cryptography.X509Certificates;

namespace HttpUnitPS
{
    /// <summary>The outcome of one test case. A null Result means every requested check passed.</summary>
    public class TestResult
    {
        public TestResult() { }

        public TestResult(string label) { Label = label; }

        public string Label { get; set; }
        public ErrorRecord Result { get; set; }
        public object Response { get; set; }
        public bool Connected { get; set; }
        public bool GotCode { get; set; }
        public bool GotText { get; set; }
        public bool GotRegex { get; set; }
        public bool GotHeaders { get; set; }
        public bool InvalidCert { get; set; }
        public X509Certificate2 ServerCertificate { get; set; }
        public TimeSpan TimeTotal { get; set; }
    }
}
