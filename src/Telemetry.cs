using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;

namespace HttpUnitPS
{
    /// <summary>
    /// Emits a client span and metrics for each check. An OpenTelemetry SDK, such as the potel module, collects them by name.
    /// </summary>
    /// <remarks>
    /// PowerShell provides System.Diagnostics.DiagnosticSource, but Windows PowerShell does not have it. Types of that
    /// assembly may only be used inside <see cref="Emitter"/>, which is never touched when the assembly is missing.
    /// </remarks>
    internal static class Telemetry
    {
        private const string Name = "httpunitPS";

        private static readonly bool Enabled = CanEmit();

        /// <summary>Starts the span of a check. Returns null when nothing collects it.</summary>
        public static IDisposable Start(TestCase test) => Enabled ? Emitter.Start(test) : null;

        /// <summary>Records the outcome. The caller still has to dispose of the span.</summary>
        public static void Record(IDisposable span, TestCase test, TestResult result)
        {
            if (Enabled) { Emitter.Record(span, test, result); }
        }

        private static bool CanEmit()
        {
            try
            {
                Emitter.Load();
                return true;
            }
            catch (Exception e) when (e is IOException || e is TypeLoadException || e is TypeInitializationException ||
                e is MissingMemberException)
            {
                // The assembly is missing or too old.
                return false;
            }
        }

        private static string ErrorType(TestResult result)
        {
            if (result.Result == null) { return null; }
            if (result.InvalidCert) { return "invalid_certificate"; }

            // These are the ids that TestRunner gives to its errors.
            switch (result.Result.FullyQualifiedErrorId)
            {
                case "1": return "status_code";
                case "2": return "text";
                case "3": return "headers";
                case "4": return "timeout";
                case "6": return "regex";
                default: return "connection";
            }
        }

        /// <summary>The URL without credentials and query values, which may be secret.</summary>
        private static string SafeUrl(Uri url) =>
            $"{url.Scheme}://{url.Authority}{url.AbsolutePath}{(url.Query.Length > 1 ? "?*" : string.Empty)}";

        private static class Emitter
        {
            private static readonly string Version = typeof(Telemetry).Assembly.GetName().Version.ToString();
            private static readonly ActivitySource Source = new ActivitySource(Name, Version);
            private static readonly Meter Meter = new Meter(Name, Version);

            private static readonly Counter<long> Checks =
                Meter.CreateCounter<long>("httpunit.checks", "{check}", "Checks by result");

            private static readonly Histogram<double> Duration =
                Meter.CreateHistogram("httpunit.check.duration", "s", "Duration of the checks", null,
                    new InstrumentAdvice<double>
                    {
                        HistogramBucketBoundaries = new[] { 0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10 }
                    });

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Load() => GC.KeepAlive(Duration);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static IDisposable Start(TestCase test)
            {
                var url = test.URL;
                var isHttp = TestPlan.IsHttp(url.Scheme);
                var method = test.Plan.Method.ToUpperInvariant();

                var activity = Source.StartActivity($"httpunit {(isHttp ? method : url.Scheme)}", ActivityKind.Client);
                if (activity?.IsAllDataRequested != true) { return activity; }

                activity.SetTag("url.full", SafeUrl(url));
                activity.SetTag("url.scheme", url.Scheme);
                activity.SetTag("server.address", url.IdnHost);
                activity.SetTag("server.port", url.Port);
                if (test.IP != null) { activity.SetTag("network.peer.address", test.IP.ToString()); }
                if (isHttp) { activity.SetTag("http.request.method", method); }
                if (!string.IsNullOrEmpty(test.Plan.Label)) { activity.SetTag("httpunit.label", test.Plan.Label); }
                return activity;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Record(IDisposable span, TestCase test, TestResult result)
            {
                var errorType = ErrorType(result);
                var outcome = errorType == null ? "pass" : "fail";

                if (span is Activity activity && activity.IsAllDataRequested)
                {
                    activity.SetTag("httpunit.result", outcome);
                    if (result.Response is HttpResponseMessage response)
                    {
                        activity.SetTag("http.response.status_code", (int)response.StatusCode);
                    }
                    if (errorType != null)
                    {
                        activity.SetTag("error.type", errorType);
                        // The messages of failed content checks quote the response, which may be private.
                        var quotesResponse = errorType == "text" || errorType == "regex" || errorType == "headers";
                        activity.SetStatus(ActivityStatusCode.Error,
                            quotesResponse ? errorType : result.Result.Exception.Message);
                    }
                }

                // Every combination of these is a separate series, so the path and the IP address are only in the span.
                var tags = new TagList
                {
                    { "url.scheme", test.URL.Scheme },
                    { "server.address", test.URL.IdnHost },
                    { "server.port", test.URL.Port },
                    { "httpunit.result", outcome }
                };
                if (!string.IsNullOrEmpty(test.Plan.Label)) { tags.Add("httpunit.label", test.Plan.Label); }
                if (errorType != null) { tags.Add("error.type", errorType); }

                Checks.Add(1, tags);
                Duration.Record(result.TimeTotal.TotalSeconds, tags);
            }
        }
    }
}
