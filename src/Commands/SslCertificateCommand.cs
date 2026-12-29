using System;
using System.Management.Automation;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace HttpUnitPS.Commands
{
    /// <summary>Shared certificate retrieval for the SSLCertificate commands.</summary>
    public abstract class SslCertificateCommand : PSCmdlet, IDisposable
    {
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();

        protected override void StopProcessing() => _cancel.Cancel();

        public void Dispose() => _cancel.Dispose();

        /// <summary>Returns null after writing an error if the certificate cannot be read.</summary>
        internal CertificateClient.Session Fetch(string target, int port, out string host)
        {
            var bound = MyInvocation.BoundParameters.ContainsKey("Port");
            CertificateClient.ParseTarget(target, bound ? port : (int?)null, out host, out var actualPort);
            WriteVerbose($"ComputerName = {host}");
            try
            {
                var session = CertificateClient.Fetch(host, actualPort, _cancel.Token);
                CertificateClient.WithHost(session.Certificate, host);
                return session;
            }
            catch (Exception e) when (!(e is PipelineStoppedException))
            {
                WriteError(new ErrorRecord(e.GetBaseException(), "CertificateUnavailable",
                    ErrorCategory.ConnectionError, target));
                return null;
            }
        }
    }

    [Cmdlet(VerbsCommon.Get, "SSLCertificate")]
    [OutputType(typeof(X509Certificate2))]
    public class GetSslCertificateCommand : SslCertificateCommand
    {
        [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
        [Alias("Address", "Url")]
        public string ComputerName { get; set; }

        [Parameter(Position = 1, ValueFromPipelineByPropertyName = true)]
        [ValidateRange(1, 65535)]
        public int Port { get; set; } = 443;

        [Parameter(ValueFromPipelineByPropertyName = true)]
        public string OutSslStreamVariable { get; set; }

        protected override void ProcessRecord()
        {
            var session = Fetch(ComputerName, Port, out var host);
            if (session == null) { return; }

            object Value(string name) => session.Properties.Properties[name].Value;
            WriteVerbose($"Cipher: {Value("CipherAlgorithm")} strength {Value("CipherStrength")}");
            WriteVerbose($"Hash: {Value("HashAlgorithm")} strength {Value("HashStrength")}");
            WriteVerbose($"Key exchange: {Value("KeyExchangeAlgorithm")} strength {Value("KeyExchangeStrength")}");
            WriteVerbose($"Protocol: {Value("SslProtocol")}");

            if (!string.IsNullOrEmpty(OutSslStreamVariable))
            {
                SessionState.PSVariable.Set("global:" + OutSslStreamVariable, session.Properties);
            }

            WriteObject(CertificateClient.WithHost(session.Certificate, host));
        }
    }

    [Cmdlet(VerbsDiagnostic.Test, "SSLCertificate", DefaultParameterSetName = "Certificate")]
    [OutputType(typeof(bool))]
    public class TestSslCertificateCommand : SslCertificateCommand
    {
        [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ParameterSetName = "Certificate")]
        public X509Certificate2 Certificate { get; set; }

        [Parameter(Position = 1, ParameterSetName = "Certificate")]
        [Parameter(Position = 2, ParameterSetName = "Host")]
        public X509RevocationMode RevocationMode { get; set; } = X509RevocationMode.Online;

        [Parameter(Mandatory = true, Position = 0, ParameterSetName = "Host")]
        [Alias("Address", "Url")]
        public string ComputerName { get; set; }

        [Parameter(Position = 1, ParameterSetName = "Host")]
        [ValidateRange(1, 65535)]
        public int Port { get; set; } = 443;

        protected override void ProcessRecord()
        {
            var certificate = Certificate;
            if (ParameterSetName == "Host")
            {
                certificate = Fetch(ComputerName, Port, out _)?.Certificate;
                if (certificate == null) { return; }
            }

            // Not disposed: the chain is the error's TargetObject.
            var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = RevocationMode;
            var valid = chain.Build(certificate);
            if (!valid)
            {
                var name = PSObject.AsPSObject(certificate).Properties["Host"]?.Value ?? certificate.Subject;
                var details = string.Join(Environment.NewLine,
                    Array.ConvertAll(chain.ChainStatus, status => status.StatusInformation));
                WriteError(new ErrorRecord(
                    new Exception($"Certificate failed chain validation for '{name}'.{Environment.NewLine}{details}"),
                    "100", ErrorCategory.SecurityError, chain));
            }
            WriteObject(valid);
        }
    }

    [Cmdlet(VerbsCommon.Show, "SSLCertificateUI", DefaultParameterSetName = "Certificate")]
    public class ShowSslCertificateUICommand : SslCertificateCommand
    {
        private const string TypeName = "System.Security.Cryptography.X509Certificates.X509Certificate2UI";

        [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ParameterSetName = "Certificate")]
        public X509Certificate2 Certificate { get; set; }

        [Parameter(Mandatory = true, Position = 0, ParameterSetName = "Host")]
        [Alias("Address", "Url")]
        public string ComputerName { get; set; }

        [Parameter(Position = 1, ParameterSetName = "Host")]
        [ValidateRange(1, 65535)]
        public int Port { get; set; } = 443;

        protected override void ProcessRecord()
        {
            // The type is not part of .NET Standard: PowerShell 7 and .NET Framework keep it in different assemblies.
            var type = Type.GetType(TypeName + ", System.Windows.Extensions") ??
                Type.GetType(TypeName + ", System.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a");
            var display = type?.GetMethod("DisplayCertificate", new[] { typeof(X509Certificate2) });
            if (display == null)
            {
                ThrowTerminatingError(new ErrorRecord(
                    new PlatformNotSupportedException("The certificate dialog is only available on Windows."),
                    "CertificateUIUnavailable", ErrorCategory.NotImplemented, null));
            }

            var certificate = ParameterSetName == "Host"
                ? Fetch(ComputerName, Port, out _)?.Certificate
                : Certificate;
            if (certificate != null) { display.Invoke(null, new object[] { certificate }); }
        }
    }
}
