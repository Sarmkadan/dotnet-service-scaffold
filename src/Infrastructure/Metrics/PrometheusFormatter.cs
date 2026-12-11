#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DotnetServiceScaffold.Infrastructure.Metrics;

/// <summary>
/// Converts the internal metrics dictionary produced by <see cref="IMetricsService"/>
/// into the Prometheus text exposition format (version 0.0.4).
///
/// Entries are grouped by metric family, so each family has exactly one HELP and one TYPE line
/// followed by all of its samples, as the exposition format requires. Counter and gauge metrics
/// contribute one sample per label set. Timer metrics contribute _sum and _count samples to a
/// summary family, and their minimum and maximum are exposed as separate gauge families
/// <c>&lt;name&gt;_min_ms</c> and <c>&lt;name&gt;_max_ms</c>. Histogram metrics contribute cumulative
/// <c>_bucket</c> samples with an <c>le</c> label, a <c>+Inf</c> bucket equal to the observation count,
/// and <c>_sum</c> and <c>_count</c> samples to a histogram family.
/// </summary>
public sealed class PrometheusFormatter : IPrometheusFormatter
{
    /// <summary>
    /// Formats the supplied metrics as a Prometheus text exposition document.
    /// </summary>
    /// <param name="metrics">
    /// The metrics to format, keyed by metric name and containing metric data produced by
    /// <see cref="IMetricsService"/>.
    /// </param>
    /// <param name="applicationName">The application name to use as the metric name prefix.</param>
    /// <returns>
    /// A Prometheus text exposition document containing the supplied metrics, or an empty string
    /// when <paramref name="metrics"/> is empty. Entries whose data cannot be read are skipped. A
    /// sample whose family was already declared with a different TYPE is dropped, because
    /// Prometheus rejects a second TYPE line for the same metric name.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="metrics"/> is <see langword="null"/>.
    /// </exception>
    public string Format(Dictionary<string, object> metrics, string applicationName = "app")
    {
        ArgumentNullException.ThrowIfNull(metrics);

        var families = new Dictionary<string, MetricFamily>(StringComparer.Ordinal);
        var prefix = SanitizeName(applicationName);

        foreach (var (rawKey, value) in metrics.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var props = ToDictionary(value);
            if (props is null)
            {
                continue;
            }

            var (baseName, labels) = ReadSeriesIdentity(rawKey, props);
            var metricName = $"{prefix}_{SanitizeName(baseName)}";
            var labelStr = labels.Count > 0
                ? "{" + string.Join(",", labels.Select(label => $"{SanitizeName(label.Key)}=\"{EscapeLabel(label.Value)}\"")) + "}"
                : string.Empty;

            var type = props.GetValueOrDefault("type")?.ToString() ?? "gauge";

            switch (type)
            {
                case "counter":
                    AddSample(families, metricName, "counter", "Counter metric.",
                        $"{metricName}_total{labelStr} {FormatValue(props.GetValueOrDefault("value"))}");
                    break;

                case "gauge":
                    AddSample(families, metricName, "gauge", "Gauge metric.",
                        $"{metricName}{labelStr} {FormatValue(props.GetValueOrDefault("value"))}");
                    break;

                case "timer":
                    AddSample(families, metricName, "summary", "Timer metric (milliseconds).",
                        $"{metricName}_sum{labelStr} {FormatValue(props.GetValueOrDefault("totalMs"))}");
                    AddSample(families, metricName, "summary", "Timer metric (milliseconds).",
                        $"{metricName}_count{labelStr} {FormatValue(props.GetValueOrDefault("count"))}");
                    AddSample(families, $"{metricName}_min_ms", "gauge", "Minimum timer duration (milliseconds).",
                        $"{metricName}_min_ms{labelStr} {FormatValue(props.GetValueOrDefault("minMs"))}");
                    AddSample(families, $"{metricName}_max_ms", "gauge", "Maximum timer duration (milliseconds).",
                        $"{metricName}_max_ms{labelStr} {FormatValue(props.GetValueOrDefault("maxMs"))}");
                    break;

                case "histogram":
                    AddHistogramSamples(families, metricName, labelStr, props);
                    break;

                default:
                    AddSample(families, metricName, "untyped", "Untyped metric.",
                        $"{metricName}{labelStr} 0");
                    break;
            }
        }

        var sb = new StringBuilder();
        foreach (var family in families.Values)
        {
            sb.AppendLine($"# HELP {family.Name} {family.Help}");
            sb.AppendLine($"# TYPE {family.Name} {family.Type}");
            foreach (var sample in family.Samples)
            {
                sb.AppendLine(sample);
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// Adds the <c>_bucket</c>, <c>_sum</c> and <c>_count</c> samples of a histogram. The bucket counts are
    /// already cumulative, so each <c>le</c> sample is written as-is, followed by the <c>+Inf</c> bucket,
    /// which equals the total observation count. An entry whose bucket arrays are missing or
    /// mismatched in length is skipped.
    /// </summary>
    private static void AddHistogramSamples(
        Dictionary<string, MetricFamily> families,
        string metricName,
        string labelStr,
        Dictionary<string, object?> props)
    {
        const string help = "Histogram metric.";

        var bounds = ReadNumbers(props.GetValueOrDefault("buckets"));
        var counts = ReadNumbers(props.GetValueOrDefault("bucketCounts"));
        if (bounds is null || counts is null || counts.Length != bounds.Length)
        {
            return;
        }

        for (var i = 0; i < bounds.Length; i++)
        {
            AddSample(families, metricName, "histogram", help,
                $"{metricName}_bucket{AppendLabel(labelStr, "le", bounds[i].ToString("G", CultureInfo.InvariantCulture))} {FormatValue(counts[i])}");
        }

        var total = FormatValue(props.GetValueOrDefault("count"));
        AddSample(families, metricName, "histogram", help,
            $"{metricName}_bucket{AppendLabel(labelStr, "le", "+Inf")} {total}");
        AddSample(families, metricName, "histogram", help,
            $"{metricName}_sum{labelStr} {FormatValue(props.GetValueOrDefault("sum"))}");
        AddSample(families, metricName, "histogram", help,
            $"{metricName}_count{labelStr} {total}");
    }

    private static string AppendLabel(string labelStr, string name, string value) =>
        labelStr.Length == 0
            ? $"{{{name}=\"{value}\"}}"
            : $"{labelStr[..^1]},{name}=\"{value}\"}}";

    /// <summary>
    /// Reads a numeric array from either an in-process array (<c>double[]</c>, <c>long[]</c>) or a JSON array.
    /// Returns <see langword="null"/> when the value is not an array of numbers.
    /// </summary>
    private static double[]? ReadNumbers(object? raw) => raw switch
    {
        JsonElement { ValueKind: JsonValueKind.Array } json when json.EnumerateArray().All(element => element.ValueKind == JsonValueKind.Number) =>
            json.EnumerateArray().Select(element => element.GetDouble()).ToArray(),
        JsonElement => null,
        string => null,
        IEnumerable items => items.Cast<object?>()
            .Select(item => Convert.ToDouble(item, CultureInfo.InvariantCulture))
            .ToArray(),
        _ => null
    };

    private static void AddSample(
        Dictionary<string, MetricFamily> families,
        string familyName,
        string type,
        string help,
        string sample)
    {
        if (!families.TryGetValue(familyName, out var family))
        {
            family = new MetricFamily(familyName, type, help);
            families[familyName] = family;
        }
        else if (family.Type != type)
        {
            return;
        }

        family.Samples.Add(sample);
    }

    private sealed class MetricFamily(string name, string type, string help)
    {
        public string Name { get; } = name;
        public string Type { get; } = type;
        public string Help { get; } = help;
        public List<string> Samples { get; } = [];
    }

    private static string SanitizeName(string name)
    {
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var current = chars[i];
            if (!char.IsLetterOrDigit(current) && current != '_' && current != ':')
            {
                chars[i] = '_';
            }
        }

        var sanitized = new string(chars).TrimStart('_', ':');
        return string.IsNullOrWhiteSpace(sanitized) ? "metric" : sanitized;
    }

    private static string EscapeLabel(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    private static string FormatValue(object? value) =>
        value switch
        {
            null => "0",
            JsonElement jsonElement when jsonElement.ValueKind == JsonValueKind.Number =>
                jsonElement.GetDouble().ToString("G", CultureInfo.InvariantCulture),
            JsonElement jsonElement when jsonElement.ValueKind == JsonValueKind.String &&
                                          double.TryParse(jsonElement.GetString(), CultureInfo.InvariantCulture, out var parsed) =>
                parsed.ToString("G", CultureInfo.InvariantCulture),
            _ => Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("G", CultureInfo.InvariantCulture)
        };

    /// <summary>
    /// Uses the structured <c>name</c> and <c>tags</c> that <see cref="IMetricsService"/> exposes, so label
    /// values are taken as-is. Falls back to parsing the key only for entries without them.
    /// </summary>
    private static (string BaseName, Dictionary<string, string> Labels) ReadSeriesIdentity(
        string key,
        Dictionary<string, object?> props)
    {
        if (props.GetValueOrDefault("name")?.ToString() is { } name &&
            TryReadTags(props.GetValueOrDefault("tags"), out var tags))
        {
            return (name, tags);
        }

        return ParseKey(key);
    }

    private static bool TryReadTags(object? raw, out Dictionary<string, string> tags)
    {
        switch (raw)
        {
            case IReadOnlyDictionary<string, string> dictionary:
                tags = new Dictionary<string, string>(dictionary, StringComparer.Ordinal);
                return true;

            case JsonElement { ValueKind: JsonValueKind.Object } json:
                tags = json.EnumerateObject()
                    .ToDictionary(property => property.Name, property => property.Value.ToString(), StringComparer.Ordinal);
                return true;

            default:
                tags = [];
                return false;
        }
    }

    private static (string BaseName, Dictionary<string, string> Labels) ParseKey(string key)
    {
        var bracketIndex = key.IndexOf('[');
        if (bracketIndex < 0)
        {
            return (key, new Dictionary<string, string>());
        }

        var baseName = key[..bracketIndex];
        var tagSection = key[(bracketIndex + 1)..].TrimEnd(']');
        var labels = new Dictionary<string, string>();

        foreach (var part in tagSection.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var equalsIndex = part.IndexOf('=');
            if (equalsIndex > 0)
            {
                labels[part[..equalsIndex].Trim()] = part[(equalsIndex + 1)..].Trim();
            }
        }

        return (baseName, labels);
    }

    private static Dictionary<string, object?>? ToDictionary(object value)
    {
        if (value is Dictionary<string, object?> dict)
        {
            return dict;
        }

        if (value is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Object)
        {
            return jsonElement.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value);
        }

        var result = new Dictionary<string, object?>();
        foreach (var property in value.GetType().GetProperties())
        {
            result[property.Name] = property.GetValue(value);
        }

        return result.Count > 0 ? result : null;
    }
}
