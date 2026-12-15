using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MonitorApi.Models.Admin;

namespace MonitorApi.Admin.Tests.Notifications;

/// <summary>
/// Live BigQuery tests for publisher notification CRUD. Seeds a unique dummy row, checks envelopes
/// and round-trips, then deletes it. Never asserts absolute estate counts.
/// </summary>
[Collection(PublisherNotificationsWrites.Name)]
public class PublisherNotificationsEndpointTests(AdminApiFixture fixture) : IClassFixture<AdminApiFixture>
{
	private const string ListRoute = "/admin/publisher-notifications";
	private const string SummaryRoute = "/admin/publisher-notifications/summary";

	private readonly AdminApiFixture _fixture = fixture;

	private static readonly JsonSerializerOptions JsonOptions =
		new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

	[Fact]
	public async Task List_ReturnsPagedEnvelope()
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(_fixture.WithAdminToken(ListRoute));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);

		var page = await response.Content.ReadFromJsonAsync<AdminPage<PublisherNotificationRow>>(JsonOptions);
		Assert.NotNull(page);
		Assert.NotNull(page.Data);
		Assert.True(page.Meta.Page >= 1);
		Assert.True(page.Meta.PageSize >= 1);
		Assert.True(page.Meta.Total >= 0);

		foreach (var row in page.Data)
		{
			Assert.True(row.TypicalOpportunities is null or >= 0, $"{row.Id}: {row.TypicalOpportunities}");
			Assert.True(row.OpportunityShare is null or (>= 0 and <= 1), $"{row.Id}: {row.OpportunityShare}");
		}
	}

	[Fact]
	public async Task List_CarriesTheReadOnlyProfileFields()
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(_fixture.WithAdminToken(ListRoute));
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);

		using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		foreach (var row in json.RootElement.GetProperty("data").EnumerateArray())
		{
			Assert.True(row.TryGetProperty("typical_opportunities", out _));
			Assert.True(row.TryGetProperty("opportunity_share", out _));
			Assert.True(row.TryGetProperty("provider", out _));
		}
	}

	/// <summary>
	/// Every row carries the reply keys whether or not the publisher has replied, so the dashboard can
	/// bind them without checking for their presence first.
	/// </summary>
	[Fact]
	public async Task List_CarriesTheReplyFields()
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(_fixture.WithAdminToken(ListRoute));
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);

		using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		foreach (var row in json.RootElement.GetProperty("data").EnumerateArray())
		{
			Assert.True(row.TryGetProperty("jira_key", out _));
			Assert.True(row.TryGetProperty("jira_url", out _));
			Assert.True(row.TryGetProperty("acknowledged", out _));
			Assert.True(row.TryGetProperty("response_status", out _));
			Assert.True(row.TryGetProperty("fix_by", out _));
			Assert.True(row.TryGetProperty("response_details", out _));
			Assert.True(row.TryGetProperty("response_organisation", out _));
			Assert.True(row.TryGetProperty("responded_at", out _));
			Assert.True(row.TryGetProperty("response_answers", out _));
		}
	}

	[Fact]
	public async Task Summary_ReturnsDocumentEnvelopeWithNonNegativeCounts()
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(_fixture.WithAdminToken(SummaryRoute));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);

		var document = await response.Content.ReadFromJsonAsync<AdminDocument<PublisherNotificationSummary>>(JsonOptions);
		Assert.NotNull(document);
		Assert.Equal(1, document.Meta.Page);
		Assert.Equal(1, document.Meta.PageSize);
		Assert.Equal(1, document.Meta.Total);

		var summary = document.Data;
		Assert.True(summary.Publishers >= 0);
		Assert.True(summary.Open >= 0);
		Assert.True(summary.InProgress >= 0);
		Assert.True(summary.Resolved >= 0);
		Assert.True(summary.Closed >= 0);
		Assert.True(summary.NeverContacted >= 0);
		Assert.True(summary.Excluded >= 0);
		Assert.True(summary.Responded >= 0);
		Assert.True(summary.AwaitingResponse >= 0);
		Assert.True(summary.NeedHelp >= 0);

		// Every value the status column holds has a bucket, so the buckets account for every row.
		// This goes red if a new status appears uncounted — which is exactly when to hear about it.
		Assert.Equal(
			summary.Publishers,
			summary.Open + summary.InProgress + summary.Resolved + summary.Closed + summary.Excluded);
		Assert.True(summary.Alerts >= 0);
	}

	[Fact]
	public async Task CreateUpdateDelete_RoundTrip()
	{
		var id = $"pn_test-{Guid.NewGuid():N}";
		using var client = _fixture.CreateClient();

		try
		{
			var createBody = new PublisherNotificationBody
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
				Notes = "endpoint test seed",
				Outcomes = JsonDocument.Parse(
					"""[{"incident_key":"single_feed_stall:feed:test","resolution":"not_fixed","metrics":[]}]""")
					.RootElement,
			};

			var createResponse = await client.PostAsJsonAsync(
				_fixture.WithAdminToken(ListRoute),
				createBody,
				JsonOptions);
			Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

			var created = await createResponse.Content
				.ReadFromJsonAsync<AdminDocument<PublisherNotificationRow>>(JsonOptions);
			Assert.NotNull(created);
			Assert.Equal(id, created.Data.Id);
			Assert.Equal("open", created.Data.Status);
			Assert.Equal(createBody.DatasetUrl, created.Data.DatasetUrl);
			Assert.NotNull(created.Data.CreatedAt);
			Assert.NotNull(created.Data.UpdatedAt);
			Assert.Equal("not_fixed", created.Data.Outcomes!.Value[0].GetProperty("resolution").GetString());

			// The table has no primary key, so the controller enforces the id's uniqueness itself.
			var duplicateResponse = await client.PostAsJsonAsync(
				_fixture.WithAdminToken(ListRoute),
				createBody,
				JsonOptions);
			Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

			var listResponse = await client.GetAsync(_fixture.WithAdminToken(ListRoute));
			Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
			var list = await listResponse.Content.ReadFromJsonAsync<AdminPage<PublisherNotificationRow>>(JsonOptions);
			Assert.Contains(list!.Data, row => row.Id == id);

			var updateBody = new PublisherNotificationBody
			{
				Id = id,
				PublisherId = createBody.PublisherId,
				PublisherName = createBody.PublisherName,
				DatasetUrl = "https://dummy-publisher.example.org/openactive/v2",
				ProblemCount = 2,
				Monitors = ["single_feed_stall", "feed_ingestion_error"],
				OldestDaysOpen = 5,
				Status = "in_progress",
				Stakeholder = "Test Steward",
				Contact = "dummy.publisher@example.org",
				DateContacted = DateOnly.FromDateTime(DateTime.UtcNow),
				Notes = "endpoint test updated",
				Outcomes = JsonDocument.Parse(
					"""
					[{"incident_key":"single_feed_stall:feed:test","resolution":"fixed",
					  "metrics":[{"metric":"failing_feeds_recovered","before":1,"after":0,"value":1}]}]
					""").RootElement,
			};

			var updateResponse = await client.PatchAsJsonAsync(
				_fixture.WithAdminToken($"{ListRoute}/{id}"),
				updateBody,
				JsonOptions);
			Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

			var updated = await updateResponse.Content
				.ReadFromJsonAsync<AdminDocument<PublisherNotificationRow>>(JsonOptions);
			Assert.NotNull(updated);
			Assert.Equal("in_progress", updated.Data.Status);
			Assert.Equal(2, updated.Data.ProblemCount);
			Assert.Equal(2, updated.Data.Monitors.Count);
			Assert.Equal("endpoint test updated", updated.Data.Notes);
			Assert.Equal(updateBody.DatasetUrl, updated.Data.DatasetUrl);
			var outcome = updated.Data.Outcomes!.Value[0];
			Assert.Equal("fixed", outcome.GetProperty("resolution").GetString());
			Assert.Equal(1, outcome.GetProperty("metrics")[0].GetProperty("value").GetDouble());

			// The profile is computed per publisher name; this dummy publisher has no feeds, so it has none.
			Assert.Null(updated.Data.TypicalOpportunities);
			Assert.Null(updated.Data.OpportunityShare);
			Assert.Null(updated.Data.Provider);

			// PATCH overwrites every column: a body without outcomes clears them.
			var clearResponse = await client.PatchAsJsonAsync(
				_fixture.WithAdminToken($"{ListRoute}/{id}"),
				new PublisherNotificationBody { Id = id, PublisherName = createBody.PublisherName, Status = "in_progress" },
				JsonOptions);
			Assert.Equal(HttpStatusCode.OK, clearResponse.StatusCode);
			var cleared = await clearResponse.Content
				.ReadFromJsonAsync<AdminDocument<PublisherNotificationRow>>(JsonOptions);
			Assert.True(
				cleared!.Data.Outcomes is null || cleared.Data.Outcomes.Value.ValueKind == JsonValueKind.Null,
				"a PATCH that omits outcomes clears them");
		}
		finally
		{
			var deleteResponse = await client.DeleteAsync(
				_fixture.WithAdminToken($"{ListRoute}/{id}"));
			Assert.True(
				deleteResponse.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound,
				$"cleanup delete returned {deleteResponse.StatusCode}");
		}

		var missing = await client.DeleteAsync(_fixture.WithAdminToken($"{ListRoute}/{id}"));
		Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

		var updateMissing = await client.PatchAsJsonAsync(
			_fixture.WithAdminToken($"{ListRoute}/{id}"),
			new PublisherNotificationBody { Id = id, Status = "closed" },
			JsonOptions);
		Assert.Equal(HttpStatusCode.NotFound, updateMissing.StatusCode);
	}
}
