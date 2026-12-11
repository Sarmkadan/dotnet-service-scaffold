#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Diagnostics;
using System.Text;
using Serilog;

namespace DotnetServiceScaffold.Infrastructure.Metrics;

/// <summary>
/// In-process metrics service for tracking application performance.
/// Accumulates counters, gauges, and timing data. For production use, integrate with
/// Prometheus, Application Insights, or similar monitoring system.
/// </summary>
public class MetricsService : IMetricsService
{
    private readonly ConcurrentDictionary<string, MetricValue> _metrics;
    private readonly ILogger<MetricsService> _logger;

    // FrozenDictionary is built once at class-load time; lookup uses a perfect hash
    // with no locking — optimal for a static read-only table that is hit on every metric record.
    private static readonly FrozenDictionary<MetricType, string> _typeNames =
        new Dictionary<MetricType, string>
        {
            [MetricType.Counter] = "counter",
            [MetricType.Gauge]   = "gauge",
            [MetricType.Timer]   = "timer",
            [MetricType.Histogram] = "histogram"
        }.ToFrozenDictionary();

    /// <summary>
    /// Initializes a new instance of the <see cref="MetricsService"/> class.
    /// </summary>
    /// <param name="logger">The logger used to record metric operations.</param>
    public MetricsService(ILogger<MetricsService> logger)
    {
        _metrics = new ConcurrentDictionary<string, MetricValue>();
        _logger = logger;
    }

    /// <summary>
    /// Returns a string that represents the metrics service and its current metric count.
    /// </summary>
    /// <returns>A string representation of the metrics service.</returns>
    public override string ToString() => $"MetricsService {{ MetricCount = {_metrics.Count} }}";

    /// <summary>
    /// Increments a counter metric.
    /// </summary>
    /// <param name="metricName">The name of the counter metric.</param>
    /// <param name="value">The value to add to the counter. Must not be negative.</param>
    /// <param name="tags">Optional tags used to distinguish the metric.</param>
    /// <exception cref="ArgumentException"><paramref name="metricName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="metricName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is negative.</exception>
    public void IncrementCounter(string metricName, long value = 1, IDictionary<string, string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(metricName);
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        _logger.LogInformation("Starting IncrementCounter for metric {MetricName} with value {Value}", metricName, value);

        var key = BuildMetricKey(metricName, tags);
        var tagSet = CopyTags(tags);

        _metrics.AddOrUpdate(key,
            new MetricValue { Name = metricName, Tags = tagSet, Type = MetricType.Counter, Value = value },
            (_, existing) =>
            {
                lock (existing.SyncRoot)
                {
                    existing.Value += value;
                }
                return existing;
            });

        _logger.LogDebug("Counter metric {MetricName} incremented by {Value}", metricName, value);
        _logger.LogInformation("Finished IncrementCounter for metric {MetricName}", metricName);
    }

    /// <summary>
    /// Records a gauge (current value) metric, overwriting the previous value.
    /// </summary>
    /// <param name="metricName">The name of the gauge metric.</param>
    /// <param name="value">The current gauge value.</param>
    /// <param name="tags">Optional tags used to distinguish the metric.</param>
    /// <exception cref="ArgumentException"><paramref name="metricName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="metricName"/> is <see langword="null"/>.</exception>
    public void RecordGauge(string metricName, double value, IDictionary<string, string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(metricName);
        _logger.LogInformation("Starting RecordGauge for metric {MetricName} with value {Value}", metricName, value);

        var key = BuildMetricKey(metricName, tags);
        var tagSet = CopyTags(tags);

        _metrics.AddOrUpdate(key,
            new MetricValue { Name = metricName, Tags = tagSet, Type = MetricType.Gauge, Value = value },
            (_, _) => new MetricValue { Name = metricName, Tags = tagSet, Type = MetricType.Gauge, Value = value });

        _logger.LogDebug("Gauge metric {MetricName} set to {Value}", metricName, value);
        _logger.LogInformation("Finished RecordGauge for metric {MetricName}", metricName);
    }

    /// <summary>
    /// Records a timing metric in milliseconds.
    /// </summary>
    /// <param name="metricName">The name of the timing metric.</param>
    /// <param name="elapsedMs">The elapsed time, in milliseconds. Must not be negative.</param>
    /// <param name="tags">Optional tags used to distinguish the metric.</param>
    /// <exception cref="ArgumentException"><paramref name="metricName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="metricName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="elapsedMs"/> is negative.</exception>
    public void RecordTiming(string metricName, long elapsedMs, IDictionary<string, string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(metricName);
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedMs);
        _logger.LogInformation("Starting RecordTiming for metric {MetricName} with elapsed {ElapsedMs}ms", metricName, elapsedMs);

        var key = BuildMetricKey(metricName, tags);
        var tagSet = CopyTags(tags);

        _metrics.AddOrUpdate(key,
            new MetricValue { Name = metricName, Tags = tagSet, Type = MetricType.Timer, Value = elapsedMs, Count = 1, Min = elapsedMs, Max = elapsedMs },
            (_, existing) =>
            {
                lock (existing.SyncRoot)
                {
                    existing.Value += elapsedMs;
                    existing.Count++;
                    if (elapsedMs < existing.Min) existing.Min = elapsedMs;
                    if (elapsedMs > existing.Max) existing.Max = elapsedMs;
                }
                return existing;
            });

        _logger.LogDebug("Timer metric {MetricName} recorded {ElapsedMs}ms", metricName, elapsedMs);
        _logger.LogInformation("Finished RecordTiming for metric {MetricName}", metricName);
    }

    /// <summary>
    /// Records timing of an operation using a stopwatch pattern.
    /// </summary>
    /// <typeparam name="T">The type of value returned by the operation.</typeparam>
    /// <param name="metricName">The name of the timing metric.</param>
    /// <param name="operation">The asynchronous operation to measure.</param>
    /// <param name="tags">Optional tags used to distinguish the metric.</param>
    /// <param name="cancellationToken">A token supplied for cancellation.</param>
    /// <returns>A task whose result is the value returned by <paramref name="operation"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="metricName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="metricName"/> or <paramref name="operation"/> is <see langword="null"/>.</exception>
    public async Task<T> MeasureAsync<T>(string metricName, Func<Task<T>> operation, IDictionary<string, string>? tags = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(metricName);
        ArgumentNullException.ThrowIfNull(operation);
        _logger.LogInformation("Starting MeasureAsync for metric {MetricName}", metricName);

        var sw = Stopwatch.StartNew();

        try
        {
            return await operation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during MeasureAsync for metric {MetricName}", metricName);
            throw;
        }
        finally
        {
            sw.Stop();
            RecordTiming(metricName, sw.ElapsedMilliseconds, tags);
            _logger.LogInformation("Finished MeasureAsync for metric {MetricName}", metricName);
        }
    }

    /// <summary>
    /// Records a histogram metric with explicit bucket boundaries.
    /// </summary>
    /// <param name="metricName">The name of the histogram metric.</param>
    /// <param name="value">The value to record.</param>
    /// <param name="buckets">
    /// The finite upper bounds of the buckets, in any order. They are sorted and stored as a copy;
    /// the caller's array is not modified. The implicit <c>+Inf</c> bucket is always added.
    /// </param>
    /// <param name="tags">Optional tags used to distinguish the metric.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="metricName"/> is empty, <paramref name="buckets"/> is empty, contains NaN or infinity,
    /// or contains duplicate bounds, or the metric was previously recorded with different bucket bounds.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="metricName"/> or <paramref name="buckets"/> is <see langword="null"/>.</exception>
    public void RecordHistogram(string metricName, double value, double[] buckets, IDictionary<string, string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(metricName);
        ArgumentNullException.ThrowIfNull(buckets);
        _logger.LogInformation("Starting RecordHistogram for metric {MetricName} with value {Value} and {BucketCount} buckets", metricName, value, buckets.Length);

        var bounds = SortAndValidateBuckets(buckets);
        var key = BuildMetricKey(metricName, tags);
        var tagSet = CopyTags(tags);

        _metrics.AddOrUpdate(key,
            _ => CreateHistogram(metricName, tagSet, bounds, value),
            (_, existing) =>
            {
                lock (existing.SyncRoot)
                {
                    if (existing.Type != MetricType.Histogram || !existing.Buckets!.AsSpan().SequenceEqual(bounds))
                    {
                        throw new ArgumentException(
                            $"Histogram metric '{metricName}' was previously recorded with different bucket bounds or a different metric type.",
                            nameof(buckets));
                    }

                    ObserveHistogram(existing, value);
                }
                return existing;
            });

        _logger.LogDebug("Histogram metric {MetricName} recorded value {Value} with {BucketCount} buckets", metricName, value, buckets.Length);
        _logger.LogInformation("Finished RecordHistogram for metric {MetricName}", metricName);
    }

    /// <summary>
    /// Gets all recorded metrics as a dictionary suitable for serialization.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task whose result contains the recorded metrics keyed by metric name and tags.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> has been canceled.</exception>
    public Task<Dictionary<string, object>> GetMetricsAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Starting GetMetricsAsync with {MetricCount} recorded metrics", _metrics.Count);
        cancellationToken.ThrowIfCancellationRequested();
        var result = new Dictionary<string, object>(_metrics.Count);

        foreach (var kvp in _metrics)
        {
            var metric = kvp.Value;
            var typeName = _typeNames.GetValueOrDefault(metric.Type, "unknown");

            if (typeName == "unknown")
                _logger.LogWarning("Using fallback type name for metric {MetricKey} with type {MetricType}", kvp.Key, metric.Type);

            if (metric.Type == MetricType.Histogram && (metric.Buckets == null || metric.BucketCounts == null))
                _logger.LogWarning("Using degraded serialization for histogram metric {MetricKey} because bucket data is incomplete", kvp.Key);

            // Snapshot under the same lock the writers use so Count, Value, Min and Max are read consistently.
            object metricData;
            lock (metric.SyncRoot)
            {
                metricData = metric.Type switch
                {
                    MetricType.Timer => new
                    {
                        type = typeName,
                        name = metric.Name,
                        tags = metric.Tags,
                        totalMs = metric.Value,
                        count = metric.Count,
                        avgMs = metric.Count > 0 ? metric.Value / metric.Count : 0,
                        minMs = metric.Min,
                        maxMs = metric.Max
                    },
                    MetricType.Histogram when metric.Buckets != null && metric.BucketCounts != null => new
                    {
                        type = typeName,
                        name = metric.Name,
                        tags = metric.Tags,
                        sum = metric.BucketSum ?? metric.Value,
                        count = metric.Count,
                        buckets = metric.Buckets,
                        // Copy: the stored array is updated in place by RecordHistogram, outside this snapshot.
                        bucketCounts = (long[])metric.BucketCounts.Clone()
                    },
                    _ => new { type = typeName, name = metric.Name, tags = metric.Tags, value = metric.Value }
                };
            }

            result[kvp.Key] = metricData;
        }

        _logger.LogInformation("Finished GetMetricsAsync with {MetricCount} metrics", result.Count);
        return Task.FromResult(result);
    }

    /// <summary>
    /// Resets all metrics.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that represents the reset operation.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> has been canceled.</exception>
    public Task ResetAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Starting ResetAsync with {MetricCount} recorded metrics", _metrics.Count);
        cancellationToken.ThrowIfCancellationRequested();
        _metrics.Clear();
        _logger.LogInformation("All metrics reset");
        _logger.LogInformation("Finished ResetAsync with {MetricCount} recorded metrics", _metrics.Count);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Builds the registry key for a series: the metric name followed by its tags sorted by key
    /// (ordinal), as <c>name[k1=v1,k2=v2]</c>. Sorting makes the same tag set produce the same key
    /// regardless of insertion order. The name, keys and values are escaped with a backslash before
    /// the <c>\ [ ] , =</c> delimiters, so distinct series never share a key. The key is only an
    /// identity; the name and tags are also stored separately on <see cref="MetricValue"/>.
    /// </summary>
    private static string BuildMetricKey(string metricName, IDictionary<string, string>? tags)
    {
        var sb = new StringBuilder(metricName.Length + 2);
        AppendEscaped(sb, metricName);

        if (tags is null || tags.Count == 0)
            return sb.ToString();

        var entries = new KeyValuePair<string, string>[tags.Count];
        tags.CopyTo(entries, 0);
        Array.Sort(entries, static (a, b) => string.CompareOrdinal(a.Key, b.Key));

        sb.Append('[');
        for (var i = 0; i < entries.Length; i++)
        {
            if (i > 0) sb.Append(',');
            AppendEscaped(sb, entries[i].Key);
            sb.Append('=');
            AppendEscaped(sb, entries[i].Value);
        }
        sb.Append(']');

        return sb.ToString();
    }

    /// <summary>
    /// Copies the tags into a new dictionary so the stored series is not affected by later changes
    /// to the caller's dictionary. Returns an empty dictionary when no tags are supplied.
    /// </summary>
    private static Dictionary<string, string> CopyTags(IDictionary<string, string>? tags) =>
        tags is null ? new Dictionary<string, string>() : new Dictionary<string, string>(tags, StringComparer.Ordinal);

    /// <summary>
    /// Returns a sorted copy of the histogram bucket bounds after rejecting bounds that cannot form
    /// a valid histogram: an empty set, NaN or infinite values (the +Inf bucket is implicit), and duplicates.
    /// </summary>
    private static double[] SortAndValidateBuckets(double[] buckets)
    {
        if (buckets.Length == 0)
        {
            throw new ArgumentException("At least one histogram bucket bound is required.", nameof(buckets));
        }

        foreach (var bound in buckets)
        {
            if (!double.IsFinite(bound))
            {
                throw new ArgumentException("Histogram bucket bounds must be finite; the +Inf bucket is added implicitly.", nameof(buckets));
            }
        }

        var sorted = (double[])buckets.Clone();
        Array.Sort(sorted);

        for (var i = 1; i < sorted.Length; i++)
        {
            if (sorted[i] == sorted[i - 1])
            {
                throw new ArgumentException("Histogram bucket bounds must be unique.", nameof(buckets));
            }
        }

        return sorted;
    }

    private static MetricValue CreateHistogram(string metricName, Dictionary<string, string> tagSet, double[] bounds, double value)
    {
        var metric = new MetricValue
        {
            Name = metricName,
            Tags = tagSet,
            Type = MetricType.Histogram,
            Buckets = bounds,
            BucketCounts = new long[bounds.Length]
        };

        ObserveHistogram(metric, value);
        return metric;
    }

    /// <summary>
    /// Applies one observation. <see cref="MetricValue.BucketCounts"/> is cumulative: an observation
    /// increments every bucket whose upper bound is greater than or equal to it, so a value equal to a
    /// bound is counted in that bound's bucket. Observations above the last bound only reach the +Inf
    /// bucket, which is <see cref="MetricValue.Count"/>. Callers must hold <see cref="MetricValue.SyncRoot"/>
    /// when the metric is already shared.
    /// </summary>
    private static void ObserveHistogram(MetricValue metric, double value)
    {
        metric.Value += value;
        metric.Count++;

        var bounds = metric.Buckets!;
        var counts = metric.BucketCounts!;
        for (var i = 0; i < bounds.Length; i++)
        {
            if (value <= bounds[i])
            {
                counts[i]++;
            }
        }
    }

    private static void AppendEscaped(StringBuilder sb, string value)
    {
        foreach (var c in value)
        {
            if (c is '\\' or '[' or ']' or ',' or '=')
                sb.Append('\\');
            sb.Append(c);
        }
    }
}

/// <summary>
/// Class representing a metric value with type and statistics.
/// </summary>
public class MetricValue
{
    /// <summary>
    /// The metric name without tags, exactly as passed to the recording method.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The tags that identify this series. Empty when the series is untagged.
    /// </summary>
    public IReadOnlyDictionary<string, string> Tags { get; set; } = new Dictionary<string, string>();

    public MetricType Type { get; set; }
    public double Value { get; set; }
    public long Count { get; set; }
    public long Min { get; set; } = long.MaxValue;
    public long Max { get; set; }
    public double[]? Buckets { get; set; }

    /// <summary>
    /// Cumulative observation counts for histograms, one per entry in <see cref="Buckets"/> in the same order.
    /// Each entry counts observations less than or equal to its bound. Null for other metric types.
    /// </summary>
    public long[]? BucketCounts { get; set; }
    public long? BucketSum { get; set; }

    /// <summary>
    /// Guards in-place updates to <see cref="Value"/>, <see cref="Count"/>, <see cref="Min"/> and <see cref="Max"/>
    /// so that readers never observe a partially applied update.
    /// </summary>
    internal object SyncRoot { get; } = new();

    public override string ToString() =>
        $"{nameof(MetricValue)} {{ Type = {Type}, Value = {Value}, Count = {Count}, Min = {Min}, Max = {Max}, Buckets = {Buckets} }}";
}

/// <summary>
/// Enum for metric types.
/// </summary>
public enum MetricType
{
    Counter,
    Gauge,
    Timer,
    Histogram
}
