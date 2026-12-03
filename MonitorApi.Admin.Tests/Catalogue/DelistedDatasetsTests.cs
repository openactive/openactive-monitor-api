using MonitorApi.Services.Admin;

namespace MonitorApi.Admin.Tests.Catalogue;

/// <summary>
/// Deterministic tests for the delisted-dataset rule the health monitors share. No BigQuery credentials
/// and no fixture: the runs are hand-written.
/// </summary>
public class DelistedDatasetsTests
{
	private static readonly DateOnly Today = new(2026, 9, 22);

	private const string Listed = "https://listed.example.com/openactive";
	private const string Delisted = "https://delisted.example.com/openactive";

	private static CatalogueRun Run(int daysAgo, params string[] datasets) => new(Today.AddDays(-daysAgo), datasets);

	private sealed record Feed(string FeedId, string DatasetId);

	private static List<string> Kept(IReadOnlySet<string>? listed, params Feed[] feeds) =>
		DelistedDatasets.ExcludeDelisted(feeds, f => f.DatasetId, listed).Select(f => f.FeedId).ToList();

	[Fact]
	public void RunsConsidered_IsTheDocumentedValue()
	{
		Assert.Equal(3, DelistedDatasets.RunsConsidered);
	}

	[Fact]
	public void DatasetMissingFromEveryRunConsidered_IsExcluded()
	{
		var listed = DelistedDatasets.ListedDatasets([Run(0, Listed), Run(1, Listed), Run(2, Listed)]);

		Assert.Equal(["a"], Kept(listed, new Feed("a", Listed), new Feed("b", Delisted)));
	}

	[Fact]
	public void DatasetMissingOnlyFromAPartialLatestRun_IsStillListed()
	{
		// 2026-11-04: a whole system's datasets dropped out of one run and came back the next day.
		var listed = DelistedDatasets.ListedDatasets([Run(0, Listed), Run(1, Listed, Delisted), Run(2, Listed, Delisted)]);

		Assert.Equal(["a", "b"], Kept(listed, new Feed("a", Listed), new Feed("b", Delisted)));
	}

	[Fact]
	public void NoRuns_FiltersNothing()
	{
		var listed = DelistedDatasets.ListedDatasets([]);

		Assert.Null(listed);
		Assert.Equal(["a", "b"], Kept(listed, new Feed("a", Listed), new Feed("b", Delisted)));
	}

	[Fact]
	public void RunsThatListedNothing_AreIgnored()
	{
		Assert.Null(DelistedDatasets.ListedDatasets([Run(0), Run(1)]));

		var listed = DelistedDatasets.ListedDatasets([Run(0), Run(1, Listed)]);
		Assert.Equal(["a"], Kept(listed, new Feed("a", Listed), new Feed("b", Delisted)));
	}

	[Fact]
	public void FeedIsJudgedByItsCurrentDataset_SoAHostnameMoveKeepsIt()
	{
		// The old hostname is delisted, but the feed is attributed to the new one it moved to.
		const string oldHost = "https://club.oldhost.example/OpenActive/";
		const string newHost = "https://club.newhost.example/OpenActive/";
		var listed = DelistedDatasets.ListedDatasets([Run(0, newHost)]);

		Assert.Equal(["moved"], Kept(listed, new Feed("moved", newHost), new Feed("gone", oldHost)));
	}

	[Fact]
	public void Matching_IsExact()
	{
		var listed = DelistedDatasets.ListedDatasets([Run(0, "https://club.example/OpenActive/")]);

		Assert.Empty(Kept(listed,
			new Feed("case", "https://club.example/openactive/"),
			new Feed("slash", "https://club.example/OpenActive")));
	}
}
