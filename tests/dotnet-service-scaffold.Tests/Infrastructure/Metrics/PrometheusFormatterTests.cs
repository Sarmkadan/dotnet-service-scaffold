#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetServiceScaffold.Infrastructure.Metrics;
using DotnetServiceScaffold.Tests.Infrastructure.Metrics;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// Tests for the PrometheusFormatter class.
/// </summary>
public class PrometheusFormatterTests : IPrometheusFormatterTests
{
    private readonly PrometheusFormatter _formatter = new();

    /// <summary>
    /// Verifies that the Format method emits a counter for a counter metric.
    /// </summary>
    [Fact]
    public void Format_ShouldEmitCounter_ForCounterMetric()
    {
        var metrics = new Dictionary<string, object>
        {
            [DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.HttpRequestsKey] = new { type = DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.CounterType, value = 42.0 }
        };

        var result = _formatter.Format(metrics, DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix);

        result.Should().Contain($"# TYPE {DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_http_requests {DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.CounterType}");
        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_http_requests_total 42");
    }

    /// <summary>
    /// Verifies that the Format method emits a gauge for a gauge metric.
    /// </summary>
    [Fact]
    public void Format_ShouldEmitGauge_ForGaugeMetric()
    {
        var metrics = new Dictionary<string, object>
        {
            [DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.MemoryUsedKey] = new { type = DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.GaugeType, value = 128.5 }
        };

        var result = _formatter.Format(metrics, DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix);

        result.Should().Contain($"# TYPE {DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_memory_used {DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.GaugeType}");
        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_memory_used");
    }

    /// <summary>
    /// Verifies that the Format method emits a timer series for a timer metric.
    /// </summary>
    [Fact]
    public void Format_ShouldEmitTimerSeries_ForTimerMetric()
    {
        var metrics = new Dictionary<string, object>
        {
            [DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.DbQueryKey] = new { type = DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.TimerType, totalMs = 500.0, count = 10L, avgMs = 50.0, minMs = 5L, maxMs = 150L }
        };

        var result = _formatter.Format(metrics, DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix);

        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_db_query_sum");
        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_db_query_count");
        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_db_query_min_ms");
        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_db_query_max_ms");
    }

    /// <summary>
    /// Verifies that the Format method returns an empty string when no metrics are provided.
    /// </summary>
    [Fact]
    public void Format_ShouldReturnEmpty_WhenNoMetrics()
    {
        var result = _formatter.Format(new Dictionary<string, object>(), DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix);

        result.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that the Format method throws an ArgumentNullException when the metrics parameter is null.
    /// </summary>
    [Fact]
    public void Format_ShouldThrow_WhenMetricsIsNull()
    {
        var act = () => _formatter.Format(null!, "app");

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    /// Verifies that the Format method sanitizes metric names with special characters.
    /// </summary>
    [Fact]
    public void Format_ShouldSanitizeMetricNames_WithSpecialChars()
    {
        var metrics = new Dictionary<string, object>
        {
            [DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.SomeMetricPathKey] = new { type = DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.GaugeType, value = 1.0 }
        };

        var result = _formatter.Format(metrics, DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix);

        result.Should().Contain($"{DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.AppPrefix}_some_metric_path");
        result.Should().NotContain(DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.SomeMetricPathKey);
    }

    /// <summary>
    /// Verifies that the Format method handles tagged keys.
    /// </summary>
    [Fact]
    public void Format_ShouldHandleTaggedKeys()
    {
        var metrics = new Dictionary<string, object>
        {
            [DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.TaggedHttpRequestsKey] = new { type = DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.CounterType, value = 10.0 }
        };

        var result = _formatter.Format(metrics, DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.SvcPrefix);

        result.Should().Contain(DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.MethodGetTag);
        result.Should().Contain(DotnetServiceScaffold.Tests.Infrastructure.Metrics.PrometheusFormatterTestsConstants.Status200Tag);
    }

    /// <summary>
    /// Verifies that a counter with several label sets is declared with exactly one TYPE line and keeps every sample.
    /// </summary>
    [Fact]
    public void Format_ShouldEmitSingleTypeLine_WhenCounterHasMultipleLabelSets()
    {
        // Arrange
        var metrics = new Dictionary<string, object>
        {
            [PrometheusFormatterTestsConstants.WebhookAttempts200Key] = new { type = PrometheusFormatterTestsConstants.CounterType, value = 3.0 },
            [PrometheusFormatterTestsConstants.WebhookAttempts500Key] = new { type = PrometheusFormatterTestsConstants.CounterType, value = 1.0 }
        };

        // Act
        var result = _formatter.Format(metrics, PrometheusFormatterTestsConstants.AppPrefix);

        // Assert
        result.Split('\n').Count(line => line == PrometheusFormatterTestsConstants.WebhookAttemptsTypeLine).Should().Be(1);
        result.Should().Contain($"{PrometheusFormatterTestsConstants.WebhookAttemptsFamily}_total{{status_code=\"200\"}} 3");
        result.Should().Contain($"{PrometheusFormatterTestsConstants.WebhookAttemptsFamily}_total{{status_code=\"500\"}} 1");
    }

    /// <summary>
    /// Verifies that a timer emits only _sum and _count samples under its summary TYPE, and that min and max are gauge families.
    /// </summary>
    [Fact]
    public void Format_ShouldEmitOnlySummarySamples_UnderSummaryType_ForTimerMetric()
    {
        // Arrange
        var metrics = new Dictionary<string, object>
        {
            [PrometheusFormatterTestsConstants.DbQueryKey] = new { type = PrometheusFormatterTestsConstants.TimerType, totalMs = 500.0, count = 10L, avgMs = 50.0, minMs = 5L, maxMs = 150L }
        };

        // Act
        var result = _formatter.Format(metrics, PrometheusFormatterTestsConstants.AppPrefix);

        // Assert
        var summarySamples = new List<string>();
        string? currentType = null;
        foreach (var line in result.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith(PrometheusFormatterTestsConstants.TypeLinePrefix, StringComparison.Ordinal))
            {
                currentType = line.Split(' ')[3];
                continue;
            }

            if (line.StartsWith(PrometheusFormatterTestsConstants.CommentPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (currentType == PrometheusFormatterTestsConstants.SummaryType)
            {
                summarySamples.Add(line.Split(['{', ' '])[0]);
            }
        }

        summarySamples.Should().HaveCount(2);
        summarySamples.Should().OnlyContain(name =>
            name == PrometheusFormatterTestsConstants.DbQueryFamily + PrometheusFormatterTestsConstants.SumSuffix ||
            name == PrometheusFormatterTestsConstants.DbQueryFamily + PrometheusFormatterTestsConstants.CountSuffix);
        result.Should().Contain(PrometheusFormatterTestsConstants.MinMsTypeLine);
        result.Should().Contain($"{PrometheusFormatterTestsConstants.MinMsFamily} 5");
    }

    /// <summary>
    /// Verifies that the Format method emits cumulative le buckets, the +Inf bucket, _sum and _count
    /// under a single histogram TYPE line, with the le label appended after the series tags.
    /// </summary>
    [Fact]
    public void Format_ShouldEmitBucketsInfSumAndCount_ForHistogramMetric()
    {
        // Arrange
        var metrics = new Dictionary<string, object>
        {
            [PrometheusFormatterTestsConstants.RequestDurationKey] = new
            {
                type = PrometheusFormatterTestsConstants.HistogramType,
                name = PrometheusFormatterTestsConstants.RequestDurationKey,
                tags = new Dictionary<string, string> { ["method"] = "GET" },
                sum = 60.5,
                count = 4L,
                buckets = new[] { 1.0, 5.0, 10.0 },
                bucketCounts = new long[] { 1, 2, 3 }
            }
        };

        // Act
        var result = _formatter.Format(metrics, PrometheusFormatterTestsConstants.AppPrefix);

        // Assert
        result.Should().Contain(PrometheusFormatterTestsConstants.RequestDurationTypeLine);
        result.Should().ContainAll(
            $"{PrometheusFormatterTestsConstants.RequestDurationFamily}_bucket{{method=\"GET\",le=\"1\"}} 1",
            $"{PrometheusFormatterTestsConstants.RequestDurationFamily}_bucket{{method=\"GET\",le=\"5\"}} 2",
            $"{PrometheusFormatterTestsConstants.RequestDurationFamily}_bucket{{method=\"GET\",le=\"10\"}} 3",
            $"{PrometheusFormatterTestsConstants.RequestDurationFamily}_bucket{{method=\"GET\",le=\"+Inf\"}} 4",
            $"{PrometheusFormatterTestsConstants.RequestDurationFamily}_sum{{method=\"GET\"}} 60.5",
            $"{PrometheusFormatterTestsConstants.RequestDurationFamily}_count{{method=\"GET\"}} 4");
        result.Split(PrometheusFormatterTestsConstants.TypeLinePrefix).Length.Should().Be(2,
            "a histogram family must have exactly one TYPE line");
    }

    /// <summary>
    /// Verifies that a histogram recorded through MetricsService is rendered with cumulative buckets,
    /// including a value that equals an upper bound, and a +Inf bucket equal to the observation count.
    /// </summary>
    [Fact]
    public async Task Format_ShouldRenderRecordedHistogram_FromMetricsService()
    {
        // Arrange
        var service = new MetricsService(NullLogger<MetricsService>.Instance);
        var buckets = new[] { 1.0, 5.0, 10.0 };
        service.RecordHistogram(PrometheusFormatterTestsConstants.LatencyKey, 0.5, buckets);
        service.RecordHistogram(PrometheusFormatterTestsConstants.LatencyKey, 5.0, buckets);
        service.RecordHistogram(PrometheusFormatterTestsConstants.LatencyKey, 20.0, buckets);
        var metrics = await service.GetMetricsAsync();

        // Act
        var result = _formatter.Format(metrics, PrometheusFormatterTestsConstants.AppPrefix);

        // Assert
        result.Should().Contain("# TYPE app_latency histogram");
        result.Should().ContainAll(
            "app_latency_bucket{le=\"1\"} 1",
            "app_latency_bucket{le=\"5\"} 2",
            "app_latency_bucket{le=\"10\"} 2",
            "app_latency_bucket{le=\"+Inf\"} 3",
            "app_latency_sum 25.5",
            "app_latency_count 3");
    }
}
