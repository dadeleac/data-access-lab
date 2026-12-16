using System.Text.Json.Serialization;

internal sealed record ScenarioRunReport(
    DateTimeOffset CapturedAt,
    ActiveIncidentListReport Lab01,
    ActiveIncidentDetailsReport Lab02,
    ActiveIncidentSummaryReport Lab03,
    IncidentUpdateScanReport Lab04,
    IncidentPaginationReport Lab05,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IncidentConcurrencyReport? Lab06);

internal sealed record ActiveIncidentListReport(
    string Scenario,
    DateTimeOffset CapturedAt,
    IReadOnlyList<ActiveIncidentListResult> Results);

internal sealed record ActiveIncidentListResult(
    string Strategy,
    int Limit,
    int ItemCount,
    int QueryCount,
    double MedianQueryExecutionMilliseconds,
    double MedianDataAccessMilliseconds,
    string BodySha256);

internal sealed record ActiveIncidentDetailsReport(
    string Scenario,
    DateTimeOffset CapturedAt,
    IReadOnlyList<ActiveIncidentDetailsResult> Results);

internal sealed record ActiveIncidentDetailsResult(
    string Strategy,
    int Limit,
    int ItemCount,
    int QueryCount,
    long ExpectedStructuralRows,
    double MedianQueryExecutionMilliseconds,
    double MedianDataAccessMilliseconds,
    string BodySha256);

internal sealed record ActiveIncidentSummaryReport(
    string Scenario,
    DateTimeOffset CapturedAt,
    IReadOnlyList<ActiveIncidentSummaryResult> Results);

internal sealed record ActiveIncidentSummaryResult(
    string Strategy,
    int Limit,
    int ItemCount,
    int QueryCount,
    int RowCount,
    int ColumnCount,
    int MaterializedEntityCount,
    double MedianQueryExecutionMilliseconds,
    double MedianDataAccessMilliseconds,
    string BodySha256);

internal sealed record IncidentUpdateScanReport(
    string Scenario,
    DateTimeOffset CapturedAt,
    IReadOnlyList<IncidentUpdateScanMeasurement> Results);

internal sealed record IncidentUpdateScanMeasurement(
    string Strategy,
    int Limit,
    int ItemCount,
    int DistinctAuthorCount,
    int QueryCount,
    int RowCount,
    int ColumnCount,
    int MaterializedEntityCount,
    int TrackedEntries,
    double MedianQueryExecutionMilliseconds,
    double MedianDataAccessMilliseconds,
    string BodySha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IncidentUpdateScanMemory? Memory);

internal sealed record IncidentUpdateScanMemory(
    long MedianAllocatedBytes,
    long MedianBaselineManagedBytes,
    long MedianPeakManagedBytes);

internal sealed record IncidentPaginationReport(
    string Scenario,
    DateTimeOffset CapturedAt,
    IReadOnlyList<IncidentPageMeasurement> Results,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IncidentPaginationChanges? Changes);

internal sealed record IncidentPageMeasurement(
    string Strategy,
    int Page,
    int PageSize,
    int ItemCount,
    bool HasMore,
    int QueryCount,
    double MedianQueryExecutionMilliseconds,
    double MedianDataAccessMilliseconds,
    double MedianHttpMilliseconds,
    string BodySha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Explain);

internal sealed record IncidentPaginationChanges(
    string RepeatedByOffsetAfterInsert,
    string FirstAfterCursorAfterInsert,
    string MovedBeforeCursor,
    string FirstAfterCursorAfterMove,
    IReadOnlyList<string> SameTimestampInDescendingIdOrder);

internal sealed record IncidentConcurrencyReport(
    string Scenario,
    DateTimeOffset CapturedAt,
    string Sql,
    string FirstProposedTitle,
    string SecondProposedTitle,
    IReadOnlyList<IncidentConcurrencyResult> Results,
    string TitleAfterExplicitRetry,
    IReadOnlyList<int> ParallelStatuses,
    string TitleAfterParallelEdits);

internal sealed record IncidentConcurrencyResult(
    string Strategy,
    uint ObservedVersion,
    uint ReloadedVersion,
    uint CheckedVersion,
    int MatchedRows,
    int? SecondHttpStatus,
    string StoredTitle);
