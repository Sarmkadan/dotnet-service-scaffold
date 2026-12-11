#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;

namespace DotnetServiceScaffold.Tests.Infrastructure.Metrics;

/// <summary>
/// Constants for PrometheusFormatterTests to avoid magic values.
/// </summary>
internal static class PrometheusFormatterTestsConstants
{
    public const string AppPrefix = "app";
    public const string CounterType = "counter";
    public const string GaugeType = "gauge";
    public const string TimerType = "timer";
    public const string HttpRequestsKey = "http.requests";
    public const string MemoryUsedKey = "memory.used";
    public const string DbQueryKey = "db.query";
    public const string SomeMetricPathKey = "some-metric.path";
    public const string TaggedHttpRequestsKey = "http.requests[method=GET,status=200]";
    public const string MethodGetTag = "method=\"GET\"";
    public const string Status200Tag = "status=\"200\"";
    public const string SvcPrefix = "svc";
    public const string WebhookAttemptsKey = "webhook.delivery.attempts";
    public const string WebhookAttempts200Key = "webhook.delivery.attempts[status_code=200]";
    public const string WebhookAttempts500Key = "webhook.delivery.attempts[status_code=500]";
    public const string WebhookAttemptsFamily = "app_webhook_delivery_attempts";
    public const string WebhookAttemptsTypeLine = "# TYPE app_webhook_delivery_attempts counter";
    public const string DbQueryFamily = "app_db_query";
    public const string TypeLinePrefix = "# TYPE ";
    public const string CommentPrefix = "#";
    public const string SummaryType = "summary";
    public const string SumSuffix = "_sum";
    public const string CountSuffix = "_count";
    public const string MinMsFamily = "app_db_query_min_ms";
    public const string MinMsTypeLine = "# TYPE app_db_query_min_ms gauge";
    public const string HistogramType = "histogram";
    public const string RequestDurationKey = "request.duration";
    public const string RequestDurationFamily = "app_request_duration";
    public const string RequestDurationTypeLine = "# TYPE app_request_duration histogram";
    public const string LatencyKey = "latency";
}