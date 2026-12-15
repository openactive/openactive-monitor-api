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
/// Three kinds of field live here rather than on <see cref="PublisherNotificationBody"/>, and a
/// create or update can write none of them:
///
/// <list type="bullet">
/// <item>the reply, written only by the Jira webhook;</item>
/// <item><see cref="TypicalOpportunities"/>, <see cref="OpportunityShare"/> and
/// <see cref="Provider"/>, computed from other tables as the row is read and never stored;</item>
/// <item><see cref="JiraUrl"/>, built from <see cref="JiraKey"/> and the configured Jira site.</item>
/// </list>
/// </remarks>
public sealed class PublisherNotificationRow : PublisherNotificationBody
{
	public DateTime? CreatedAt { get; init; }
	public DateTime? UpdatedAt { get; init; }

	/// <summary>Jira ticket holding the publisher's reply, e.g. <c>OAT-3</c>. Null until they reply.</summary>
	public string? JiraKey { get; init; }

	/// <summary>
	/// The ticket to open to read the reply in full, including anything the publisher attached.
	/// Built from <see cref="JiraKey"/> when the row is read, never stored.
	/// </summary>
	public string? JiraUrl { get; init; }

	/// <summary>Whether the publisher confirmed they received the notification.</summary>
	public bool? Acknowledged { get; init; }

	/// <summary><c>fixed</c>, <c>fixing</c>, <c>need_help</c> or <c>not_an_issue</c>.</summary>
	public string? ResponseStatus { get; init; }

	/// <summary>When the publisher fixed the problems, or plans to.</summary>
	public DateOnly? FixBy { get; init; }

	/// <summary>What they have done or plan to do, as plain text.</summary>
	public string? ResponseDetails { get; init; }

	/// <summary>
	/// The organisation they typed on the form. Worth comparing against <c>publisher_name</c>: a
	/// mismatch usually means the notification reached someone at a different organisation.
	/// </summary>
	public string? ResponseOrganisation { get; init; }

	/// <summary>When the reply was submitted in Jira, UTC.</summary>
	public DateTime? RespondedAt { get; init; }

	/// <summary>
	/// Answers to any other question on the reply form, and any answer that no longer fits a column
	/// of its own, as <c>{ "label": "text" }</c>. For display only — nothing filters or counts on it.
	/// </summary>
	public JsonElement? ResponseAnswers { get; init; }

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
