using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Metrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace DotnetServiceScaffold.Tests;

public class MetricsServiceTests
{
    private readonly Mock<ILogger<MetricsService>> _mockLogger;
    private readonly MetricsService _sut;

    public MetricsServiceTests()
    {
        _mockLogger = new Mock<ILogger<MetricsService>>();
        _sut = new MetricsService(_mockLogger.Object);
    }

    private ConcurrentDictionary<string, MetricValue> GetMetricsInternal()
    {
        var field = typeof(MetricsService).GetField("_metrics", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return (ConcurrentDictionary<string, MetricValue>)field!.GetValue(_sut)!;
    }

    [Fact]
    public void IncrementCounter_WithValidParameters_IncrementsCounter()
    {
        // Arrange
        var metricName = "test_counter";
        var incrementValue = 5;

        // Act
        _sut.IncrementCounter(metricName, incrementValue);

        // Assert
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Counter, metric.Type);
        Assert.Equal(incrementValue, metric.Value);
    }

    [Fact]
    public void IncrementCounter_WithNullMetricName_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _sut.IncrementCounter(null!));
    }

    [Fact]
    public void IncrementCounter_WithEmptyMetricName_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.IncrementCounter(string.Empty));
    }

    [Fact]
    public void IncrementCounter_WithNegativeValue_ThrowsArgumentOutOfRangeException()
    {
        // Act & Assert
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => _sut.IncrementCounter("test_counter", -1));
        Assert.Equal("value", ex.ParamName);
        Assert.Empty(GetMetricsInternal());
    }

    [Fact]
    public void IncrementCounter_WithZeroValue_IsAccepted()
    {
        // Act
        _sut.IncrementCounter("zero_counter", 0);

        // Assert
        Assert.True(GetMetricsInternal().TryGetValue("zero_counter", out var metric));
        Assert.Equal(0, metric.Value);
    }

    [Fact]
    public void RecordGauge_WithValidParameters_SetsGaugeValue()
    {
        // Arrange
        var metricName = "test_gauge";
        var gaugeValue = 42.5;

        // Act
        _sut.RecordGauge(metricName, gaugeValue);

        // Assert
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Gauge, metric.Type);
        Assert.Equal(gaugeValue, metric.Value);
    }

    [Fact]
    public void RecordGauge_WithNegativeValue_RecordsNegativeValue()
    {
        // Arrange
        var metricName = "negative_gauge";
        var gaugeValue = -10.0;

        // Act
        _sut.RecordGauge(metricName, gaugeValue);

        // Assert
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Gauge, metric.Type);
        Assert.Equal(gaugeValue, metric.Value);
    }

    [Fact]
    public void RecordTiming_WithValidParameters_RecordsTiming()
    {
        // Arrange
        var metricName = "test_timing";
        var elapsedMs = 150L;

        // Act
        _sut.RecordTiming(metricName, elapsedMs);

        // Assert
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Timer, metric.Type);
        Assert.Equal(elapsedMs, metric.Value);
        Assert.Equal(1, metric.Count);
        Assert.Equal(elapsedMs, metric.Min);
        Assert.Equal(elapsedMs, metric.Max);
    }

    [Fact]
    public void RecordTiming_WithNullMetricName_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _sut.RecordTiming(null!, 10L));
    }

    [Fact]
    public void RecordTiming_WithEmptyMetricName_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordTiming(string.Empty, 10L));
    }

    [Fact]
    public void RecordTiming_WithNegativeElapsed_ThrowsArgumentOutOfRangeException()
    {
        // Act & Assert
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => _sut.RecordTiming("test_timing", -5L));
        Assert.Equal("elapsedMs", ex.ParamName);
        Assert.Empty(GetMetricsInternal());
    }

    [Fact]
    public void RecordTiming_WithZeroElapsed_IsAccepted()
    {
        // Act
        _sut.RecordTiming("zero_timing", 0L);

        // Assert
        Assert.True(GetMetricsInternal().TryGetValue("zero_timing", out var metric));
        Assert.Equal(0L, metric.Min);
    }

    [Fact]
    public void RecordGauge_WithNullMetricName_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _sut.RecordGauge(null!, 1.0));
    }

    [Fact]
    public void RecordGauge_WithEmptyMetricName_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordGauge(string.Empty, 1.0));
    }

    [Fact]
    public void RecordHistogram_WithNullMetricName_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _sut.RecordHistogram(null!, 1.0, new[] { 1.0 }));
    }

    [Fact]
    public void RecordHistogram_WithEmptyMetricName_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram(string.Empty, 1.0, new[] { 1.0 }));
    }

    [Fact]
    public async Task MeasureAsync_WithNullMetricName_ThrowsArgumentNullException()
    {
        // Arrange
        Func<Task<int>> operation = () => Task.FromResult(1);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => _sut.MeasureAsync<int>(null!, operation));
    }

    [Fact]
    public async Task MeasureAsync_WithEmptyMetricName_ThrowsArgumentException()
    {
        // Arrange
        Func<Task<int>> operation = () => Task.FromResult(1);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.MeasureAsync(string.Empty, operation));
    }

    [Fact]
    public async Task MeasureAsync_WithNullOperation_ThrowsArgumentNullException()
    {
        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => _sut.MeasureAsync<int>("test_measure", null!));
    }

    [Fact]
    public async Task MeasureAsync_WithSuccessfulOperation_ReturnsResultAndRecordsTiming()
    {
        // Arrange
        var metricName = "test_measure";
        var expectedResult = 42;
        Func<Task<int>> operation = async () =>
        {
            await Task.Yield();
            return expectedResult;
        };

        // Act
        var result = await _sut.MeasureAsync(metricName, operation);

        // Assert
        Assert.Equal(expectedResult, result);
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Timer, metric.Type);
        Assert.True(metric.Count >= 1);
        Assert.True(metric.Value >= 0);
    }

    [Fact]
    public async Task MeasureAsync_WithThrowingOperation_PropagatesExceptionAndRecordsTiming()
    {
        // Arrange
        var metricName = "test_measure_error";
        Func<Task<int>> operation = async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("Test error");
        };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.MeasureAsync(metricName, operation));
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Timer, metric.Type);
        Assert.True(metric.Count >= 1);
        Assert.True(metric.Value >= 0);
    }

    [Fact]
    public void RecordHistogram_WithValidParameters_RecordsHistogram()
    {
        // Arrange
        var metricName = "test_histogram";
        var value = 50.0;
        var buckets = new[] { 0.0, 10.0, 20.0, 100.0 };

        // Act
        _sut.RecordHistogram(metricName, value, buckets);

        // Assert
        var metrics = GetMetricsInternal();
        Assert.True(metrics.TryGetValue(metricName, out var metric));
        Assert.Equal(MetricType.Histogram, metric.Type);
        Assert.Equal(value, metric.Value);
        Assert.Equal(1, metric.Count);
        Assert.NotNull(metric.Buckets);
        Assert.Equal(buckets.Length, metric.Buckets.Length);
        for (int i = 0; i < buckets.Length; i++)
        {
            Assert.Equal(buckets[i], metric.Buckets[i]);
        }
    }

    [Fact]
    public void RecordHistogram_WithNullBuckets_ThrowsArgumentNullException()
    {
        // Act & Assert
        // The implementation guards buckets with ArgumentNullException.ThrowIfNull.
        Assert.Throws<ArgumentNullException>(() => _sut.RecordHistogram("test", 1.0, null!));
    }

    [Fact]
    public void RecordHistogram_WithEmptyMetricName_DoesNotRecordAnything()
    {
        // Act
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram("", 1.0, new[] { 1.0 }));

        // Assert
        Assert.Empty(GetMetricsInternal());
    }

    [Fact]
    public void IncrementCounter_WithSameTagsInDifferentOrder_UpdatesOneSeries()
    {
        // Arrange
        var first = new Dictionary<string, string> { ["method"] = "GET", ["status"] = "200" };
        var second = new Dictionary<string, string> { ["status"] = "200", ["method"] = "GET" };

        // Act
        _sut.IncrementCounter("http_requests", 1, first);
        _sut.IncrementCounter("http_requests", 2, second);

        // Assert
        var metric = Assert.Single(GetMetricsInternal()).Value;
        Assert.Equal(3, metric.Value);
    }

    [Fact]
    public void IncrementCounter_WithDelimitersInTagValues_KeepsSeriesDistinct()
    {
        // Arrange
        var joined = new Dictionary<string, string> { ["a"] = "x,b=y" };
        var split = new Dictionary<string, string> { ["a"] = "x", ["b"] = "y" };

        // Act
        _sut.IncrementCounter("http_requests", 1, joined);
        _sut.IncrementCounter("http_requests", 1, split);

        // Assert
        Assert.Equal(2, GetMetricsInternal().Count);
    }

    [Fact]
    public async Task GetMetricsAsync_WithDelimitersInTagValue_FormatsEscapedPrometheusLabel()
    {
        // Arrange
        _sut.IncrementCounter("http_requests", 1, new Dictionary<string, string> { ["path"] = "a,b=c]" });

        // Act
        var metrics = await _sut.GetMetricsAsync();
        var exposition = new PrometheusFormatter().Format(metrics, "app");

        // Assert
        Assert.Contains("app_http_requests_total{path=\"a,b=c]\"} 1", exposition);
    }

    [Fact]
    public async Task GetMetricsAsync_WithNoMetrics_ReturnsEmptyDictionary()
    {
        // Act
        var metrics = await _sut.GetMetricsAsync();

        // Assert
        Assert.NotNull(metrics);
        Assert.Empty(metrics);
    }

    [Fact]
    public async Task ResetAsync_ResetsAllMetrics()
    {
        // Arrange
        _sut.IncrementCounter("counter1");
        _sut.RecordGauge("gauge1", 10.0);

        // Act
        await _sut.ResetAsync();

        // Assert
        var metrics = GetMetricsInternal();
        Assert.Empty(metrics);
    }

    [Fact]
    public async Task IncrementCounter_WhenCalledConcurrently_ReturnsExactTotal()
    {
        // Arrange
        const int taskCount = 8;
        const int incrementsPerTask = 10_000;
        const long expectedTotal = (long)taskCount * incrementsPerTask;
        var sut = new MetricsService(NullLogger<MetricsService>.Instance);
        var tasks = new List<Task>(taskCount);

        // Act
        for (int t = 0; t < taskCount; t++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (int i = 0; i < incrementsPerTask; i++)
                {
                    sut.IncrementCounter("concurrent_counter");
                }
            }));
        }
        await Task.WhenAll(tasks);

        // Assert
        var metric = GetMetricsOf(sut)["concurrent_counter"];
        Assert.Equal(MetricType.Counter, metric.Type);
        Assert.Equal((double)expectedTotal, metric.Value);
    }

    [Fact]
    public async Task RecordTiming_WhenCalledConcurrently_CountAndSumAreExact()
    {
        // Arrange
        const int taskCount = 8;
        const int callsPerTask = 10_000;
        // Each task records the cycle 0..9 repeated callsPerTask / 10 times: sum per task = 45 * 1000.
        const long expectedCount = (long)taskCount * callsPerTask;
        const long expectedSum = taskCount * (callsPerTask / 10) * 45L;
        var sut = new MetricsService(NullLogger<MetricsService>.Instance);
        var tasks = new List<Task>(taskCount);

        // Act
        for (int t = 0; t < taskCount; t++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (int i = 0; i < callsPerTask; i++)
                {
                    sut.RecordTiming("concurrent_timer", i % 10);
                }
            }));
        }
        await Task.WhenAll(tasks);

        // Assert
        var metric = GetMetricsOf(sut)["concurrent_timer"];
        Assert.Equal(MetricType.Timer, metric.Type);
        Assert.Equal(expectedCount, metric.Count);
        Assert.Equal((double)expectedSum, metric.Value);
        Assert.Equal(0L, metric.Min);
        Assert.Equal(9L, metric.Max);
    }

    [Fact]
    public void RecordHistogram_WithValueEqualToUpperBound_CountsInThatBucket()
    {
        // Arrange
        var buckets = new[] { 1.0, 5.0, 10.0 };

        // Act
        _sut.RecordHistogram("bound_histogram", 5.0, buckets);

        // Assert
        var metric = GetMetricsInternal()["bound_histogram"];
        Assert.Equal(new long[] { 0, 1, 1 }, metric.BucketCounts);
        Assert.Equal(1, metric.Count);
    }

    [Fact]
    public void RecordHistogram_WithManyObservations_KeepsBucketCountsCumulative()
    {
        // Arrange
        var buckets = new[] { 1.0, 5.0, 10.0 };

        // Act
        _sut.RecordHistogram("cumulative_histogram", 0.5, buckets);
        _sut.RecordHistogram("cumulative_histogram", 3.0, buckets);
        _sut.RecordHistogram("cumulative_histogram", 7.0, buckets);
        _sut.RecordHistogram("cumulative_histogram", 50.0, buckets);

        // Assert
        var metric = GetMetricsInternal()["cumulative_histogram"];
        Assert.Equal(new long[] { 1, 2, 3 }, metric.BucketCounts);
        Assert.Equal(4, metric.Count);
        Assert.Equal(60.5, metric.Value);
    }

    [Fact]
    public void RecordHistogram_WithValueAboveLastBound_CountsOnlyInInfBucket()
    {
        // Arrange
        var buckets = new[] { 1.0 };

        // Act
        _sut.RecordHistogram("overflow_histogram", 2.0, buckets);

        // Assert
        var metric = GetMetricsInternal()["overflow_histogram"];
        Assert.Equal(new long[] { 0 }, metric.BucketCounts);
        Assert.Equal(1, metric.Count);
    }

    [Fact]
    public void RecordHistogram_WithUnsortedBuckets_StoresSortedCopyAndLeavesCallerArrayUnchanged()
    {
        // Arrange
        var buckets = new[] { 10.0, 1.0, 5.0 };

        // Act
        _sut.RecordHistogram("sorted_histogram", 3.0, buckets);

        // Assert
        var metric = GetMetricsInternal()["sorted_histogram"];
        Assert.Equal(new[] { 1.0, 5.0, 10.0 }, metric.Buckets);
        Assert.Equal(new long[] { 0, 1, 1 }, metric.BucketCounts);
        Assert.Equal(new[] { 10.0, 1.0, 5.0 }, buckets);
    }

    [Fact]
    public void RecordHistogram_WithSameBoundsInDifferentOrder_DoesNotThrow()
    {
        // Arrange
        _sut.RecordHistogram("reordered_histogram", 1.0, new[] { 1.0, 5.0 });

        // Act
        _sut.RecordHistogram("reordered_histogram", 2.0, new[] { 5.0, 1.0 });

        // Assert
        Assert.Equal(2, GetMetricsInternal()["reordered_histogram"].Count);
    }

    [Fact]
    public void RecordHistogram_WithDifferentBoundsForSameMetric_ThrowsArgumentException()
    {
        // Arrange
        _sut.RecordHistogram("conflicting_histogram", 1.0, new[] { 1.0, 5.0 });

        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram("conflicting_histogram", 2.0, new[] { 1.0, 10.0 }));
        Assert.Equal(1, GetMetricsInternal()["conflicting_histogram"].Count);
    }

    [Fact]
    public void RecordHistogram_WithEmptyBuckets_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram("empty_buckets", 1.0, Array.Empty<double>()));
        Assert.Empty(GetMetricsInternal());
    }

    [Fact]
    public void RecordHistogram_WithDuplicateBuckets_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram("duplicate_buckets", 1.0, new[] { 1.0, 1.0 }));
        Assert.Empty(GetMetricsInternal());
    }

    [Fact]
    public void RecordHistogram_WithNonFiniteBucket_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram("infinite_bucket", 1.0, new[] { 1.0, double.PositiveInfinity }));
        Assert.Throws<ArgumentException>(() => _sut.RecordHistogram("nan_bucket", 1.0, new[] { double.NaN }));
        Assert.Empty(GetMetricsInternal());
    }

    [Fact]
    public async Task GetMetricsAsync_WithHistogram_ReportsHistogramTypeAndCumulativeCounts()
    {
        // Arrange
        _sut.RecordHistogram("snapshot_histogram", 3.0, new[] { 1.0, 5.0 });

        // Act
        var metrics = await _sut.GetMetricsAsync();

        // Assert
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(metrics["snapshot_histogram"]));
        Assert.Equal("histogram", json.RootElement.GetProperty("type").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("count").GetInt64());
        Assert.Equal(new long[] { 0, 1 }, json.RootElement.GetProperty("bucketCounts").EnumerateArray().Select(e => e.GetInt64()).ToArray());
    }

    [Fact]
    public async Task GetMetricsAsync_WithHistogram_SnapshotIsNotAffectedByLaterObservations()
    {
        // Arrange
        _sut.RecordHistogram("frozen_histogram", 3.0, new[] { 5.0 });
        var snapshot = await _sut.GetMetricsAsync();
        var before = JsonSerializer.Serialize(snapshot["frozen_histogram"]);

        // Act
        _sut.RecordHistogram("frozen_histogram", 1.0, new[] { 5.0 });

        // Assert
        Assert.Equal(before, JsonSerializer.Serialize(snapshot["frozen_histogram"]));
    }

    private static Dictionary<string, MetricValue> GetMetricsOf(MetricsService service)
    {
        var field = typeof(MetricsService).GetField("_metrics", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return new Dictionary<string, MetricValue>((ConcurrentDictionary<string, MetricValue>)field!.GetValue(service)!);
    }
}