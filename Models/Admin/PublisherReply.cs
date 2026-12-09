namespace MonitorApi.Models.Admin;

/// <summary>A publisher's answer to a notification email, as it came back from the Jira form.</summary>
/// <remarks>
/// <paramref name="Reference"/> is the notification row the reply belongs to, not a stored value:
/// the webhook uses it to find the row and the rest is what it writes. The publisher's email
/// address is deliberately not here — it stays in Jira.
/// </remarks>
/// <param name="Reference">The <c>publisher_notifications.id</c> pre-filled from the link in the email.</param>
/// <param name="JiraKey">The ticket the reply created, e.g. <c>OAT-3</c>.</param>
/// <param name="Acknowledged">Whether they ticked "we've received this notification".</param>
/// <param name="ResponseStatus"><c>fixed</c>, <c>fixing</c>, <c>need_help</c> or <c>not_an_issue</c>; null if unanswered or unrecognised.</param>
/// <param name="FixBy">When they fixed it, or plan to.</param>
/// <param name="ResponseDetails">What they have done or plan to do, as plain text.</param>
/// <param name="ResponseOrganisation">The organisation they typed, from the ticket summary.</param>
/// <param name="RespondedAt">When the reply was submitted in Jira, UTC.</param>
/// <param name="Answers">
/// Answers to the form's other questions, by the label configured for each, plus any answer that no
/// longer fits its own column. Display-only: nothing filters, counts or alerts on it.
/// </param>
public sealed record PublisherReply(
	string Reference,
	string JiraKey,
	bool Acknowledged,
	string? ResponseStatus,
	DateOnly? FixBy,
	string? ResponseDetails,
	string? ResponseOrganisation,
	DateTime RespondedAt,
	IReadOnlyDictionary<string, string> Answers);