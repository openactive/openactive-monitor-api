using MonitorApi.Services.Admin;

namespace MonitorApi.Admin.Tests.Quality;

/// <summary>
/// Deterministic tests for the data quality summary arithmetic, run against hand-written assessments.
/// No BigQuery credentials and no fixture: every rule the endpoint relies on is pinned here, so the
/// live-data endpoint tests only check wiring and invariants.
/// </summary>
public class DataQualitySummariserTests
{
	private static FeedDataQuality Feed(
		string feedId,
		string? feedType = "SessionSeries",
		double? required = null,
		long? items = null,
		double? accessibility = null,
		string datasetUrl = "https://example.org/dataset") =>
		new(feedId, datasetUrl, feedType, required, items, accessibility);

	[Fact]
	public void EmptyInput_SummarisesToNullsAndEmptyBreakdowns()
	{
		var summary = DataQualitySummariser.Summarise([]);

		Assert.Null(summary.RequiredPropertiesCompleteness);
		Assert.Null(summary.RequiredPropertiesCompletenessPerFeed);
		Assert.Empty(summary.RequiredPropertiesCompletenessBreakdown);
		Assert.Null(summary.AccessibilitySupportCompleteness);
		Assert.Empty(summary.AccessibilitySupportCompletenessBreakdown);
	}

	#region Required properties

	[Fact]
	public void RequiredProperties_HeadlineIsItemWeighted()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 100, items: 1),
			Feed("b", required: 50, items: 3),
		]);

		Assert.Equal(62.5, summary.RequiredPropertiesCompleteness);
	}

	[Fact]
	public void RequiredProperties_PerFeedIsTheUnweightedMeanOverReportingFeeds()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 100, items: 1),
			Feed("b", required: 50, items: 999),
			Feed("c", required: 70, items: null),
			Feed("d", required: null, items: 10),
		]);

		Assert.Equal(73.33, summary.RequiredPropertiesCompletenessPerFeed);
	}

	[Fact]
	public void RequiredProperties_PerFeedIsAveragedLikeAccessibilitySupport()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 90, items: 1000, accessibility: 90),
			Feed("b", required: 10, items: 1, accessibility: 10),
		]);

		Assert.Equal(50, summary.RequiredPropertiesCompletenessPerFeed);
		Assert.Equal(summary.AccessibilitySupportCompleteness, summary.RequiredPropertiesCompletenessPerFeed);
		Assert.NotEqual(summary.RequiredPropertiesCompleteness, summary.RequiredPropertiesCompletenessPerFeed);
	}

	[Fact]
	public void RequiredProperties_BreakdownCarriesTheUnweightedMeanAndItems()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", "Slot", 100, 10),
			Feed("b", "Slot", 90, 30),
			Feed("c", "SessionSeries", 60, 2),
		]);

		var slot = Assert.Single(summary.RequiredPropertiesCompletenessBreakdown, b => b.FeedType == "Slot");
		Assert.Equal(2, slot.TotalFeeds);
		Assert.Equal(2, slot.FeedsReporting);
		Assert.Equal(95, slot.AverageCompleteness);
		Assert.Equal(92.5, slot.ItemWeightedCompleteness);
		Assert.Equal(40, slot.ItemsAssessed);

		var series = Assert.Single(summary.RequiredPropertiesCompletenessBreakdown, b => b.FeedType == "SessionSeries");
		Assert.Equal(60, series.AverageCompleteness);
		Assert.Equal(60, series.ItemWeightedCompleteness);
	}

	[Fact]
	public void RequiredProperties_UnmeasuredFeedsAreCountedButNeverAveragedAsZero()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 80, items: 10),
			Feed("b", required: null, items: null),
			Feed("c", required: null, items: 50),
		]);

		Assert.Equal(80, summary.RequiredPropertiesCompleteness);

		var only = Assert.Single(summary.RequiredPropertiesCompletenessBreakdown);
		Assert.Equal(3, only.TotalFeeds);
		Assert.Equal(1, only.FeedsReporting);
		Assert.Equal(80, only.AverageCompleteness);
		Assert.Equal(10, only.ItemsAssessed);
	}

	[Fact]
	public void RequiredProperties_FeedWithoutItemsCountsInTheMeanButNotTheWeightedFigure()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 40, items: null),
			Feed("b", required: 60, items: 0),
			Feed("c", required: 90, items: 5),
		]);

		Assert.Equal(90, summary.RequiredPropertiesCompleteness);

		var only = Assert.Single(summary.RequiredPropertiesCompletenessBreakdown);
		Assert.Equal(3, only.FeedsReporting);
		Assert.Equal(63.33, only.AverageCompleteness);
		Assert.Equal(5, only.ItemsAssessed);
	}

	[Fact]
	public void RequiredProperties_NoItemsAnywhereGivesANullHeadline()
	{
		var summary = DataQualitySummariser.Summarise([Feed("a", required: 70)]);

		Assert.Null(summary.RequiredPropertiesCompleteness);
		Assert.Equal(70, summary.RequiredPropertiesCompletenessPerFeed);
		Assert.Equal(70, Assert.Single(summary.RequiredPropertiesCompletenessBreakdown).AverageCompleteness);
	}

	#endregion

	#region Accessibility support

	[Fact]
	public void AccessibilitySupport_HeadlineIsTheUnweightedMeanOverReportingFeeds()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 100, items: 1000, accessibility: 0),
			Feed("b", required: 100, items: 1, accessibility: 30),
			Feed("c", accessibility: null),
		]);

		Assert.Equal(15, summary.AccessibilitySupportCompleteness);
	}

	[Fact]
	public void AccessibilitySupport_IsIndependentOfRequiredProperties()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: null, accessibility: 40),
		]);

		Assert.Null(summary.RequiredPropertiesCompleteness);
		Assert.Equal(40, summary.AccessibilitySupportCompleteness);
	}

	[Fact]
	public void AccessibilitySupport_ZeroIsAMeasurementAndNullIsNot()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", "Slot", accessibility: 0),
			Feed("b", "Slot", accessibility: null),
			Feed("c", "Event", accessibility: null),
		]);

		Assert.Equal(0, summary.AccessibilitySupportCompleteness);

		var slot = Assert.Single(summary.AccessibilitySupportCompletenessBreakdown, b => b.FeedType == "Slot");
		Assert.Equal(2, slot.TotalFeeds);
		Assert.Equal(1, slot.FeedsReporting);
		Assert.Equal(0, slot.AverageCompleteness);

		var evt = Assert.Single(summary.AccessibilitySupportCompletenessBreakdown, b => b.FeedType == "Event");
		Assert.Equal(0, evt.FeedsReporting);
		Assert.Null(evt.AverageCompleteness);
	}

	[Fact]
	public void AccessibilitySupport_NoReportingFeedGivesNullNotZero()
	{
		var summary = DataQualitySummariser.Summarise([Feed("a"), Feed("b")]);

		Assert.Null(summary.AccessibilitySupportCompleteness);
	}

	#endregion

	#region Shared rules

	[Fact]
	public void Percentages_AreRoundedToTwoDecimals()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", required: 100, items: 1, accessibility: 100),
			Feed("b", required: 100, items: 1, accessibility: 100),
			Feed("c", required: 0, items: 1, accessibility: 0),
		]);

		Assert.Equal(66.67, summary.RequiredPropertiesCompleteness);
		Assert.Equal(66.67, summary.AccessibilitySupportCompleteness);
	}

	[Fact]
	public void Breakdowns_LabelBlankAndNullTypesUnknownAndKeepTypesWithNoFigure()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", null, 100, 1, 20),
			Feed("b", "  ", 50, 1, 40),
			Feed("c", "FacilityUse"),
		]);

		var unknown = Assert.Single(summary.RequiredPropertiesCompletenessBreakdown, b => b.FeedType == FeedQualitySummariser.UnknownValue);
		Assert.Equal(2, unknown.TotalFeeds);
		Assert.Equal(75, unknown.AverageCompleteness);

		var facility = Assert.Single(summary.RequiredPropertiesCompletenessBreakdown, b => b.FeedType == "FacilityUse");
		Assert.Equal(0, facility.FeedsReporting);
		Assert.Null(facility.AverageCompleteness);
		Assert.Null(facility.ItemWeightedCompleteness);

		Assert.Equal(30, Assert.Single(summary.AccessibilitySupportCompletenessBreakdown, b => b.FeedType == FeedQualitySummariser.UnknownValue).AverageCompleteness);
		Assert.Null(Assert.Single(summary.AccessibilitySupportCompletenessBreakdown, b => b.FeedType == "FacilityUse").AverageCompleteness);
	}

	[Fact]
	public void Breakdowns_GroupFeedTypesCaseInsensitivelyAndTrimmed()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", "Slot", 100, 1, 0),
			Feed("b", " slot ", 100, 1, 0),
		]);

		Assert.Equal(2, Assert.Single(summary.RequiredPropertiesCompletenessBreakdown).TotalFeeds);
		Assert.Equal(2, Assert.Single(summary.AccessibilitySupportCompletenessBreakdown).TotalFeeds);
	}

	[Fact]
	public void Breakdowns_AreOrderedByFeedCountThenFeedTypeAndAgree()
	{
		var summary = DataQualitySummariser.Summarise(
		[
			Feed("a", "Slot"),
			Feed("b", "Event"),
			Feed("c", "SessionSeries"),
			Feed("d", "SessionSeries"),
		]);

		string[] expected = ["SessionSeries", "Event", "Slot"];
		Assert.Equal(expected, summary.RequiredPropertiesCompletenessBreakdown.Select(b => b.FeedType));
		Assert.Equal(expected, summary.AccessibilitySupportCompletenessBreakdown.Select(b => b.FeedType));
	}

	#endregion
}
