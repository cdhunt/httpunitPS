using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace HttpUnitPS
{
    /// <summary>
    /// Maps address patterns (regular expressions) to replacement templates, and expands
    /// shorthand such as "16" into concrete IP addresses.
    /// </summary>
    public class IPMap
    {
        private const int AddressLimit = 2000;
        private const int PassLimit = 100;

        private static readonly Regex Sum = new Regex(@"\(([0-9]+)\+([0-9]+)\)", RegexOptions.CultureInvariant);

        // Ordinal key order keeps the result repeatable when several rules match.
        private readonly SortedDictionary<string, string[]> _rules =
            new SortedDictionary<string, string[]>(StringComparer.Ordinal);

        public IPMap() { }

        public IPMap(IDictionary rules)
        {
            if (rules == null) { return; }
            foreach (DictionaryEntry rule in rules)
            {
                Set(rule.Key.ToString(), ConfigReader.ToStrings(rule.Value));
            }
        }

        /// <summary>Adds a rule, replacing any rule with the same key.</summary>
        public void Set(string pattern, string[] replacements)
        {
            _rules[pattern] = replacements ?? new string[0];
        }

        internal IPMap Merge(IPMap overrides)
        {
            var merged = new IPMap();
            foreach (var rule in _rules) { merged.Set(rule.Key, rule.Value); }
            if (overrides != null)
            {
                foreach (var rule in overrides._rules) { merged.Set(rule.Key, rule.Value); }
            }
            return merged;
        }

        /// <summary>
        /// Expands an address until only IP addresses and "*" (meaning "use DNS") remain.
        /// </summary>
        public string[] Expand(string address)
        {
            var rules = new List<KeyValuePair<Regex, string[]>>();
            foreach (var rule in _rules)
            {
                try
                {
                    rules.Add(new KeyValuePair<Regex, string[]>(new Regex(rule.Key, RegexOptions.CultureInvariant), rule.Value));
                }
                catch (ArgumentException e)
                {
                    throw new FormatException($"Invalid IP map pattern '{rule.Key}': {e.Message}", e);
                }
            }

            var addresses = new List<string> { (address ?? string.Empty).Trim() };
            for (var pass = 0; ; pass++)
            {
                // The pass limit stops rules that rewrite one address forever.
                if (addresses.Count > AddressLimit || pass > PassLimit)
                {
                    throw new InvalidOperationException(
                        $"Address limit reached expanding '{address}': maybe you need ^ and $ around a regex?");
                }

                var changed = false;
                var next = new List<string>();
                foreach (var current in addresses)
                {
                    if (current == "*")
                    {
                        next.Add(current);
                    }
                    else if (TryParseAddress(current, out var ip))
                    {
                        next.Add(ip.ToString());
                    }
                    else
                    {
                        next.AddRange(ExpandOnce(current, rules));
                        changed = true;
                    }
                }

                addresses = next;
                if (!changed) { return addresses.ToArray(); }
            }
        }

        private static IEnumerable<string> ExpandOnce(string address, List<KeyValuePair<Regex, string[]>> rules)
        {
            var summed = Sum.Replace(address, m =>
            {
                if (int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var left) &&
                    int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var right))
                {
                    return ((long)left + right).ToString(CultureInfo.InvariantCulture);
                }
                return m.Value;
            });
            if (summed != address) { return new[] { summed }; }

            foreach (var rule in rules)
            {
                var results = rule.Value
                    .Select(template => rule.Key.Replace(address, template))
                    .Where(result => result != address)
                    .ToList();
                if (results.Count > 0) { return results; }
            }

            throw new FormatException($"'{address}' is not a valid IPAddress and no IP map rule matches it");
        }

        /// <summary>
        /// Strict parsing. IPAddress.TryParse alone would accept "16" as 0.0.0.16.
        /// </summary>
        internal static bool TryParseAddress(string value, out IPAddress address)
        {
            address = null;
            if (string.IsNullOrEmpty(value) || value.IndexOf('[') >= 0) { return false; }
            if (!IPAddress.TryParse(value, out var parsed)) { return false; }
            if (parsed.AddressFamily == AddressFamily.InterNetwork && parsed.ToString() != value) { return false; }

            address = parsed;
            return true;
        }
    }
}
