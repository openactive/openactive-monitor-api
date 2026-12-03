using Microsoft.Extensions.Options;
using MonitorApi.Models.Admin;
using MonitorApi.Services.Admin;

namespace MonitorApi.Controllers.Admin;

/// <summary>
/// Base class for admin controllers that run the health monitors, holding the loading of the data
/// those monitors detect against — the <c>opportunity_ingestion</c> publishing history, and the
/// <c>opportunities</c> orphan counts.
/// </summary>
/// <remarks>
/// Sits between <see cref="AdminControllerBase"/> and the monitor controllers so that the per-monitor
/// endpoints and the cross-monitor summary read the same data the same way, rather than each
/// controller growing its own copy of the window arithmetic.
/// </remarks>
public abstract class MonitorControllerBase(IOptions<BigQueryOptions> bigQueryOptions, IOptions<ApiOptions> apiOptions)
	: AdminControllerBase(bigQueryOptions, apiOptions)
{
	/// <summary>
	/// The day to evaluate the monitors against: the caller's <paramref name="asOf"/>, else the latest
	/// day in the ingestion table. Returns <c>null</c> when the table is empty.
	/// </summary>
	/// <remarks>
	/// Always the <c>opportunity_ingestion</c> day, including for monitors that read
	/// <c>opportunities</c>: that table is a mirror refreshed by the same pipeline, so the ingestion
	/// day is its provenance, and one resolution keeps <c>meta.snapshot_date</c> meaning the same
	/// thing across the whole admin surface.
	/// </remarks>
	protected async Task<DateOnly?> ResolveSnapshotDate(DateOnly? asOf)
	{
		if (asOf is not null)
		{
			return asOf;
		}

		var row = await QuerySingle(IngestionHistoryQuery.SnapshotDateSql(Fq(Tables.OpportunityIngestion)));
		return row?.GetValueOrDefault("snapshot_date") is DateTime snapshot
			? DateOnly.FromDateTime(snapshot)
			: null;
	}

	/// <summary>Loads per-feed publishing history for the window the monitors need.</summary>
	/// <param name="snapshotDate">The day the analysis runs against; the window ends here.</param>
	/// <param name="historyDays">Days of publishing history to load for detection.</param>
	/// <param name="trendDays">
	/// Trailing days for which the daily <c>updated</c> counts are also loaded, to fill the per-incident
	/// trend column.
	/// </param>
	/// <param name="ignoreFirstIngestionDate">
	/// When set, drops the earliest <c>ingestion_date</c> in the table so the initial bulk data load is
	/// not counted as a day the feeds published.
	/// </param>
	protected async Task<List<FeedIngestionHistory>> LoadHistories(DateOnly snapshotDate, int historyDays, int trendDays, bool ignoreFirstIngestionDate = false)
	{
		var rows = await Query(
			IngestionHistoryQuery.HistorySql(Fq(Tables.OpportunityIngestion), ignoreFirstIngestionDate),
			IngestionHistoryQuery.HistoryParameters(
				snapshotDate.AddDays(-historyDays),
				snapshotDate,
				snapshotDate.AddDays(-(trendDays - 1))));

		var histories = await rows.Select(IngestionHistoryQuery.ParseHistory).ToListAsync();
		return await ExcludeDelisted(histories, h => h.DatasetId, snapshotDate);
	}

	/// <summary>
	/// Loads per-feed daily ingestion status for the window the error monitors need — the sibling of
	/// <see cref="LoadHistories"/> for monitors that detect on the outcome of each run rather than on
	/// how much it published.
	/// </summary>
	/// <param name="snapshotDate">The day the analysis runs against; the window ends here.</param>
	/// <param name="historyDays">Days of status history to load before <paramref name="snapshotDate"/>.</param>
	/// <remarks>
	/// The earliest ingestion date is kept, unlike in <see cref="LoadHistories"/>: the initial bulk load
	/// inflates what a feed published that day, but the status it reported is a real ingestion outcome.
	/// </remarks>
	protected async Task<List<FeedStatusHistory>> LoadStatusHistories(DateOnly snapshotDate, int historyDays)
	{
		var rows = await Query(
			IngestionStatusQuery.StatusHistorySql(Fq(Tables.OpportunityIngestion)),
			IngestionStatusQuery.StatusHistoryParameters(snapshotDate.AddDays(-historyDays), snapshotDate));

		var histories = await rows.Select(IngestionStatusQuery.ParseStatusHistory).ToListAsync();
		return await ExcludeDelisted(histories, h => h.DatasetId, snapshotDate);
	}

	/// <summary>
	/// Loads per-feed daily forward-supply history for the window the future-decline monitor needs — the
	/// third sibling of <see cref="LoadHistories"/> and <see cref="LoadStatusHistories"/>, for the monitor
	/// that detects on the <em>level</em> of a feed's supply rather than on how much it published or how
	/// its runs ended.
	/// </summary>
	/// <param name="snapshotDate">The day the analysis runs against; the window ends here.</param>
	/// <param name="historyDays">Days of supply history to load before <paramref name="snapshotDate"/>.</param>
	/// <param name="ignoredKinds">
	/// Feed kinds to leave out of the history entirely, so the monitor never sees them. Passed in by the
	/// caller rather than fixed here, so the endpoints and the summary tile that must agree can be seen to
	/// share one list.
	/// </param>
	/// <remarks>
	/// Only <c>COMPLETE</c> runs come back, so the earliest ingestion date needs no special handling: the
	/// initial bulk load inflates what a feed published that day, but the forward supply it reported
	/// afterwards is a real measurement and is the first point any comparison can start from.
	/// </remarks>
	protected async Task<List<FeedFutureSupplyHistory>> LoadFutureSupply(
		DateOnly snapshotDate,
		int historyDays,
		IEnumerable<string> ignoredKinds)
	{
		var rows = await Query(
			FutureSupplyQuery.FutureSupplySql(Fq(Tables.OpportunityIngestion)),
			FutureSupplyQuery.FutureSupplyParameters(
				snapshotDate.AddDays(-historyDays), snapshotDate, ignoredKinds));

		var histories = await rows.Select(FutureSupplyQuery.ParseFutureSupply).ToListAsync();
		return await ExcludeDelisted(histories, h => h.DatasetId, snapshotDate);
	}

	/// <summary>
	/// The datasets the catalogues list as of <paramref name="snapshotDate"/>, or <c>null</c> when
	/// <c>feed_ingestion</c> has no run on or before that day and the listing is unknown.
	/// </summary>
	/// <remarks>
	/// Memoised per snapshot date for the life of the controller (one request), so the summary, which
	/// runs several loaders, reads <c>feed_ingestion</c> once. See <see cref="DelistedDatasets"/> for
	/// how a dataset counts as listed.
	/// </remarks>
	protected Task<IReadOnlySet<string>?> LoadListedDatasets(DateOnly snapshotDate)
	{
		if (!listedDatasets.TryGetValue(snapshotDate, out var listed))
		{
			listed = Load();
			listedDatasets[snapshotDate] = listed;
		}

		return listed;

		async Task<IReadOnlySet<string>?> Load()
		{
			var rows = await Query(
				DelistedDatasetsQuery.RecentRunsSql(Fq(Tables.FeedIngestion)),
				DelistedDatasetsQuery.RecentRunsParameters(snapshotDate, DelistedDatasets.RunsConsidered));

			return DelistedDatasets.ListedDatasets(await rows.Select(DelistedDatasetsQuery.ParseRun).ToListAsync());
		}
	}

	private readonly Dictionary<DateOnly, Task<IReadOnlySet<string>?>> listedDatasets = [];

	/// <summary>
	/// Drops the feeds whose current dataset the catalogues no longer list, so the monitors never report
	/// on a dataset its system provider has delisted.
	/// </summary>
	/// <remarks>
	/// Applied here, after the per-feed rows are aggregated and before any detector sees them, so every
	/// monitor endpoint and the summary tiles built from the same loaders agree. Filtering on the feed's
	/// attributed (latest) dataset rather than on raw rows keeps the full history of a feed whose
	/// publisher moved hostname.
	/// </remarks>
	private async Task<List<T>> ExcludeDelisted<T>(List<T> feeds, Func<T, string> datasetOf, DateOnly snapshotDate)
	{
		if (feeds.Count == 0)
		{
			return feeds;
		}

		var listed = await LoadListedDatasets(snapshotDate);
		return DelistedDatasets.ExcludeDelisted(feeds, datasetOf, listed).ToList();
	}

	/// <summary>
	/// Loads descriptive fields for a specific set of datasets — publisher name and dataset name, for
	/// hydrating a dataset-scoped monitor's output.
	/// </summary>
	/// <remarks>
	/// Bounded to the datasets that actually raised an incident rather than the whole estate, and
	/// skipped entirely when nothing was detected. Shared here, like the loaders around it, so every
	/// dataset-scoped monitor resolves publisher identity the same way.
	/// </remarks>
	protected async Task<Dictionary<string, DatasetMetadata>> LoadDatasetMetadata(IReadOnlyCollection<string> datasetUrls)
	{
		if (datasetUrls.Count == 0)
		{
			return [];
		}

		var rows = await Query(
			DatasetMetadataQuery.DatasetMetadataSql(Fq(Tables.Feeds), Fq(Tables.FeedQuality)),
			DatasetMetadataQuery.DatasetMetadataParameters(datasetUrls));

		var metadata = new Dictionary<string, DatasetMetadata>(StringComparer.Ordinal);
		await foreach (var row in rows)
		{
			var record = DatasetMetadataQuery.ParseDatasetMetadata(row);
			metadata[record.DatasetUrl] = record;
		}

		return metadata;
	}

	/// <summary>
	/// Loads descriptive fields for a specific set of feeds — name, type, URL and quality score.
	/// </summary>
	/// <remarks>
	/// The feed-scoped sibling of <see cref="LoadDatasetMetadata"/>, with the same bounding: only the
	/// feeds the monitor is about to report on.
	/// </remarks>
	protected async Task<Dictionary<string, FeedMetadata>> LoadFeedMetadata(IReadOnlyCollection<string> feedIds)
	{
		if (feedIds.Count == 0)
		{
			return [];
		}

		var rows = await Query(
			IngestionHistoryQuery.FeedMetadataSql(Fq(Tables.Feeds), Fq(Tables.FeedQuality)),
			IngestionHistoryQuery.FeedMetadataParameters(feedIds));

		var metadata = new Dictionary<string, FeedMetadata>(StringComparer.Ordinal);
		await foreach (var row in rows)
		{
			var record = IngestionHistoryQuery.ParseFeedMetadata(row);
			metadata[record.FeedId] = record;
		}

		return metadata;
	}

	/// <summary>
	/// Loads per-dataset, per-kind orphaned-child counts from <c>opportunities</c>.
	/// </summary>
	/// <remarks>
	/// Takes no window and no date: <c>opportunities</c> holds current state, so every child in it is
	/// one a consumer can see today and all of them are counted.
	///
	/// Returns every dataset and kind, including those with no orphans at all — deciding which of them
	/// is an incident belongs to <see cref="OrphanedChildrenDetector"/>. Shared with the cross-monitor
	/// summary so its tile is reduced from the very same rows the endpoint reports, rather than from a
	/// second query that has to agree.
	/// </remarks>
	protected async Task<List<DatasetKindOrphanCounts>> LoadOrphanCounts()
	{
		var rows = await Query(OrphanedChildrenQuery.OrphanCountsSql(Fq(Tables.Opportunities)));

		return await rows.Select(OrphanedChildrenQuery.ParseOrphanCounts).ToListAsync();
	}
}
