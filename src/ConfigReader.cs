using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;

namespace HttpUnitPS
{
    /// <summary>Reads configuration files through the Import-ConfigData module.</summary>
    internal static class ConfigReader
    {
        // Import-ConfigData returns only the last top level table of a TOML file, which would lose
        // either [[plan]] or [IPs], so TOML is read with the Tomlyn library that module loads.
        // It also ignores .json. JSON is valid YAML, so its powershell-yaml dependency can read it.
        private const string Script = @"
param($Path)
$extension = [IO.Path]::GetExtension($Path)
$config = if ($extension -eq '.toml' -and ('Tomlyn.Toml' -as [type])) {
    , [Tomlyn.Toml]::ToModel((Get-Content -LiteralPath $Path -Raw -ErrorAction Stop))
} elseif ($extension -eq '.json') {
    ConvertFrom-Yaml -Yaml (Get-Content -LiteralPath $Path -Raw -ErrorAction Stop)
} else {
    Import-ConfigData -Path $Path -ErrorAction Stop
}
# Wrapped, because InvokeScript would enumerate the TOML table.
@{ config = $config }";

        public static Dictionary<string, object> Read(CommandInvocationIntrinsics invoke, string path)
        {
            var output = invoke.InvokeScript(Script, true, PipelineResultTypes.None, null, path);
            var config = ToTable(ToTable(output.FirstOrDefault())?["config"]);
            if (config == null || !config.ContainsKey("plan"))
            {
                throw new FormatException($"No plans found in '{path}'");
            }
            return config;
        }

        public static IEnumerable<TestPlan> Plans(Dictionary<string, object> config)
        {
            var value = Unwrap(config["plan"]);
            // A single plan may be written as a table instead of a list.
            var single = ToTable(value);
            var tables = single != null ? new object[] { single } : (value as IEnumerable)?.Cast<object>();
            return (tables ?? new object[0]).Select(ToTable).Where(table => table != null).Select(ToPlan);
        }

        public static IPMap AddressMap(Dictionary<string, object> config)
        {
            var map = new IPMap();
            if (config.TryGetValue("IPs", out var value) && ToTable(value) is Dictionary<string, object> rules)
            {
                foreach (var rule in rules) { map.Set(rule.Key, ToStrings(rule.Value)); }
            }
            return map;
        }

        private static TestPlan ToPlan(Dictionary<string, object> table)
        {
            string Text(string key) => table.TryGetValue(key, out var v) ? ToText(v) : null;

            var plan = new TestPlan
            {
                Label = Text("label"),
                URL = Text("url"),
                Code = Text("code"),
                Text = Text("text") ?? Text("string"),
                Regex = Text("regex"),
                CertificateReference = Text("certificate")
            };

            if (Text("method") is string method) { plan.Method = method; }
            if (table.TryGetValue("tags", out var tags)) { plan.Tags = ToStrings(tags); }
            if (table.TryGetValue("ips", out var ips)) { plan.IPs = ToStrings(ips); }
            if (table.TryGetValue("timeout", out var timeout)) { plan.Timeout = ToTimeout(timeout); }
            if (table.TryGetValue("insecureSkipVerify", out var skip))
            {
                plan.InsecureSkipVerify = bool.TryParse(ToText(skip), out var parsed)
                    ? parsed
                    : LanguagePrimitives.ConvertTo<bool>(skip);
            }
            if (table.TryGetValue("headers", out var headers) && ToTable(headers) is Dictionary<string, object> expected)
            {
                plan.Headers = new Hashtable(StringComparer.OrdinalIgnoreCase);
                foreach (var header in expected) { plan.Headers[header.Key] = ToText(header.Value); }
            }
            return plan;
        }

        /// <summary>Numbers are seconds. Other values use the "hh:mm:ss" format.</summary>
        public static TimeSpan? ToTimeout(object value)
        {
            value = Unwrap(value);
            if (value is TimeSpan span) { return span; }

            var text = ToText(value)?.Trim();
            if (string.IsNullOrEmpty(text)) { return null; }
            try
            {
                if (double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out var seconds))
                {
                    return seconds == 0 ? (TimeSpan?)null : TimeSpan.FromSeconds(seconds);
                }
                return TimeSpan.Parse(text, CultureInfo.InvariantCulture);
            }
            catch (Exception e) when (e is FormatException || e is OverflowException || e is ArgumentException)
            {
                throw new FormatException($"Bad timeout '{text}'", e);
            }
        }

        public static string[] ToStrings(object value)
        {
            value = Unwrap(value);
            if (value == null) { return new string[0]; }
            if (value is string || !(value is IEnumerable items)) { return new[] { ToText(value) }; }
            return items.Cast<object>().Select(ToText).Where(text => text != null).ToArray();
        }

        private static string ToText(object value)
        {
            value = Unwrap(value);
            return value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        /// <summary>Copies any of the parsers' table types to a case-insensitive dictionary.</summary>
        private static Dictionary<string, object> ToTable(object value)
        {
            value = Unwrap(value);
            var table = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            switch (value)
            {
                case IEnumerable<KeyValuePair<string, object>> pairs:
                    foreach (var pair in pairs) { table[pair.Key] = pair.Value; }
                    return table;
                case IDictionary dictionary:
                    foreach (DictionaryEntry entry in dictionary) { table[entry.Key.ToString()] = entry.Value; }
                    return table;
                default:
                    return null;
            }
        }

        private static object Unwrap(object value) =>
            value is PSObject wrapped && !(wrapped.BaseObject is PSCustomObject) ? wrapped.BaseObject : value;
    }
}
