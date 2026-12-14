using System.Text.Json;

namespace MonitorApi.Models.Admin;

/// <summary>Writable fields for a publisher notification (create/update body).</summary>
public class PublisherNotificationBody
{
	public required string Id { get; init; }
	public string? PublisherId { get; init; }
	public string? PublisherName { get; init; }
	public string? DatasetUrl { get; init; }
	public long? ProblemCount { get; init; }
	public IReadOnlyList<string> Monitors { get; init; } = [];
	public long? OldestDaysOpen { get; init; }
	public string? Status { get; init; }
	public string? Stakeholder { get; init; }
	public string? Contact { get; init; }
	public DateOnly? DateContacted { get; init; }
	public string? Notes { get; init; }
	public JsonElement? Problems { get; init; }

	/// <summary>
	/// What came of the outreach, one entry per problem: JSON the dashboard owns, like
	/// <see cref="Problems"/>, passed through unvalidated. A PATCH overwrites it like every other column.
	/// </summary>
	public JsonElement? Outcomes { get; init; }
}

/// <summary>One publisher on the notification list (API response).</summary>
/// <remarks>
/// The last three fields are computed when the row is read and are never stored, so they are not on
/// <see cref="PublisherNotificationBody"/> and a write never carries them.
/// </remarks>
public sealed class PublisherNotificationRow : PublisherNotificationBody
{
	public DateTime? CreatedAt { get; init; }
	public DateTime? UpdatedAt { get; init; }

	/// <summary>
	/// Median daily future opportunities across the publisher's feeds over the last 120 days, every
	/// feed kind counted as reported (Slots included). Null when the publisher has no completed
	/// ingestion run in that window.
	/// </summary>
	public long? TypicalOpportunities { get; init; }

	/// <summary><see cref="TypicalOpportunities"/> over the sum of every publisher's, from 0 to 1.</summary>
	public double? OpportunityShare { get; init; }

	/// <summary>Host of the platform publishing the publisher's catalogue, e.g. <c>app.bookteq.com</c>.</summary>
	public string? Provider { get; init; }
}
