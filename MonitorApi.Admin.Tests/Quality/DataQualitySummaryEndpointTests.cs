using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MonitorApi.Models.Admin;

namespace MonitorApi.Admin.Tests.Quality;

/// <summary>
/// Live-data tests for <c>/admin/data-quality/summary</c>. The arithmetic is pinned by
/// <see cref="DataQualitySummariserTests"/>; these check the wiring, the single-document envelope, the
/// filters and agreement with <c>/admin/feed-quality</c>. Never absolute counts.
/// </summary>
public class DataQualitySummaryEndpointTests(AdminApiFixture fixture) : IClassFixture<AdminApiFixture>
{
	private const string Route = "/admin/data-quality/summary";
	private const string FeedQualityRoute = "/admin/feed-quality";

	private readonly AdminApiFixture _fixture = fixture;

	private static readonly JsonSerializerOptions JsonOptions =
		new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

	private async Task<T> Get<T>(string route)
	{
		using var client = _fixture.CreateClient();
		var response = await client.GetAsync(_fixture.WithAdminToken(route));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
	}

	private Task<AdminDocument<DataQualitySummary>> Summary(string query = "") =>
		Get<AdminDocument<DataQualitySummary>>(Route + query);

	private Task<AdminSummarisedPage<FeedQualityRow, FeedQualitySummary>> FeedQuality(string query = "") =>
		Get<AdminSummarisedPage<FeedQualityRow, FeedQualitySummary>>(FeedQualityRoute + "?page_size=1" + query);

	[Fact]
	public async Task ReturnsASingleDocument()
	{
		var document = await Summary();

		Assert.NotNull(document.Data);
		Assert.Equal(1, document.Meta.Page);
		Assert.Equal(1, document.Meta.PageSize);
		Assert.Equal(1, document.Meta.Total);
		Assert.True(document.Meta.SnapshotDate > DateOnly.MinValue);
	}

	[Fact]
	public async Task RequiredProperties_FiguresAreInRangeAndBreakdownIsConsistent()
	{
		var s = (await Summary()).Data;
		var breakdown = s.RequiredPropertiesCompletenessBreakdown;

		Assert.Equal(breakdown.Sum(b => b.ItemsAssessed) == 0, s.RequiredPropertiesCompleteness is null);
		Assert.Equal(breakdown.Sum(b => b.FeedsReporting) == 0, s.RequiredPropertiesCompletenessPerFeed is null);
		foreach (var headline in new[] { s.RequiredPropertiesCompleteness, s.RequiredPropertiesCompletenessPerFeed }.OfType<double>())
		{
			Assert.InRange(headline, 0, 100);
		}

		Assert.All(breakdown, b =>
		{
			Assert.InRange(b.FeedsReporting, 0, b.TotalFeeds);
			Assert.True(b.ItemsAssessed >= 0);
			Assert.Equal(b.FeedsReporting == 0, b.AverageCompleteness is null);
			Assert.Equal(b.ItemsAssessed == 0, b.ItemWeightedCompleteness is null);
			foreach (var pct in new[] { b.AverageCompleteness, b.ItemWeightedCompleteness }.OfType<double>())
			{
				Assert.InRange(pct, 0, 100);
			}
		});
	}

	[Fact]
	public async Task AccessibilitySupport_FiguresAreInRangeAndBreakdownIsConsistent()
	{
		var s = (await Summary()).Data;
		var breakdown = s.AccessibilitySupportCompletenessBreakdown;

		Assert.Equal(breakdown.Sum(b => b.FeedsReporting) == 0, s.AccessibilitySupportCompleteness is null);
		if (s.AccessibilitySupportCompleteness is double headline)
		{
			Assert.InRange(headline, 0, 100);
		}

		Assert.All(breakdown, b =>
		{
			Assert.InRange(b.FeedsReporting, 0, b.TotalFeeds);
			Assert.Equal(b.FeedsReporting == 0, b.AverageCompleteness is null);
			if (b.AverageCompleteness is double avg)
			{
				Assert.InRange(avg, 0, 100);
			}
		});
	}

	[Fact]
	public async Task Breakdowns_ListTheSameFeedTypesInTheSameOrder()
	{
		var s = (await Summary()).Data;

		var required = s.RequiredPropertiesCompletenessBreakdown.Select(b => (b.FeedType, b.TotalFeeds)).ToList();
		var accessibility = s.AccessibilitySupportCompletenessBreakdown.Select(b => (b.FeedType, b.TotalFeeds)).ToList();

		Assert.Equal(required, accessibility);
		Assert.Equal(required.Select(r => r.FeedType).Distinct(StringComparer.OrdinalIgnoreCase).Count(), required.Count);

		var counts = required.Select(r => r.TotalFeeds).ToList();
		Assert.Equal(counts.OrderByDescending(c => c), counts);
	}

	[Fact]
	public async Task CoversTheSameFeedsAsFeedQuality()
	{
		var summary = await Summary();
		var quality = await FeedQuality();

		Assert.Equal(quality.Summary.TotalFeeds, summary.Data.RequiredPropertiesCompletenessBreakdown.Sum(b => b.TotalFeeds));
		Assert.Equal(quality.Meta.SnapshotDate, summary.Meta.SnapshotDate);
		Assert.Equal(
			quality.Summary.Completeness.AccessibilitySupport.FeedsReporting,
			summary.Data.AccessibilitySupportCompletenessBreakdown.Sum(b => b.FeedsReporting));
	}

	[Fact]
	public async Task DatasetFilter_NarrowsTheSummary()
	{
		var all = await FeedQuality();
		if (all.Data.Count == 0)
		{
			return;
		}

		var datasetUrl = "&dataset_url=" + Uri.EscapeDataString(all.Data[0].DatasetUrl);
		var filtered = (await Summary("?" + datasetUrl[1..])).Data;
		var expected = await FeedQuality(datasetUrl);

		var total = filtered.RequiredPropertiesCompletenessBreakdown.Sum(b => b.TotalFeeds);
		Assert.InRange(total, 1, all.Summary.TotalFeeds);
		Assert.Equal(expected.Summary.TotalFeeds, total);
	}

	[Fact]
	public async Task UnknownPublisher_SummarisesNothing()
	{
		var s = (await Summary("?publisher=" + Uri.EscapeDataString("no-such-publisher-" + Guid.NewGuid()))).Data;

		Assert.Null(s.RequiredPropertiesCompleteness);
		Assert.Null(s.RequiredPropertiesCompletenessPerFeed);
		Assert.Empty(s.RequiredPropertiesCompletenessBreakdown);
		Assert.Null(s.AccessibilitySupportCompleteness);
		Assert.Empty(s.AccessibilitySupportCompletenessBreakdown);
	}
}
