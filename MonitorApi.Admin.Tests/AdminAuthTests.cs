using System.Net;

namespace MonitorApi.Admin.Tests;

/// <summary>
/// The admin surface is gated on <c>Api:AdminToken</c> and must not accept the public analytics token,
/// nor should the public surface accept the admin token.
/// </summary>
public class AdminAuthTests(AdminApiFixture fixture) : IClassFixture<AdminApiFixture>
{
	private readonly AdminApiFixture _fixture = fixture;

	/// <summary>Every admin route.</summary>
	private static readonly string[] Routes =
	[
		"/admin/summary",
		"/admin/single-feed-stall-incidents",
		"/admin/single-feed-stall-trend",
		"/admin/dataset-stall-incidents",
		"/admin/dataset-stall-trend",
		"/admin/feed-ingestion-error-incidents",
		"/admin/feed-ingestion-error-trend",
		"/admin/dataset-orphaned-children-incidents",
		"/admin/dataset-future-decline-incidents",
		"/admin/dataset-future-decline-trend",
		"/admin/feed-quality",
		"/admin/feed-custom-properties",
		"/admin/data-quality/summary",
		"/admin/active-places-site-mappings",
		"/admin/active-places-coverage",
		"/admin/publisher-notifications",
		"/admin/publisher-notifications/summary",
		"/admin/ecosystem-growth-trend",
		"/admin/activity-coverage",
		"/admin/activity-coverage/summary",
		"/admin/activity-coverage/top-activities",
		"/admin/catalog-requests",
		"/admin/tooling-issues",
		"/admin/metric-snapshots",
	];

	/// <summary>
	/// Routes that answer from GitHub rather than BigQuery. They stay in the forbidden cases, which are
	/// refused before GitHub is called, but not in <see cref="AdminToken_IsAccepted"/>: a successful
	/// request reads GitHub anonymously, and its 60-requests-an-hour-per-IP limit makes that flaky in CI.
	/// </summary>
	private static readonly HashSet<string> GitHubRoutes =
	[
		"/admin/catalog-requests",
		"/admin/tooling-issues",
	];

	public static TheoryData<string> AdminRoutes() => [.. Routes];

	/// <summary><see cref="AdminRoutes"/> without the <see cref="GitHubRoutes"/>.</summary>
	public static TheoryData<string> AcceptedRoutes() => [.. Routes.Where(route => !GitHubRoutes.Contains(route))];

	[Theory]
	[MemberData(nameof(AdminRoutes))]
	public async Task NoToken_IsForbidden(string route)
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(route);

		Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
	}

	[Theory]
	[MemberData(nameof(AdminRoutes))]
	public async Task WrongToken_IsForbidden(string route)
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(AdminApiFixture.WithToken(route, "not-the-admin-token"));

		Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
	}

	[Theory]
	[MemberData(nameof(AdminRoutes))]
	public async Task PublicAccessToken_IsNotAcceptedByAdminEndpoints(string route)
	{
		Assert.NotEqual(_fixture.PublicAccessToken, _fixture.AdminToken);

		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(AdminApiFixture.WithToken(route, _fixture.PublicAccessToken));

		Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
	}

	[Theory]
	[MemberData(nameof(AcceptedRoutes))]
	public async Task AdminToken_IsAccepted(string route)
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(_fixture.WithAdminToken(route));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
	}

	[Fact]
	public async Task AdminToken_IsNotAcceptedByPublicEndpoints()
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(AdminApiFixture.WithToken("/publishers", _fixture.AdminToken));

		Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
	}
}
