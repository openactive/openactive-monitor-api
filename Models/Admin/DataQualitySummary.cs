namespace MonitorApi.Models.Admin;

/// <summary>
/// Estate-wide data quality headline figures from <c>feed_quality</c>, each with a per-feed-type
/// breakdown beside it.
/// </summary>
/// <remarks>
/// Every figure is named after the <c>feed_quality</c> column it summarises, and its breakdown is the
/// same name with <c>_breakdown</c> appended. Percentages are 0–100, rounded to two decimal places,
/// and <c>null</c> — never <c>0</c> — when no feed reports the value.
///
/// A feed with no value for a column is left out of that column's figures, never counted as 0%.
/// The breakdown entries say how many feeds each figure was taken over.
///
/// The figures are <b>not all averaged the same way</b>, because the source columns do not carry the
/// same information. <see cref="RequiredPropertiesCompleteness"/> is weighted by item count, because
/// the assessment records how many items it scored. <see cref="AccessibilitySupportCompleteness"/> is
/// a mean over feeds, each counting once, because there is no item count behind it to weight by.
/// <see cref="RequiredPropertiesCompletenessPerFeed"/> is the required-properties figure averaged the
/// per-feed way, for comparing the two like-for-like.
/// </remarks>
public sealed class DataQualitySummary
{
	/// <summary>
	/// Percentage of spec-required properties present across the whole collection: each feed's
	/// <c>required_properties_completeness</c> weighted by the number of items it scored, so it is the
	/// completeness of the average item rather than the average feed. <c>null</c> when no feed reports a
	/// figure with items behind it.
	/// </summary>
	public required double? RequiredPropertiesCompleteness { get; init; }

	/// <summary>
	/// Mean of the feeds' <c>required_properties_completeness</c>, each reporting feed counting once, so
	/// it is the completeness of the average feed rather than the average item. Averaged the same way as
	/// <see cref="AccessibilitySupportCompleteness"/>, so the two compare like-for-like. <c>null</c> when
	/// no feed reports a figure.
	/// </summary>
	public required double? RequiredPropertiesCompletenessPerFeed { get; init; }

	/// <summary>
	/// <see cref="RequiredPropertiesCompleteness"/> per <c>feed_type</c>, with the per-feed mean and
	/// the counts behind each figure.
	/// </summary>
	public required IReadOnlyList<RequiredPropertiesFeedTypeBreakdown> RequiredPropertiesCompletenessBreakdown { get; init; }

	/// <summary>
	/// Mean of the feeds' <c>accessibility_support_completeness</c> (the share of a feed's items stating
	/// accessibility support), each reporting feed counting once. <c>null</c> when no feed reports it.
	/// </summary>
	public required double? AccessibilitySupportCompleteness { get; init; }

	/// <summary><see cref="AccessibilitySupportCompleteness"/> per <c>feed_type</c>.</summary>
	public required IReadOnlyList<CompletenessFeedTypeBreakdown> AccessibilitySupportCompletenessBreakdown { get; init; }
}

/// <summary>Required-properties completeness for the feeds of one <c>feed_type</c>.</summary>
/// <remarks>
/// Ordered by <c>total_feeds</c> descending, then by feed type. Every feed type appears, including those
/// with no reporting feed (their averages are <c>null</c>), so <c>total_feeds</c> sums to the number of
/// feeds summarised.
/// </remarks>
public sealed class RequiredPropertiesFeedTypeBreakdown
{
	/// <summary>The feed type as stored, e.g. <c>SessionSeries</c>. <c>unknown</c> where it is <c>NULL</c> or blank.</summary>
	public required string FeedType { get; init; }

	/// <summary>Feeds of this type, with or without a figure.</summary>
	public required int TotalFeeds { get; init; }

	/// <summary>Feeds of this type carrying a figure.</summary>
	public required int FeedsReporting { get; init; }

	/// <summary>Unweighted mean over this type's reporting feeds, 0–100 to two decimal places; <c>null</c> when none reports.</summary>
	public required double? AverageCompleteness { get; init; }

	/// <summary>
	/// Item-weighted mean over this type's reporting feeds, 0–100 to two decimal places; <c>null</c> when
	/// none has items. The per-type equivalent of <see cref="DataQualitySummary.RequiredPropertiesCompleteness"/>.
	/// </summary>
	public required double? ItemWeightedCompleteness { get; init; }

	/// <summary>Items scored across this type's reporting feeds — the weight behind <see cref="ItemWeightedCompleteness"/>.</summary>
	public required long ItemsAssessed { get; init; }
}

/// <summary>A per-feed completeness column averaged over the feeds of one <c>feed_type</c>.</summary>
/// <remarks>Ordered and complete as <see cref="RequiredPropertiesFeedTypeBreakdown"/> is.</remarks>
public sealed class CompletenessFeedTypeBreakdown
{
	/// <summary>The feed type as stored, e.g. <c>SessionSeries</c>. <c>unknown</c> where it is <c>NULL</c> or blank.</summary>
	public required string FeedType { get; init; }

	/// <summary>Feeds of this type, with or without a figure.</summary>
	public required int TotalFeeds { get; init; }

	/// <summary>Feeds of this type carrying a figure.</summary>
	public required int FeedsReporting { get; init; }

	/// <summary>Unweighted mean over this type's reporting feeds, 0–100 to two decimal places; <c>null</c> when none reports.</summary>
	public required double? AverageCompleteness { get; init; }
}
