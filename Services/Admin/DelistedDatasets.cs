using Google.Cloud.BigQuery.V2;

namespace MonitorApi.Services.Admin;

/// <summary>One daily feed-discovery run from <c>feed_ingestion</c>: the dataset URLs the catalogues listed that day.</summary>
public sealed record CatalogueRun(DateOnly Day, IReadOnlyList<string> Datasets);

/// <summary>
/// Decides which datasets the OpenActive catalogues still list, so the health monitors can leave out
/// datasets a system provider has delisted.
/// </summary>
/// <remarks>
/// A provider removing a dataset from its catalogue is a business decision, not a fault. The crawler
/// stops crawling a delisted dataset the same day, but the monitors' lookback windows still hold its
/// history, so without this it would be reported as a stall or decline indefinitely.
///
/// A dataset counts as listed when <em>any</em> of the last <see cref="RunsConsidered"/> discovery runs
/// lists it, rather than only the latest. Discovery runs are sometimes partial (on 2026-11-04 a whole
/// system's datasets dropped out for a single run), and a partial run must not hide real incidents.
/// </remarks>
public static class DelistedDatasets
{
	/// <summary>
	/// Discovery runs, counting back from the snapshot date, a dataset must be absent from before it is
	/// treated as delisted.
	/// </summary>
	public const int RunsConsidered = 3;

	/// <summary>
	/// The union of the datasets listed by <paramref name="runs"/>, or <c>null</c> when no run listed any —
	/// meaning the listing is unknown and nothing should be filtered.
	/// </summary>
	/// <param name="runs">The discovery runs to consider, already limited to the last <see cref="RunsConsidered"/>.</param>
	public static IReadOnlySet<string>? ListedDatasets(IEnumerable<CatalogueRun> runs)
	{
		HashSet<string>? listed = null;

		foreach (var run in runs)
		{
			// A run that listed nothing is a failed discovery, not an empty ecosystem: it says nothing
			// about what is listed, and treating it as a listing would filter out every dataset.
			if (run.Datasets.Count == 0)
			{
				continue;
			}

			listed ??= new HashSet<string>(StringComparer.Ordinal);
			listed.UnionWith(run.Datasets);
		}

		return listed;
	}

	/// <summary>
	/// Keeps the feeds whose dataset is listed. Returns <paramref name="feeds"/> unchanged when
	/// <paramref name="listed"/> is <c>null</c>.
	/// </summary>
	/// <remarks>
	/// Applied to each feed's <em>current</em> dataset — the one the monitors attribute it to — so a feed
	/// whose publisher moved hostname is kept under its new, listed name even though the old name is delisted.
	/// </remarks>
	public static IEnumerable<T> ExcludeDelisted<T>(
		IEnumerable<T> feeds,
		Func<T, string> datasetOf,
		IReadOnlySet<string>? listed) =>
		listed is null ? feeds : feeds.Where(feed => listed.Contains(datasetOf(feed)));
}

/// <summary>SQL and row parsing for the catalogue listings in <c>feed_ingestion</c>.</summary>
internal static class DelistedDatasetsQuery
{
	/// <summary>
	/// The most recent <c>@runs</c> discovery runs on or before <c>@as_of</c>, each with the dataset URLs
	/// it listed.
	/// </summary>
	/// <param name="feedIngestionTable">Fully qualified <c>feed_ingestion</c> table name.</param>
	public static string RecentRunsSql(string feedIngestionTable) =>
		$"""
		SELECT DATE(ingestion_date) AS run_day,
		       JSON_VALUE_ARRAY(datasets) AS datasets
		FROM {feedIngestionTable}
		WHERE DATE(ingestion_date) <= @as_of
		ORDER BY ingestion_date DESC
		LIMIT @runs
		""";

	public static IReadOnlyList<BigQueryParameter> RecentRunsParameters(DateOnly asOf, int runs) =>
	[
		new BigQueryParameter("as_of", BigQueryDbType.Date, asOf.ToDateTime(TimeOnly.MinValue)),
		new BigQueryParameter("runs", BigQueryDbType.Int64, runs),
	];

	public static CatalogueRun ParseRun(Dictionary<string, object> row)
	{
		var day = row.GetValueOrDefault("run_day") switch
		{
			DateTime dateTime => DateOnly.FromDateTime(dateTime),
			DateOnly date => date,
			var other => DateOnly.Parse(other?.ToString() ?? "", System.Globalization.CultureInfo.InvariantCulture),
		};

		var datasets = row.GetValueOrDefault("datasets") is System.Collections.IEnumerable items and not string
			? items.Cast<object?>()
				.Select(item => item?.ToString())
				.Where(url => !string.IsNullOrEmpty(url))
				.Select(url => url!)
				.ToList()
			: [];

		return new CatalogueRun(day, datasets);
	}
}
