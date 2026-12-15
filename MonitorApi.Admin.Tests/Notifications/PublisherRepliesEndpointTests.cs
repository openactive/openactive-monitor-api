using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MonitorApi.Models.Admin;

namespace MonitorApi.Admin.Tests.Notifications;

/// <summary>
/// Live BigQuery tests for the Jira reply webhook. Seeds a unique dummy row, posts a reply against
/// it, reads the row back, then deletes it. Never asserts absolute estate counts.
/// </summary>
/// <remarks>
/// The negative cases matter more than the happy one. This route authenticates differently from the
/// rest of the admin surface, so the tests pin that the admin token opens neither its header nor its
/// query string, and that an unreadable body is refused rather than half-written.
/// </remarks>
[Collection(PublisherNotificationsWrites.Name)]
public class PublisherRepliesEndpointTests(AdminApiFixture fixture) : IClassFixture<AdminApiFixture>
{
	private const string ListRoute = "/admin/publisher-notifications";
	private const string RepliesRoute = "/admin/publisher-notifications/replies";
	private const string SecretHeader = "X-Webhook-Secret";

	private readonly AdminApiFixture _fixture = fixture;

	private static readonly JsonSerializerOptions JsonOptions =
		new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

	[Fact]
	public async Task Reply_IsWrittenOntoTheRowWithoutDisturbingTheSteward()
	{
		var id = $"pn_test-{Guid.NewGuid():N}";
		using var client = _fixture.CreateClient();

		try
		{
			var seed = new PublisherNotificationBody
			{
				Id = id,
				PublisherId = "pub_test-dummy",
				PublisherName = "Test Dummy Publisher",
				DatasetUrl = "https://dummy-publisher.example.org/openactive",
				ProblemCount = 1,
				Monitors = ["single_feed_stall"],
				OldestDaysOpen = 3,
				Status = "open",
				Stakeholder = "Test Steward",
				Contact = "dummy.publisher@example.org",
				Notes = "reply endpoint test seed",
			};

			var created = await client.PostAsJsonAsync(_fixture.WithAdminToken(ListRoute), seed, JsonOptions);
			Assert.Equal(HttpStatusCode.Created, created.StatusCode);

			var posted = await Post(client, ReplyBody(id), Secret());
			Assert.Equal(HttpStatusCode.NoContent, posted.StatusCode);

			var row = await ReadRow(client, id);

			Assert.Equal("OAT-9001", row.JiraKey);
			Assert.NotNull(row.JiraUrl);
			Assert.EndsWith("/browse/OAT-9001", row.JiraUrl);
			Assert.True(row.Acknowledged);
			Assert.Equal("need_help", row.ResponseStatus);
			Assert.Equal(new DateOnly(2026, 12, 16), row.FixBy);
			Assert.Equal("We are on it.", row.ResponseDetails);
			Assert.Equal("Example Leisure Trust", row.ResponseOrganisation);
			Assert.NotNull(row.RespondedAt);

			// The reply names reply columns only, so the steward's own work on the row survives it.
			Assert.Equal("open", row.Status);
			Assert.Equal("Test Steward", row.Stakeholder);
			Assert.Equal("reply endpoint test seed", row.Notes);
			Assert.Equal(seed.DatasetUrl, row.DatasetUrl);
		}
		finally
		{
			var deleted = await client.DeleteAsync(_fixture.WithAdminToken($"{ListRoute}/{id}"));
			Assert.True(
				deleted.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound,
				$"cleanup delete returned {deleted.StatusCode}");
		}
	}

	[Fact]
	public async Task Reply_WithNoSecret_IsRefused()
	{
		using var client = _fixture.CreateClient();
		var response = await Post(client, ReplyBody("pn_whatever"), secret: null);

		Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
	}

	[Fact]
	public async Task Reply_WithTheWrongSecret_IsRefused()
	{
		using var client = _fixture.CreateClient();
		var response = await Post(client, ReplyBody("pn_whatever"), "not-the-secret");

		Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
	}

	/// <summary>
	/// The admin token opens the rest of the surface and must open nothing here, in either place a
	/// caller might try it.
	/// </summary>
	[Fact]
	public async Task Reply_IsNotOpenedByTheAdminToken()
	{
		using var client = _fixture.CreateClient();

		var inHeader = await Post(client, ReplyBody("pn_whatever"), _fixture.AdminToken);
		Assert.Equal(HttpStatusCode.Forbidden, inHeader.StatusCode);

		var request = new HttpRequestMessage(HttpMethod.Post, _fixture.WithAdminToken(RepliesRoute))
		{
			Content = new StringContent(ReplyBody("pn_whatever"), Encoding.UTF8, "application/json"),
		};
		var inQueryString = await client.SendAsync(request);
		Assert.Equal(HttpStatusCode.Forbidden, inQueryString.StatusCode);
	}

	[Fact]
	public async Task Reply_WithAnUnknownReference_IsNotFound()
	{
		using var client = _fixture.CreateClient();
		var response = await Post(client, ReplyBody($"pn_test-missing-{Guid.NewGuid():N}"), Secret());

		Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
	}

	[Fact]
	public async Task Reply_ThatIsNotJson_IsRejected()
	{
		using var client = _fixture.CreateClient();
		var response = await Post(client, "not json", Secret());

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task Reply_WithNoReference_IsRejected()
	{
		const string body = """{ "key": "OAT-9002", "fields": { "summary": "Example Leisure Trust" } }""";

		using var client = _fixture.CreateClient();
		var response = await Post(client, body, Secret());

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	/// <summary>A form submission, shaped as Jira Automation posts it.</summary>
	private static string ReplyBody(string reference) => $$"""
		{
			"key": "OAT-9001",
			"fields": {
				"summary": "Example Leisure Trust",
				"updated": "2026-12-09T10:14:02.024+0000",
				"customfield_10550": "{{reference}}",
				"customfield_10552": { "value": "Need help" },
				"customfield_10553": "2026-12-16",
				"customfield_10554": [{ "value": "Yes, we've received this notification" }],
				"customfield_10555": {
					"type": "doc",
					"version": 1,
					"content": [
						{ "type": "paragraph", "content": [{ "type": "text", "text": "We are on it." }] }
					]
				}
			}
		}
		""";

	private static async Task<HttpResponseMessage> Post(HttpClient client, string body, string? secret)
	{
		var request = new HttpRequestMessage(HttpMethod.Post, RepliesRoute)
		{
			Content = new StringContent(body, Encoding.UTF8, "application/json"),
		};

		if (secret is not null)
		{
			request.Headers.Add(SecretHeader, secret);
		}

		return await client.SendAsync(request);
	}

	private async Task<PublisherNotificationRow> ReadRow(HttpClient client, string id)
	{
		var response = await client.GetAsync(_fixture.WithAdminToken(ListRoute));
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);

		var page = await response.Content.ReadFromJsonAsync<AdminPage<PublisherNotificationRow>>(JsonOptions);
		return Assert.Single(page!.Data, row => row.Id == id);
	}

	/// <summary>
	/// The shared secret, with a failure that names the missing setting. Without it every request is
	/// a 403 by design, which would otherwise read as a broken endpoint rather than a missing config.
	/// </summary>
	private string Secret()
	{
		Assert.False(
			string.IsNullOrWhiteSpace(_fixture.WebhookSecret),
			"Jira:WebhookSecret is not configured. Add it to appsettings.Development.json, and as the " +
			"JIRA_WEBHOOK_SECRET repository secret for CI — the webhook refuses everything without it.");

		return _fixture.WebhookSecret;
	}
}