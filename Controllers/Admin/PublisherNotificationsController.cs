using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Options;
using MonitorApi.Models.Admin;
using MonitorApi.Services.Admin;

namespace MonitorApi.Controllers.Admin;

/// <summary>
/// Publisher notification list: read/write work list for stewards.
/// Not cached- writes must be visible immediately.
/// </summary>
[OutputCache(NoStore = true)]
public class PublisherNotificationsController(
	IOptions<BigQueryOptions> bigQueryOptions,
	IOptions<ApiOptions> apiOptions,
	IOptions<JiraOptions> jiraOptions)
	: AdminControllerBase(bigQueryOptions, apiOptions)
{
	private readonly JiraOptions jira = jiraOptions.Value;

	/// <summary>
	/// List publisher notification rows. Beyond the stored fields each row carries the publisher's
	/// reply, if they have sent one, and four read-only fields computed when the row is read and never
	/// stored: <c>typical_opportunities</c> (the median daily future-opportunity total of the
	/// publisher's feeds over the last 120 days, every feed kind counted as reported),
	/// <c>opportunity_share</c> (that figure over the sum of every publisher's, 0 to 1),
	/// <c>provider</c> (the host of the platform publishing the publisher's catalogue) and
	/// <c>jira_url</c> (the ticket holding the reply). Each is null when unknown.
	/// </summary>
	[HttpGet("publisher-notifications")]
	[ProducesResponseType(typeof(AdminPage<PublisherNotificationRow>), StatusCodes.Status200OK)]
	public async Task<ActionResult<AdminPage<PublisherNotificationRow>>> List(
		int page = 1,
		int page_size = DefaultPageSize)
	{
		var rows = new List<PublisherNotificationRow>();
		var today = DateOnly.FromDateTime(DateTime.UtcNow);

		await foreach (var row in await Query(
			PublisherNotificationsQuery.ListSql(
				Fq(Tables.PublisherNotifications), Fq(Tables.OpportunityIngestion), Fq(Tables.Feeds)),
			PublisherNotificationsQuery.ProfileWindowParameter(today)))
		{
			rows.Add(PublisherNotificationsQuery.ParseRow(row, jira.BaseUrl));
		}

		return Ok(Paginate(rows, page, page_size, today));
	}

	/// <summary>Summary counts for the publisher notification list.</summary>
	[HttpGet("publisher-notifications/summary")]
	[ProducesResponseType(typeof(AdminDocument<PublisherNotificationSummary>), StatusCodes.Status200OK)]
	public async Task<ActionResult<AdminDocument<PublisherNotificationSummary>>> Summary()
	{
		var table = Fq(Tables.PublisherNotifications);
		var row = await QuerySingle(PublisherNotificationsQuery.SummarySql(table));
		var summary = PublisherNotificationsQuery.ParseSummary(row);
		var snapshotDate = DateOnly.FromDateTime(DateTime.UtcNow);
		return Ok(Document(summary, snapshotDate));
	}

	/// <summary>
	/// Create a publisher notification row. The id is supplied by the caller and must be new: a row
	/// that already has it answers 409 and nothing is written.
	/// </summary>
	/// <remarks>
	/// The table has no primary key, so without this check a retried POST would insert a second row
	/// with the same id, which every later PATCH and DELETE would then hit together. The check and the
	/// insert are two statements, so two concurrent POSTs of one id can still both succeed; the daily
	/// notification job is the only creator and runs alone.
	/// </remarks>
	[HttpPost("publisher-notifications")]
	[ProducesResponseType(typeof(AdminDocument<PublisherNotificationRow>), StatusCodes.Status201Created)]
	[ProducesResponseType(StatusCodes.Status409Conflict)]
	public async Task<ActionResult<AdminDocument<PublisherNotificationRow>>> Create(
		[FromBody] PublisherNotificationBody body)
	{
		var table = Fq(Tables.PublisherNotifications);

		var existing = await QuerySingle(
			PublisherNotificationsQuery.GetByIdSql(table),
			PublisherNotificationsQuery.IdParameter(body.Id));

		if (existing is not null)
		{
			return Conflict(new { message = "A publisher notification with this id already exists." });
		}

		await QuerySingle(
			PublisherNotificationsQuery.InsertSql(table),
			PublisherNotificationsQuery.InsertParameters(body));

		var row = await ReadRow(body.Id);

		var parsed = PublisherNotificationsQuery.ParseRow(row!, jira.BaseUrl);
		var snapshotDate = DateOnly.FromDateTime(DateTime.UtcNow);
		return StatusCode(StatusCodes.Status201Created, Document(parsed, snapshotDate));
	}

	/// <summary>Update a publisher notification row. Id comes from the URL.</summary>
	[HttpPatch("publisher-notifications/{id}")]
	[ProducesResponseType(typeof(AdminDocument<PublisherNotificationRow>), StatusCodes.Status200OK)]
	[ProducesResponseType(StatusCodes.Status404NotFound)]
	public async Task<ActionResult<AdminDocument<PublisherNotificationRow>>> Update(
		string id,
		[FromBody] PublisherNotificationBody body)
	{
		var table = Fq(Tables.PublisherNotifications);

		var existing = await QuerySingle(
			PublisherNotificationsQuery.GetByIdSql(table),
			PublisherNotificationsQuery.IdParameter(id));

		if (existing is null)
		{
			return NotFound(new { message = "Publisher notification not found." });
		}

		await QuerySingle(
			PublisherNotificationsQuery.UpdateSql(table),
			PublisherNotificationsQuery.UpdateParameters(id, body));

		var row = await ReadRow(id);

		var parsed = PublisherNotificationsQuery.ParseRow(row!, jira.BaseUrl);
		var snapshotDate = DateOnly.FromDateTime(DateTime.UtcNow);
		return Ok(Document(parsed, snapshotDate));
	}

	/// <summary>Delete a publisher notification row.</summary>
	[HttpDelete("publisher-notifications/{id}")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(StatusCodes.Status404NotFound)]
	public async Task<IActionResult> Delete(string id)
	{
		var table = Fq(Tables.PublisherNotifications);
		var idParam = PublisherNotificationsQuery.IdParameter(id);

		var existing = await QuerySingle(
			PublisherNotificationsQuery.GetByIdSql(table),
			idParam);

		if (existing is null)
		{
			return NotFound(new { message = "Publisher notification not found." });
		}

		await QuerySingle(PublisherNotificationsQuery.DeleteSql(table), idParam);
		return NoContent();
	}

	/// <summary>One row with its read-only profile, as a write answers with it.</summary>
	private Task<Dictionary<string, object>?> ReadRow(string id) =>
		QuerySingle(
			PublisherNotificationsQuery.GetRowByIdSql(
				Fq(Tables.PublisherNotifications), Fq(Tables.OpportunityIngestion), Fq(Tables.Feeds)),
			PublisherNotificationsQuery.IdParameter(id),
			PublisherNotificationsQuery.ProfileWindowParameter(DateOnly.FromDateTime(DateTime.UtcNow)));
}
