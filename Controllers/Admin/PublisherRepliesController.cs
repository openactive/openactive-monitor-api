using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Options;
using MonitorApi.Models.Admin;
using MonitorApi.Services.Admin;

namespace MonitorApi.Controllers.Admin;

/// <summary>
/// Where Jira posts a publisher's answer to a notification email. Called by a Jira Automation rule,
/// never by the dashboard.
/// </summary>
/// <remarks>
/// Its own controller rather than another action on <see cref="PublisherNotificationsController"/>,
/// because <see cref="OnActionExecuting"/> is overridden here and a filter covers every action on
/// its controller. Sharing one would put the steward's routes behind the webhook secret and take
/// them out from behind the admin token.
///
/// Not cached: a write must be visible to the next read.
/// </remarks>
[OutputCache(NoStore = true)]
public class PublisherRepliesController(
	IOptions<BigQueryOptions> bigQueryOptions,
	IOptions<ApiOptions> apiOptions,
	IOptions<JiraOptions> jiraOptions,
	ILogger<PublisherRepliesController> logger)
	: AdminControllerBase(bigQueryOptions, apiOptions)
{
	/// <summary>The header Jira carries the shared secret in.</summary>
	public const string SecretHeader = "X-Webhook-Secret";

	private readonly JiraOptions jira = jiraOptions.Value;

	/// <summary>
	/// Authenticates Jira by a shared secret in a request header, in place of the admin token the
	/// rest of the surface checks.
	/// </summary>
	/// <remarks>
	/// Jira cannot hold the admin token, and a token in the URL would be written to Jira's own audit
	/// log and to every proxy log on the way. A header keeps it out of both, and a secret of its own
	/// means a leak costs this one route rather than the whole admin surface.
	///
	/// An unset secret refuses everything, as an unset admin token does. Compared in fixed time so a
	/// caller cannot learn it a character at a time from how quickly it is rejected.
	/// </remarks>
	[NonAction]
	public override void OnActionExecuting(ActionExecutingContext context)
	{
		var configured = jira.WebhookSecret;
		var supplied = context.HttpContext.Request.Headers[SecretHeader].ToString();

		if (string.IsNullOrWhiteSpace(configured) || !SecretMatches(configured, supplied))
		{
			context.Result = new ObjectResult(new { message = "Please provide a valid webhook secret." })
			{
				StatusCode = StatusCodes.Status403Forbidden,
			};
		}
	}

	/// <summary>Record a publisher's reply against the notification row it answers.</summary>
	/// <remarks>
	/// Posted by a Jira Automation rule on the reply form's request type, with the body set to
	/// "Issue data (Jira format)" and the shared secret in the <c>X-Webhook-Secret</c> header.
	///
	/// Writes the reply columns only, so it cannot disturb a steward's work on the row, and keeps the
	/// latest reply only — Jira holds the history and <c>jira_key</c> links back to it.
	///
	/// Answers with no body. Jira records the response to a web request in its automation audit log,
	/// and the row carries the steward's own contact address and private notes; none of that should
	/// travel back out to a log publishers' tickets live beside.
	///
	/// A reply whose reference matches no row answers 404 and is not retried: the ticket stays in
	/// Jira's queue for someone to deal with by hand.
	/// </remarks>
	/// <response code="204">The reply was written to the row.</response>
	/// <response code="400">The body was not a readable reply, or carried no notification reference.</response>
	/// <response code="403">The shared secret was missing, wrong, or not configured on this API.</response>
	/// <response code="404">No notification row has that reference.</response>
	[HttpPost("publisher-notifications/replies")]
	[Consumes("application/json")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(StatusCodes.Status400BadRequest)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	[ProducesResponseType(StatusCodes.Status404NotFound)]
	public async Task<IActionResult> Record()
	{
		var json = await ReadBody();

		PublisherReply reply;
		try
		{
			reply = JiraReplyParser.Parse(json, jira, DateTime.UtcNow);
		}
		catch (InvalidDataException e)
		{
			LogUnreadable(json, e);
			return BadRequest(new { message = $"The reply could not be read: {e.Message}" });
		}

		var table = Fq(Tables.PublisherNotifications);

		var existing = await QuerySingle(
			PublisherNotificationsQuery.GetByIdSql(table),
			PublisherNotificationsQuery.IdParameter(reply.Reference));

		if (existing is null)
		{
			logger.LogWarning(
				"Jira reply {JiraKey} references publisher notification {Reference}, which does not exist.",
				reply.JiraKey, reply.Reference);

			return NotFound(new { message = "No publisher notification has that reference." });
		}

		await QuerySingle(
			PublisherNotificationsQuery.UpdateReplySql(table),
			PublisherNotificationsQuery.ReplyParameters(reply));

		return NoContent();
	}

	/// <summary>
	/// The raw request body. Read as text rather than model-bound: the parser works on the document
	/// Jira sends, and a bound model would have to mirror the whole issue shape to reach five fields.
	/// </summary>
	private async Task<string> ReadBody()
	{
		using var reader = new StreamReader(Request.Body, Encoding.UTF8);
		return await reader.ReadToEndAsync();
	}

	/// <summary>
	/// Logs enough to repair a broken form without recording what the publisher wrote. The body
	/// carries their email address and their own words, so only the field ids that were answered are
	/// logged, never a value.
	/// </summary>
	private void LogUnreadable(string json, Exception e)
	{
		string fields;
		try
		{
			using var document = JsonDocument.Parse(json);

			var root = document.RootElement;
			var issue = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("issue", out var wrapped)
				? wrapped
				: root;

			fields = issue.ValueKind == JsonValueKind.Object &&
				issue.TryGetProperty("fields", out var answered) && answered.ValueKind == JsonValueKind.Object
					? string.Join(", ", answered.EnumerateObject()
						.Where(field => field.Value.ValueKind != JsonValueKind.Null)
						.Select(field => field.Name))
					: "none";
		}
		catch (JsonException)
		{
			fields = "unreadable";
		}

		logger.LogWarning(e, "Jira posted a reply that could not be read. Fields answered: {Fields}", fields);
	}

	/// <summary>
	/// Compares the supplied secret against the configured one without leaking how much of it matched
	/// through timing. Lengths differing is still visible, which tells an attacker nothing useful.
	/// </summary>
	private static bool SecretMatches(string configured, string supplied) =>
		CryptographicOperations.FixedTimeEquals(
			Encoding.UTF8.GetBytes(configured), Encoding.UTF8.GetBytes(supplied));
}