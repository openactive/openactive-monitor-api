namespace MonitorApi.Models.Admin;

/// <summary>Counts for the whole publisher notification list</summary>
public sealed class PublisherNotificationSummary
{
    public required int Publishers { get; init; }
    public required int Open { get; init; }
    public required int InProgress { get; init; }
    public required int Resolved { get; init; }
    public required int Closed { get; init; }

    /// <summary>
    /// Publishers taken off the work list without being resolved — a retired dataset, say. Counted in
    /// <see cref="Publishers"/> like any other row.
    /// </summary>
    public required int Excluded { get; init; }

    public required int NeverContacted { get; init; }

    /// <summary>
    /// Publishers who have ever answered a notification email through the Jira form, whatever state
    /// their row is in now. A measure of how well the emails land, not a queue.
    /// </summary>
    public required int Responded { get; init; }

    /// <summary>
    /// Publishers emailed about live problems who have not answered yet. Only rows a steward still
    /// has work on; a closed row is nobody's queue.
    /// </summary>
    public required int AwaitingResponse { get; init; }

    /// <summary>Publishers whose reply asked for help, on rows still being worked on.</summary>
    public required int NeedHelp { get; init; }

    public required int Alerts { get; init; }
}