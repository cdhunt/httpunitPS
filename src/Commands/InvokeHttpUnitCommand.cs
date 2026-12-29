using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Management.Automation;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace HttpUnitPS.Commands
{
    [Cmdlet(VerbsLifecycle.Invoke, "HttpUnit", DefaultParameterSetName = UrlSet)]
    [Alias("httpunit", "Test-Http", "ihu")]
    [OutputType(typeof(TestResult))]
    public class InvokeHttpUnitCommand : PSCmdlet, IDisposable
    {
        private const string UrlSet = "url";
        private const string ConfigSet = "config-file";

        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();

        [Parameter(Mandatory = true, Position = 0, ParameterSetName = ConfigSet, ValueFromPipeline = true,
            ValueFromPipelineByPropertyName = true, HelpMessage = "Path to one or more locations.")]
        [Alias("PSPath")]
        [ValidateNotNullOrEmpty]
        public string[] Path { get; set; }

        [Parameter(Position = 1, ParameterSetName = ConfigSet)]
        [ValidateNotNullOrEmpty]
        public string[] Tag { get; set; }

        [Parameter(Mandatory = true, Position = 0, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        [Alias("Address", "ComputerName")]
        public string Url { get; set; }

        [Parameter(Position = 1, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        [Alias("StatusCode")]
        public string Code { get; set; }

        [Parameter(Position = 2, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        [Alias("Text")]
        public string String { get; set; }

        [Parameter(Position = 3, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        public Hashtable Headers { get; set; }

        [Parameter(Position = 4, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        [Parameter(ParameterSetName = ConfigSet)]
        [TimeoutTransformation]
        public TimeSpan Timeout { get; set; }

        [Parameter(Position = 5, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        public X509Certificate Certificate { get; set; }

        [Parameter(Position = 6, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        [ValidateSet("Connect", "Delete", "Get", "Head", "Options", "Patch", "Post", "Put", "Trace")]
        public string Method { get; set; }

        [Parameter(Position = 7, ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        public string[] IPAddress { get; set; }

        [Parameter(ParameterSetName = UrlSet, ValueFromPipelineByPropertyName = true)]
        public string Regex { get; set; }

        [Parameter]
        public Hashtable IPMap { get; set; }

        [Parameter]
        public string IPFilter { get; set; }

        [Parameter]
        public SwitchParameter No10 { get; set; }

        [Parameter]
        [ValidateNotNullOrEmpty]
        public string[] Protocol { get; set; }

        [Parameter]
        [ValidateRange(1, 1024)]
        public int ThrottleLimit { get; set; } = 32;

        [Parameter]
        [Alias("InsecureSkipVerify")]
        public SwitchParameter SkipVerify { get; set; }

        [Parameter]
        public SwitchParameter Quiet { get; set; }

        private bool IsBound(string name) => MyInvocation.BoundParameters.ContainsKey(name);

        protected override void BeginProcessing() => TestRunner.EnableModernTls();

        protected override void StopProcessing() => _cancel.Cancel();

        public void Dispose() => _cancel.Dispose();

        protected override void ProcessRecord()
        {
            if (ParameterSetName == UrlSet)
            {
                Run(CreateCases(UrlPlan(), new IPMap(IPMap)), !Quiet);
                return;
            }

            foreach (var path in Path)
            {
                foreach (var file in ResolveFiles(path)) { RunFile(file); }
            }
        }

        private TestPlan UrlPlan()
        {
            var url = Url;
            // Like httpunit, assume http when no scheme is given. Keep file paths as they are,
            // so they get the hint about the Path parameter.
            var isFile = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile;
            if (!isFile && !url.Contains("://")) { url = "http://" + url; }

            var plan = new TestPlan
            {
                URL = url,
                Code = Code,
                Text = String,
                Regex = Regex,
                Headers = Headers,
                ClientCertificate = Certificate,
                IPs = IPAddress,
                InsecureSkipVerify = SkipVerify
            };
            if (IsBound(nameof(Timeout))) { plan.Timeout = Timeout; }
            if (!string.IsNullOrEmpty(Method)) { plan.Method = Method; }
            return plan;
        }

        private IEnumerable<string> ResolveFiles(string path)
        {
            try
            {
                return GetResolvedProviderPathFromPSPath(path, out _);
            }
            catch (Exception e) when (e is ItemNotFoundException || e is System.Management.Automation.DriveNotFoundException)
            {
                WriteError(new ErrorRecord(e, "ConfigNotFound", ErrorCategory.ObjectNotFound, path));
                return new Collection<string>();
            }
        }

        private void RunFile(string file)
        {
            WriteDebug($"Running checks defined in '{file}'");

            List<TestPlan> plans;
            IPMap map;
            try
            {
                var config = ConfigReader.Read(InvokeCommand, file);
                plans = ConfigReader.Plans(config).ToList();
                map = ConfigReader.AddressMap(config).Merge(new IPMap(IPMap));
            }
            catch (Exception e) when (e is RuntimeException && !(e is PipelineStoppedException) || e is FormatException)
            {
                WriteError(new ErrorRecord(e, "InvalidConfig", ErrorCategory.InvalidData, file));
                return;
            }

            var cases = new List<TestCase>();
            var labels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var plan in plans.Where(MatchesTags))
            {
                if (!string.IsNullOrEmpty(plan.Label) && !labels.Add(plan.Label))
                {
                    WritePlanError(plan, new FormatException("duplicate label"));
                    continue;
                }

                if (SkipVerify) { plan.InsecureSkipVerify = true; }
                if (plan.Timeout == null && IsBound(nameof(Timeout))) { plan.Timeout = Timeout; }
                cases.AddRange(CreateCases(plan, map));
            }

            // Failures of configured plans are reported only in the result objects.
            Run(cases, false);
        }

        private bool MatchesTags(TestPlan plan)
        {
            if (Tag == null || (plan.Tags ?? new string[0]).Intersect(Tag, StringComparer.OrdinalIgnoreCase).Any())
            {
                return true;
            }
            WriteDebug($"Specified tags ({string.Join(", ", Tag)}) do not match plan '{plan.Label}'");
            return false;
        }

        private List<TestCase> CreateCases(TestPlan plan, IPMap map)
        {
            try
            {
                if (!string.IsNullOrEmpty(plan.CertificateReference))
                {
                    plan.ClientCertificate = FindCertificate(plan.CertificateReference);
                }

                var filter = new CaseFilter { Address = IPFilter, No10 = No10, Protocols = Protocol };
                var cases = plan.Cases(map, filter);
                foreach (var test in cases)
                {
                    WriteDebug($"Adding test case for '{test.URL}' at '{test.IP}'");
                    if (test.Error != null)
                    {
                        WriteVerbose($"Cannot resolve hostname '{test.URL.DnsSafeHost}'.");
                    }
                }
                return cases;
            }
            catch (Exception e) when (e is FormatException || e is InvalidOperationException || e is ArgumentException ||
                e is RuntimeException && !(e is PipelineStoppedException))
            {
                WritePlanError(plan, e);
                return new List<TestCase>();
            }
        }

        private X509Certificate FindCertificate(string reference)
        {
            var path = reference.StartsWith(@"cert:\", StringComparison.OrdinalIgnoreCase)
                ? reference
                : @"Cert:\LocalMachine\My\" + reference;
            return InvokeProvider.Item.Get(path).Select(item => item.BaseObject).OfType<X509Certificate>().FirstOrDefault()
                ?? throw new FormatException($"'{path}' is not a certificate");
        }

        private void WritePlanError(TestPlan plan, Exception error)
        {
            var name = string.IsNullOrEmpty(plan.Label) ? plan.URL : plan.Label;
            WriteError(new ErrorRecord(new FormatException($"{name}: {error.Message}", error), "InvalidPlan",
                ErrorCategory.InvalidData, plan));
        }

        /// <summary>Adds the Host note property that Test-SSLCertificate uses in its messages.</summary>
        private static void AddHost(X509Certificate2 certificate, string host)
        {
            var properties = PSObject.AsPSObject(certificate).Properties;
            if (properties["Host"] == null) { properties.Add(new PSNoteProperty("Host", host)); }
        }

        private void Run(List<TestCase> cases, bool writeErrors)
        {
            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token))
            using (var throttle = new SemaphoreSlim(ThrottleLimit))
            {
                var tasks = cases.Select(test => Task.Run(() => TestRunner.RunAsync(test, throttle, cancel.Token))).ToArray();
                try
                {
                    for (var i = 0; i < tasks.Length; i++)
                    {
                        var result = tasks[i].GetAwaiter().GetResult();
                        if (result.ServerCertificate != null)
                        {
                            AddHost(result.ServerCertificate, cases[i].URL.DnsSafeHost);
                        }
                        WriteObject(result);
                        if (writeErrors && result.Result != null) { WriteError(result.Result); }
                    }
                }
                catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
                {
                    throw new PipelineStoppedException();
                }
                finally
                {
                    // Also reached when a later command, such as Select-Object -First, ends the pipeline.
                    cancel.Cancel();
                    try { Task.WaitAll(tasks); }
                    catch (AggregateException) { }
                }
            }
        }
    }

    /// <summary>Lets -Timeout take a number of seconds. PowerShell would read it as ticks.</summary>
    internal sealed class TimeoutTransformationAttribute : ArgumentTransformationAttribute
    {
        public override object Transform(EngineIntrinsics engineIntrinsics, object inputData)
        {
            try
            {
                return ConfigReader.ToTimeout(inputData) ?? inputData;
            }
            catch (FormatException e)
            {
                throw new ArgumentTransformationMetadataException(e.Message, e);
            }
        }
    }
}
