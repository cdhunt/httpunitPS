using System;
using System.Management.Automation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace HttpUnitPS
{
    /// <summary>Reads the certificate a TLS server presents, without validating it.</summary>
    internal static class CertificateClient
    {
        internal class Session
        {
            public X509Certificate2 Certificate { get; set; }
            public PSObject Properties { get; set; }
        }

        /// <summary>Accepts a host name or a URL. A port in the URL applies unless one was given.</summary>
        public static void ParseTarget(string target, int? port, out string host, out int resolvedPort)
        {
            host = target;
            resolvedPort = port ?? 443;
            if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            {
                host = uri.DnsSafeHost;
                if (port == null && uri.Port > 0) { resolvedPort = uri.Port; }
            }
        }

        public static Session Fetch(string host, int port, CancellationToken cancel)
        {
            using (var client = new TcpClient())
            using (cancel.Register(client.Dispose))
            {
                try
                {
                    return Task.Run(() => FetchAsync(client, host, port)).GetAwaiter().GetResult();
                }
                catch (Exception) when (cancel.IsCancellationRequested)
                {
                    throw new PipelineStoppedException();
                }
            }
        }

        private static async Task<Session> FetchAsync(TcpClient client, string host, int port)
        {
            await client.ConnectAsync(host, port).ConfigureAwait(false);
            using (var stream = new SslStream(client.GetStream(), true, (sender, cert, chain, errors) => true))
            {
                // SslProtocols.None lets the operating system choose.
                await stream.AuthenticateAsClientAsync(host, null, SslProtocols.None, false).ConfigureAwait(false);

                var properties = new PSObject();
                properties.Properties.Add(new PSNoteProperty("CipherAlgorithm", stream.CipherAlgorithm));
                properties.Properties.Add(new PSNoteProperty("CipherStrength", stream.CipherStrength));
                properties.Properties.Add(new PSNoteProperty("HashAlgorithm", stream.HashAlgorithm));
                properties.Properties.Add(new PSNoteProperty("HashStrength", stream.HashStrength));
                properties.Properties.Add(new PSNoteProperty("KeyExchangeAlgorithm", stream.KeyExchangeAlgorithm));
                properties.Properties.Add(new PSNoteProperty("KeyExchangeStrength", stream.KeyExchangeStrength));
                properties.Properties.Add(new PSNoteProperty("SslProtocol", stream.SslProtocol));

                return new Session
                {
                    Certificate = new X509Certificate2(stream.RemoteCertificate),
                    Properties = properties
                };
            }
        }

        /// <summary>Adds the Host note property used in Test-SSLCertificate messages.</summary>
        public static PSObject WithHost(X509Certificate2 certificate, string host)
        {
            var wrapped = PSObject.AsPSObject(certificate);
            if (wrapped.Properties["Host"] == null)
            {
                wrapped.Properties.Add(new PSNoteProperty("Host", host));
            }
            return wrapped;
        }
    }
}
