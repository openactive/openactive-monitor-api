namespace MonitorApi;

/// <summary>
/// The Jira form publishers reply to notification emails with, and how Jira proves a reply is
/// genuine. Bound from the <c>Jira</c> configuration section.
/// </summary>
/// <remarks>
/// Split by sensitivity, as <see cref="GitHubOptions"/> is. The base URL and the field ids are
/// public and live in <c>appsettings.json</c>. <see cref="WebhookSecret"/> is a secret:
/// an empty placeholder in <c>appsettings.json</c> and supplied by the gitignored
/// <c>appsettings.Development.json</c> locally, by App Service application settings in
/// production (<c>Jira__WebhookSecret</c>) and by a repository secret in CI. Never commit it.
/// 
/// An empty <see cref="WebhookSecret"/> makes the reply webhook refuse every request rather
/// than wave them through, the same way unset <c>Api:AdminToken</c> closes the admin surface.
/// 
/// The field ids are configuration rather than constants so that a change to the Jira form is 
/// a setting to update, not a release.
/// </remarks>
public class JiraOptions
{
    public const string SectionName = "Jira";

    /// <summary>Shared secret Jira sends in the <c>X-Webhook-Secret</c> header. Empty refuses every reply.</summary>
	public string WebhookSecret { get; set; } = "";

	/// <summary>The Jira site the tickets live on, used to build the link a steward clicks.</summary>
	public string BaseUrl { get; set; } = "https://theodi.atlassian.net";

    /// <summary> The notification row id, pre-filled from the link in the email. </summary>
    public string ReferenceField { get; set; } = "customfield_10550";

    /// <summary>The "we've received this notification" checkbox.</summary>
    public string AcknowledgedField { get; set; } = "customfield_10554";

    /// <summary>Fixed / Fixing / Need help/ Not an issue.</summary>
    public string StatusField { get; set; } = "customfield_10552";

    /// <summary>When the publisher fixed it, or plans to</summary>
    public string FixByField { get; set; } = "customfield_10553";

    /// <summary>What they have done or plan to do. Rich text, not a plain string.</summary>
    public string DetailsField { get; set; } = "customfield_10555";

	/// <summary>
	/// The form's "Response status" options, mapped to what <c>response_status</c> holds. Keys are
	/// the labels as typed in Jira, matched ignoring case. Rename an option in the form, or add a
	/// fifth, and this is the only thing that changes.
	/// </summary>
	/// <remarks>
	/// Empty here and populated from <c>appsettings.json</c>, because configuration binding adds to
	/// a dictionary rather than replacing it — a default set here could be grown but never
	/// corrected. An option that matches nothing is kept as text, not rejected.
	/// </remarks>
	public Dictionary<string, string> StatusValues { get; set; } = [];

	/// <summary>
	/// Every other question on the form, as Jira field id → the label to store the answer under.
	/// Add a question here and its answer appears in <c>response_answers</c> with no release; leave
	/// it out and the answer is not stored at all.
	/// </summary>
	/// <remarks>
	/// An allowlist rather than a sweep of every <c>customfield_*</c> Jira sends, so a question
	/// somebody adds without thinking — an email, a phone number — cannot reach BigQuery by
	/// accident. Not storing the publisher's email is only a decision while this stays a list.
	/// </remarks>
	public Dictionary<string, string> Questions { get; set; } = [];
}