using Google.Cloud.BigQuery.V2;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MonitorApi.Services.Admin;

namespace MonitorApi.Admin.Tests.Notifications;

/// <summary>
/// Boundary tests for the <c>alerts</c> counter in <see cref="PublisherNotificationsQuery.SummarySql"/>.
/// </summary>
/// <remarks>
/// <c>SummarySql</c> takes a table expression rather than a table name, so these run it over an
/// inline row instead of the live table. That makes the boundaries assertable on an exact count,
/// which the real table could never give: its contents change daily, and this repository's rule is
/// never to assert on absolute counts of live data. Nothing is written and no table is read.
///
/// Every case sets one condition and silences the others. A reply rule is tested on a row contacted
/// yesterday, because a row contacted six days ago already alerts for want of a follow-up and would
/// hide whichever rule was under test.
/// </remarks>
public class PublisherNotificationAlertsTests(AdminApiFixture fixture) : IClassFixture<AdminApiFixture>
{
	private readonly AdminApiFixture _fixture = fixture;

	[Theory]
	// The contact chase, and the promise that holds it back.
	[InlineData("contacted 6 days ago, no reply", "open", 6, false, null, null, "null", 1)]
	[InlineData("contacted 4 days ago, no reply", "open", 4, false, null, null, "null", 0)]
	[InlineData("fixing, promised today", "open", 6, true, "fixing", 0, "null", 0)]
	[InlineData("fixing, promised in 3 days", "open", 6, true, "fixing", 3, "null", 0)]
	[InlineData("need help, date in 3 days", "open", 6, true, "need_help", 3, "null", 1)]
	// A promised date that has gone by.
	[InlineData("fixing, promised yesterday", "open", 1, true, "fixing", -1, "null", 1)]
	[InlineData("fixing, promised today", "open", 1, true, "fixing", 0, "null", 0)]
	[InlineData("fixed, dated yesterday", "open", 1, true, "fixed", -1, "null", 0)]
	// Asking for help, in the dropdown or in words it no longer offers.
	[InlineData("need help", "open", 1, true, "need_help", null, "null", 1)]
	[InlineData("status we could not read", "open", 1, true, null, null, """{"Response status":"Partly fixed"}""", 1)]
	[InlineData("a different question answered", "open", 1, true, "fixed", null, """{"Some other question":"yes"}""", 0)]
	// Only a row someone is working on.
	[InlineData("closed, long uncontacted", "closed", 60, false, null, null, "null", 0)]
	public async Task TheAlertsCounter(
		string because,
		string status,
		int? contactedDaysAgo,
		bool replied,
		string? responseStatus,
		int? fixByDaysFromToday,
		string answers,
		int expected)
	{
		var options = _fixture.Services.GetRequiredService<IOptions<BigQueryOptions>>().Value;
		using var client = await BigQueryClient.CreateAsync(options.ProjectId!, options.GoogleCredential);

		var results = await client.ExecuteQueryAsync(
			PublisherNotificationsQuery.SummarySql(Row(status, contactedDaysAgo, replied, responseStatus, fixByDaysFromToday, answers)),
			parameters: null);

		Assert.Equal(expected, (int)(long)results.Single()["alerts"]!);
	}

	/// <summary>One notification row as an inline table, carrying every column the summary reads.</summary>
	private static string Row(
		string status,
		int? contactedDaysAgo,
		bool replied,
		string? responseStatus,
		int? fixByDaysFromToday,
		string answers) =>
		$"""
		(SELECT '{status}' AS status,
		        {Days(contactedDaysAgo, ago: true)} AS date_contacted,
		        {(replied ? "CURRENT_TIMESTAMP()" : "CAST(NULL AS TIMESTAMP)")} AS responded_at,
		        {(responseStatus is null ? "CAST(NULL AS STRING)" : $"'{responseStatus}'")} AS response_status,
		        {Days(fixByDaysFromToday, ago: false)} AS fix_by,
		        PARSE_JSON('{answers}') AS response_answers,
		        PARSE_JSON('null') AS problems)
		""";

	/// <summary>A date that many days before today, or that many days after it; null stays null.</summary>
	private static string Days(int? days, bool ago) => days switch
	{
		null => "CAST(NULL AS DATE)",
		_ => ago
			? $"DATE_SUB(CURRENT_DATE(), INTERVAL {days} DAY)"
			: $"DATE_ADD(CURRENT_DATE(), INTERVAL {days} DAY)",
	};
}
