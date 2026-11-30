// The data quality summary in one file: the slice of feed_quality it reads, the SQL that loads it, and
// the pure summariser that reduces it to estate-wide headline figures — the same one-file convention as
// FeedQualityMonitor.cs. DataQualitySummariser references no BigQuery and no ASP.NET, so it is unit
// tested without credentials.
//
// Not a monitor: feed_quality is current state with no history.
//
// Adding a figure: add its column to FeedDataQuality, the SQL and Parse; reduce it in Summarise
// (Completeness() covers any per-feed percentage); add the pair of properties to DataQualitySummary.

using MonitorApi.Models;
using MonitorApi.Models.Admin;

namespace MonitorApi.Services.Admin;

/// <summary>
/// The columns of one feed's <c>feed_quality</c> row that the data quality summary reads.
/// </summary>
/// <param name="FeedId">Identifier of the feed.</param>
/// <param name="DatasetUrl">Dataset the feed belongs to.</param>
/// <param name="FeedType">Opportunity kind the feed publishes, as stored; may be <c>null</c> or blank.</param>
/// <param name="RequiredPropertiesCompleteness">
/// <c>required_properties_completeness</c>: item-weighted percentage (0–100) of required properties
/// present. <c>null</c> when the feed has no scorable items.
/// </param>
/// <param name="RequiredPropertiesItems">
/// Items that figure was taken over, from <c>required_properties_breakdown.items</c>. <c>null</c> when
/// the breakdown is absent.
/// </param>
/// <param name="AccessibilitySupportCompleteness">
/// <c>accessibility_support_completeness</c>: percentage (0–100). <c>null</c> when not measured.
/// </param>
public sealed record FeedDataQuality(
	string FeedId,
	string DatasetUrl,
	string? FeedType,
	double? RequiredPropertiesCompleteness,
	long? RequiredPropertiesItems,
	double? AccessibilitySupportCompleteness);

/// <summary>
/// Reduces a set of feed assessments to the data quality headline figures, each with a per-feed-type
/// breakdown.
/// </summary>
/// <remarks>
/// The rules:
///
/// <list type="bullet">
/// <item><description>
/// A feed with a <c>null</c> value for a column is excluded from that column's means and item totals,
/// but still counted in each breakdown entry's <c>total_feeds</c>. It is unmeasured, not 0% complete.
/// </description></item>
/// <item><description>
/// Required-properties completeness is headlined item-weighted: each reporting feed with a positive
/// item count is weighted by that count. This is the weighting the assessment uses within a feed, so
/// the headline is the completeness of the whole collection treated as one big feed. The unweighted
/// per-feed mean is published beside it (<c>required_properties_completeness_per_feed</c>) and in
/// every breakdown entry.
/// </description></item>
/// <item><description>
/// Other completeness columns carry no item count, so they are headlined as an unweighted mean over
/// the reporting feeds.
/// </description></item>
/// <item><description>
/// Feed types are trimmed and grouped case-insensitively. A <c>null</c> or blank type is grouped as
/// <see cref="FeedQualitySummariser.UnknownValue"/>, so each breakdown accounts for every feed.
/// </description></item>
/// <item><description>
/// Percentages are rounded to two decimal places, the precision the source columns are stored at.
/// Rounding happens last, so no figure is derived from an already-rounded one.
/// </description></item>
/// <item><description>
/// Every breakdown is ordered by feed count descending, then feed type ascending, so the same input
/// always produces the same response and every breakdown lists the types in the same order.
/// </description></item>
/// </list>
/// </remarks>
public static class DataQualitySummariser
{
	/// <summary>Decimal places the published percentages are rounded to.</summary>
	public const int Decimals = 2;

	/// <summary>Reduces every assessment given to one summary.</summary>
	public static DataQualitySummary Summarise(IEnumerable<FeedDataQuality> feeds)
	{
		var rows = feeds as IReadOnlyList<FeedDataQuality> ?? feeds.ToList();
		var byType = ByFeedType(rows);
		var requiredProperties = RequiredProperties.Of(rows);

		return new DataQualitySummary
		{
			RequiredPropertiesCompleteness = requiredProperties.ItemWeighted,
			RequiredPropertiesCompletenessPerFeed = requiredProperties.Average,
			RequiredPropertiesCompletenessBreakdown = [.. byType.Select(g =>
			{
				var figures = RequiredProperties.Of(g.Feeds);
				return new RequiredPropertiesFeedTypeBreakdown
				{
					FeedType = g.FeedType,
					TotalFeeds = g.Feeds.Count,
					FeedsReporting = figures.FeedsReporting,
					AverageCompleteness = figures.Average,
					ItemWeightedCompleteness = figures.ItemWeighted,
					ItemsAssessed = figures.Items,
				};
			})],

			AccessibilitySupportCompleteness = Average(rows, f => f.AccessibilitySupportCompleteness),
			AccessibilitySupportCompletenessBreakdown = Completeness(byType, f => f.AccessibilitySupportCompleteness),
		};
	}

	/// <summary>
	/// The feeds grouped by type, in the order every breakdown presents them: most feeds first, then by
	/// feed type.
	/// </summary>
	private static IReadOnlyList<(string FeedType, IReadOnlyList<FeedDataQuality> Feeds)> ByFeedType(
		IReadOnlyList<FeedDataQuality> rows) =>
		[.. rows
			.GroupBy(f => Label(f.FeedType), StringComparer.OrdinalIgnoreCase)
			.Select(g => (FeedType: g.Key, Feeds: (IReadOnlyList<FeedDataQuality>)[.. g]))
			.OrderByDescending(g => g.Feeds.Count)
			.ThenBy(g => g.FeedType, StringComparer.OrdinalIgnoreCase)];

	/// <summary>The unweighted per-type breakdown of any per-feed percentage column.</summary>
	private static IReadOnlyList<CompletenessFeedTypeBreakdown> Completeness(
		IReadOnlyList<(string FeedType, IReadOnlyList<FeedDataQuality> Feeds)> byType,
		Func<FeedDataQuality, double?> column) =>
		[.. byType.Select(g => new CompletenessFeedTypeBreakdown
		{
			FeedType = g.FeedType,
			TotalFeeds = g.Feeds.Count,
			FeedsReporting = g.Feeds.Count(f => column(f) is not null),
			AverageCompleteness = Average(g.Feeds, column),
		})];

	/// <summary>Rounded mean of a column over the feeds that report it; <c>null</c> when none does.</summary>
	private static double? Average(IReadOnlyList<FeedDataQuality> rows, Func<FeedDataQuality, double?> column)
	{
		var reported = rows.Select(column).OfType<double>().ToList();
		return reported.Count > 0 ? Round(reported.Average()) : null;
	}

	private static string Label(string? feedType) =>
		string.IsNullOrWhiteSpace(feedType) ? FeedQualitySummariser.UnknownValue : feedType.Trim();

	private static double Round(double value) =>
		Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

	/// <summary>The required-properties figures, computed once for any set of feeds.</summary>
	private sealed record RequiredProperties(int FeedsReporting, double? Average, double? ItemWeighted, long Items)
	{
		public static RequiredProperties Of(IReadOnlyList<FeedDataQuality> rows)
		{
			var reported = rows.Where(f => f.RequiredPropertiesCompleteness is not null).ToList();
			var weighted = reported.Where(f => f.RequiredPropertiesItems > 0).ToList();
			var items = weighted.Sum(f => f.RequiredPropertiesItems!.Value);

			return new RequiredProperties(
				reported.Count,
				DataQualitySummariser.Average(reported, f => f.RequiredPropertiesCompleteness),
				items > 0
					? Round(weighted.Sum(f => f.RequiredPropertiesCompleteness!.Value * f.RequiredPropertiesItems!.Value) / items)
					: null,
				items);
		}
	}
}

/// <summary>
/// SQL and row parsing for the data quality summary. Table names arrive already fully qualified;
/// filter values are bound by <see cref="FeedQualityQuery.FeedQualityParameters"/>, since the filters
/// are the same as <c>/admin/feed-quality</c>'s.
/// </summary>
internal static class DataQualitySummaryQuery
{
	/// <summary>
	/// Every assessed feed's summarised columns, narrowed by the supplied filters.
	/// </summary>
	/// <remarks>
	/// Only the item count is lifted out of <c>required_properties_breakdown</c>; the per-kind detail is
	/// not needed. <c>SAFE_CAST</c> because a feed with no scorable items stores a JSON <c>null</c>
	/// breakdown, from which <c>JSON_VALUE</c> yields SQL <c>NULL</c>.
	///
	/// <c>publisher</c> resolves through <c>feeds</c> exactly as in
	/// <see cref="FeedQualityQuery.FeedQualitySql"/>, collapsed to one row per dataset so it cannot fan
	/// the feeds out.
	/// </remarks>
	public static string Sql(
		string feedQualityTable,
		string feedsTable,
		bool filterByDatasetUrl,
		bool filterByPublisher)
	{
		var conditions = new List<string>();

		if (filterByDatasetUrl)
		{
			conditions.Add("q.dataset_url IN UNNEST(@dataset_urls)");
		}

		if (filterByPublisher)
		{
			conditions.Add("p.publisher_name IN UNNEST(@publishers)");
		}

		var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : "";

		return $"""
			WITH publishers AS (
			  SELECT dataset_url, MIN(publisher_name) AS publisher_name
			  FROM {feedsTable}
			  GROUP BY dataset_url
			)
			SELECT q.feed_id,
			       q.dataset_url,
			       q.feed_type,
			       q.required_properties_completeness,
			       SAFE_CAST(JSON_VALUE(q.required_properties_breakdown, '$.items') AS INT64) AS required_properties_items,
			       q.accessibility_support_completeness
			FROM {feedQualityTable} AS q
			LEFT JOIN publishers AS p USING (dataset_url)
			{where}
			""";
	}

	/// <summary>Reads one row of <see cref="Sql"/>. NULL columns are absent from the dictionary.</summary>
	public static FeedDataQuality Parse(Dictionary<string, object> row) =>
		new(
			(string)row["feed_id"],
			(string)row["dataset_url"],
			row.GetValueOrDefault("feed_type") as string,
			BigQueryValueParser.AsDouble(row.GetValueOrDefault("required_properties_completeness")),
			BigQueryValueParser.AsLong(row.GetValueOrDefault("required_properties_items")),
			BigQueryValueParser.AsDouble(row.GetValueOrDefault("accessibility_support_completeness")));
}
