using System.Text.Json;
using System.Collections;
using Google.Cloud.BigQuery.V2;
using MonitorApi.Models;
using MonitorApi.Models.Admin;

namespace MonitorApi.Services.Admin;

/// <summary>SQL for the publisher notification list. Table names are passed in already fully qualified.</summary>
internal static class PublisherNotificationsQuery
{
    /// <summary>How many days of ingestion history a publisher's typical size is the median of.</summary>
    public const int ProfileWindowDays = 120;

    /// <summary>
    /// Every row, with the read-only publisher profile beside it (<see cref="ProfileCte"/>).
    /// </summary>
    public static string ListSql(string table, string ingestionTable, string feedsTable) =>
        $"""
        {ProfileCte(ingestionTable, feedsTable)}
        SELECT {RowColumns}
        FROM {table} n
        LEFT JOIN profile p USING (publisher_name)
        ORDER BY n.oldest_days_open DESC NULLS LAST, n.publisher_name
        """;

    /// <summary>One row by id with its publisher profile: what a write answers with.</summary>
    public static string GetRowByIdSql(string table, string ingestionTable, string feedsTable) =>
        $"""
        {ProfileCte(ingestionTable, feedsTable)}
        SELECT {RowColumns}
        FROM {table} n
        LEFT JOIN profile p USING (publisher_name)
        WHERE n.id = @id
        """;

    /// <summary>Values for <see cref="ListSql"/> and <see cref="GetRowByIdSql"/>'s profile window.</summary>
    public static BigQueryParameter ProfileWindowParameter(DateOnly today) =>
        new("window_start", BigQueryDbType.Date,
            today.AddDays(-ProfileWindowDays).ToDateTime(TimeOnly.MinValue));

    private const string RowColumns =
        """
        n.id, n.publisher_id, n.publisher_name, n.dataset_url, n.problem_count, n.monitors,
               n.oldest_days_open, n.status, n.stakeholder, n.contact, n.date_contacted,
               n.notes, n.problems, n.outcomes, n.created_at, n.updated_at,
               n.jira_key, n.acknowledged, n.response_status, n.fix_by, n.response_details,
               n.response_organisation, n.responded_at, n.response_answers,
               p.typical_opportunities, p.opportunity_share, p.provider
        """;

    /// <summary>
    /// A <c>profile</c> CTE with one row per publisher name: how big the publisher normally is and
    /// which platform hosts its catalogue. Read-only and computed on every read, so nothing is stored
    /// and a PATCH cannot erase it.
    /// </summary>
    /// <remarks>
    /// <c>typical_opportunities</c> is the median, over the days since <c>@window_start</c>, of the
    /// publisher's daily future-opportunity total. Every feed kind counts as reported, Slots included.
    /// The total is a level, so a feed's day is its last completed run's figure, never a sum of runs
    /// (as <see cref="FutureSupplyQuery.FutureSupplySql"/> reads it). The median rather than today's figure
    /// because the problems on this list (stalls, declines, failures) push today's figure down.
    /// A feed belongs to the dataset of its most recent run, and a dataset to
    /// <c>MIN(feeds.publisher_name)</c>, the same derivation as <see cref="DatasetMetadataQuery"/>, so
    /// the join on the row's <c>publisher_name</c> lines up. <c>opportunity_share</c> is the
    /// publisher's figure over the sum of every publisher's.
    /// </remarks>
    private static string ProfileCte(string ingestionTable, string feedsTable) =>
        $"""
        WITH daily AS (
          SELECT feed_id,
                 DATE(ingestion_date) AS day,
                 ARRAY_AGG(dataset_id ORDER BY ingestion_date DESC, dataset_id LIMIT 1)[OFFSET(0)] AS dataset_id,
                 ARRAY_AGG(total_future_opportunities
                           ORDER BY ingestion_date DESC, total_future_opportunities DESC
                           LIMIT 1)[OFFSET(0)] AS future_opportunities
          FROM {ingestionTable}
          WHERE DATE(ingestion_date) >= @window_start
                AND status = 'COMPLETE'
                AND feed_id IS NOT NULL
                AND dataset_id IS NOT NULL
                AND total_future_opportunities IS NOT NULL
          GROUP BY feed_id, day
        ),
        feed_dataset AS (
          SELECT feed_id, ARRAY_AGG(dataset_id ORDER BY day DESC LIMIT 1)[OFFSET(0)] AS dataset_url
          FROM daily
          GROUP BY feed_id
        ),
        dataset_publisher AS (
          SELECT dataset_url, MIN(publisher_name) AS publisher_name, MIN(NULLIF(provider, '')) AS provider
          FROM {feedsTable}
          WHERE dataset_url IS NOT NULL
          GROUP BY dataset_url
        ),
        publisher_day AS (
          SELECT dp.publisher_name, d.day, SUM(d.future_opportunities) AS future_opportunities
          FROM daily d
          JOIN feed_dataset fd USING (feed_id)
          JOIN dataset_publisher dp ON dp.dataset_url = fd.dataset_url
          GROUP BY dp.publisher_name, d.day
        ),
        publisher_median AS (
          SELECT DISTINCT publisher_name,
                 CAST(ROUND(PERCENTILE_CONT(future_opportunities, 0.5)
                            OVER (PARTITION BY publisher_name)) AS INT64) AS typical_opportunities
          FROM publisher_day
        ),
        publisher_size AS (
          SELECT publisher_name,
                 typical_opportunities,
                 SAFE_DIVIDE(typical_opportunities, SUM(typical_opportunities) OVER ()) AS opportunity_share
          FROM publisher_median
        ),
        publisher_provider AS (
          SELECT publisher_name, MIN(provider) AS provider
          FROM dataset_publisher
          WHERE publisher_name IS NOT NULL
          GROUP BY publisher_name
        ),
        profile AS (
          SELECT publisher_name, s.typical_opportunities, s.opportunity_share, pp.provider
          FROM publisher_provider pp
          FULL JOIN publisher_size s USING (publisher_name)
        )
        """;

    /// <summary>Fetch one row by id, without the profile: the cheap existence check before a write.</summary>
    public static string GetByIdSql(string table) =>
        $"""
        SELECT id, publisher_id, publisher_name, dataset_url, problem_count, monitors,
               oldest_days_open, status, stakeholder, contact, date_contacted,
               notes, problems, outcomes, created_at, updated_at
        FROM {table}
        WHERE id = @id
        """;

    /// <summary>Delete one row by id.</summary>
    public static string DeleteSql(string table) =>
        $"""
		DELETE FROM {table}
		WHERE id = @id
		""";

    /// <summary>Values for GetByIdSql / DeleteSql.</summary>
    public static BigQueryParameter IdParameter(string id) =>
        new("id", BigQueryDbType.String, id);

    /// <summary>
    /// Status counts, reply counts and alert totals: Slack thresholds on problems[], contact follow-up,
    /// and problems the daily job has marked <c>resolved_on</c> that the publisher has not been told
    /// about since.
    /// </summary>
    /// <remarks>
    /// Mirrors <c>alert_reasons</c> in the dashboard's <c>monitors/publisher_notifications.py</c>; change both together.
    /// A resolved problem never counts towards a threshold, because its days_open stopped the day it closed.
    ///
    /// The status counters cover every value the column currently holds, so they add up to
    /// <c>publishers</c>. <c>excluded</c> was previously uncounted, which left the buckets one short of
    /// the total.
    ///
    /// The reply counters are deliberately not scoped alike. <c>responded</c> counts every publisher who
    /// has ever answered, because it measures how well the emails land. <c>awaiting_response</c> and
    /// <c>need_help</c> count only rows a steward still has work on, because they are queues to act on.
    ///
    /// <c>alerts</c> raises a row for: never contacted; contacted and not followed up in 5 days,
    /// unless a <c>fixed</c> or <c>fixing</c> reply carries a <c>fix_by</c> that has not arrived;
    /// a problem past its threshold; a problem resolved since the publisher last heard from us; a
    /// reply asking for help, including one whose status the parser could not read; and a
    /// <c>fixing</c> reply whose promised date has gone by. A row trips once however many apply.
    ///
    /// The dashboard escalates a contacted row with no reply from "Follow up" to "No reply" after
    /// 10 days. That changes the wording it shows, not whether the row alerts, so this counter has
    /// no 10-day condition and needs none.
    /// </remarks>
    public static string SummarySql(string table) =>
       $"""
       SELECT COUNT(*) AS publishers,
              COUNTIF(status = 'open') AS open,
              COUNTIF(status = 'in_progress') AS in_progress,
              COUNTIF(status = 'resolved') AS resolved,
              COUNTIF(status = 'closed') AS closed,
              COUNTIF(status = 'excluded') AS excluded,
              COUNTIF(date_contacted IS NULL AND status IN ('open', 'in_progress')) AS never_contacted,
              COUNTIF(responded_at IS NOT NULL) AS responded,
              COUNTIF(
                date_contacted IS NOT NULL
                AND responded_at IS NULL
                AND status IN ('open', 'in_progress')
              ) AS awaiting_response,
              COUNTIF(
                response_status = 'need_help'
                AND status IN ('open', 'in_progress')
              ) AS need_help,
              COUNTIF(
                (
                  -- Never contacted is chased whatever the row says afterwards: the dashboard
                  -- returns this before it looks at any reply, so no promise holds it back.
                  status IN ('open', 'in_progress')
                  AND date_contacted IS NULL
                )
                OR (
                  -- Contacted and overdue a follow-up, unless a live promise holds the chase
                  -- back. A row with no reply escalates its wording at 10 days on the
                  -- dashboard but counts here either way, so only the suppression moves this
                  -- number.
                  --
                  -- IFNULL is load-bearing. Without it the comparison yields NULL for a row
                  -- with no reply, NOT NULL is NULL, and COUNTIF drops the row -- silently
                  -- unalerting every publisher who has not answered.
                  status IN ('open', 'in_progress')
                  AND date_contacted < DATE_SUB(CURRENT_DATE(), INTERVAL 5 DAY)
                  AND NOT IFNULL(
                    response_status IN ('fixed', 'fixing') AND fix_by >= CURRENT_DATE(),
                    FALSE
                  )
                )
                OR (
                  status IN ('open', 'in_progress')
                  AND EXISTS (
                    SELECT 1
                    FROM UNNEST(IF(problems IS NULL, [], JSON_QUERY_ARRAY(problems))) AS problem
                    WHERE JSON_VALUE(problem, '$.resolved_on') IS NULL
                      AND (
                        (
                          JSON_VALUE(problem, '$.monitor_id') = 'dataset_stall'
                          AND SAFE_CAST(JSON_VALUE(problem, '$.days_open') AS INT64) >= 5
                        )
                        OR (
                          JSON_VALUE(problem, '$.monitor_id') = 'single_feed_stall'
                          AND JSON_VALUE(problem, '$.feed_type') IN ('Slot', 'ScheduledSession')
                          AND SAFE_CAST(JSON_VALUE(problem, '$.days_open') AS INT64) >= 10
                        )
                        OR (
                          JSON_VALUE(problem, '$.monitor_id') = 'feed_ingestion_error'
                          AND SAFE_CAST(JSON_VALUE(problem, '$.days_open') AS INT64) >= 10
                        )
                      )
                  )
                )
                OR (
                  -- A problem resolved since the publisher last heard from us. On an In
                  -- progress row they have heard about it even with no date recorded; on a
                  -- Resolved row only if a contact date says so.
                  (
                    status = 'in_progress'
                    OR (status = 'resolved' AND date_contacted IS NOT NULL)
                  )
                  AND EXISTS (
                    SELECT 1
                    FROM UNNEST(IF(problems IS NULL, [], JSON_QUERY_ARRAY(problems))) AS problem
                    WHERE SAFE_CAST(JSON_VALUE(problem, '$.resolved_on') AS DATE) IS NOT NULL
                      AND (
                        date_contacted IS NULL
                        OR date_contacted < SAFE_CAST(JSON_VALUE(problem, '$.resolved_on') AS DATE)
                      )
                  )
                )
                OR (
                  -- The publisher asked for help: in the dropdown, or in words the form no
                  -- longer offers. The second case keys on the answer being present in
                  -- response_answers, not on a null response_status -- a null also covers a
                  -- publisher who left the dropdown blank, which needs nobody.
                  status IN ('open', 'in_progress')
                  AND (
                    response_status = 'need_help'
                    OR (
                      responded_at IS NOT NULL
                      AND JSON_VALUE(response_answers, '$."{JiraReplyParser.UnreadableStatusKey}"') IS NOT NULL
                    )
                  )
                )
                OR (
                  -- A promised fix date that has gone by. Only 'fixing' promises anything: a
                  -- 'fixed' row's date is when they say they fixed it, not a date to chase.
                  status IN ('open', 'in_progress')
                  AND response_status = 'fixing'
                  AND fix_by < CURRENT_DATE()
                )
              ) AS alerts
       FROM {table}
       """;

    /// <summary> Insert one notification row. Timestamps come from BigQuery. </summary>
    public static string InsertSql(string table) =>
       $"""
       INSERT INTO {table} (
         id, publisher_id, publisher_name, dataset_url, problem_count, monitors,
         oldest_days_open, status, stakeholder, contact, date_contacted,
         notes, problems, outcomes, created_at, updated_at
       ) VALUES (
         @id, @publisher_id, @publisher_name, @dataset_url, @problem_count, @monitors,
         @oldest_days_open, @status, @stakeholder, @contact, @date_contacted,
         @notes, PARSE_JSON(@problems), PARSE_JSON(@outcomes), CURRENT_TIMESTAMP(), CURRENT_TIMESTAMP()
       )
       """;

    /// <summary>Values for InsertSql's @parameters.</summary>
    public static BigQueryParameter[] InsertParameters(PublisherNotificationBody body) =>
        WriteParameters(body.Id, body);

    /// <summary>Update all writable columns on one row. Id comes from the URL; created_at is left alone.</summary>
    public static string UpdateSql(string table) =>
        $"""
		UPDATE {table}
		SET publisher_id = @publisher_id,
		    publisher_name = @publisher_name,
		    dataset_url = @dataset_url,
		    problem_count = @problem_count,
		    monitors = @monitors,
		    oldest_days_open = @oldest_days_open,
		    status = @status,
		    stakeholder = @stakeholder,
		    contact = @contact,
		    date_contacted = @date_contacted,
		    notes = @notes,
		    problems = PARSE_JSON(@problems),
		    outcomes = PARSE_JSON(@outcomes),
		    updated_at = CURRENT_TIMESTAMP()
		WHERE id = @id
		""";

    /// <summary>Values for UpdateSql's @parameters. <paramref name="id"/> is the route id.</summary>
    public static BigQueryParameter[] UpdateParameters(string id, PublisherNotificationBody body) =>
        WriteParameters(id, body);
    
    /// <summary>
    /// Write a publisher's reply onto their row. Names reply columns only, so a reply cannot
    /// overwrite a steward's work and a steward's PATCH cannot erase a reply — the same protection
    /// the computed profile columns get by never being stored at all.
    /// </summary>
    /// <remarks>
    /// Only the latest reply is kept. Jira holds the history and <c>jira_key</c> links back to it, so
    /// a publisher who replies twice simply corrects what the row says.
    /// </remarks>
    public static string UpdateReplySql(string table) =>
    $"""
    UPDATE {table}
    SET jira_key = @jira_key,
        acknowledged = @acknowledged,
        response_status = @response_status,
        fix_by = @fix_by,
        response_details = @response_details,
        response_organisation = @response_organisation,
        responded_at = @responded_at,
        response_answers = PARSE_JSON(@response_answers),
        updated_at = CURRENT_TIMESTAMP()
    WHERE id = @id
    """;

    /// <summary>Values for <see cref="UpdateReplySql"/>'s @parameters.</summary>
    /// <remarks>
    /// <c>response_answers</c> is sent as text and parsed by BigQuery, as <c>problems</c> is: the
    /// client has no JSON parameter type. No answers is the JSON literal <c>null</c>, not an empty
    /// object, so "they answered nothing extra" and "the column was never written" look the same.
    /// </remarks>
    public static BigQueryParameter[] ReplyParameters(PublisherReply reply) =>
    [
      new("id", BigQueryDbType.String, reply.Reference),
      new("jira_key", BigQueryDbType.String, reply.JiraKey),
      new("acknowledged", BigQueryDbType.Bool, reply.Acknowledged),
      new("response_status", BigQueryDbType.String, reply.ResponseStatus),
      new("fix_by", BigQueryDbType.Date, reply.FixBy?.ToDateTime(TimeOnly.MinValue)),
      new("response_details", BigQueryDbType.String, reply.ResponseDetails),
      new("response_organisation", BigQueryDbType.String, reply.ResponseOrganisation),
      new("responded_at", BigQueryDbType.Timestamp, reply.RespondedAt),
      new("response_answers", BigQueryDbType.String, reply.Answers.Count == 0 
          ? "null" : JsonSerializer.Serialize(reply.Answers)),
    ];

    private static BigQueryParameter[] WriteParameters(string id, PublisherNotificationBody body) =>
    [
        new("id", BigQueryDbType.String, id),
        new("publisher_id", BigQueryDbType.String, body.PublisherId),
        new("publisher_name", BigQueryDbType.String, body.PublisherName),
        new("dataset_url", BigQueryDbType.String, body.DatasetUrl),
        new("problem_count", BigQueryDbType.Int64, body.ProblemCount),
        new("monitors", BigQueryDbType.Array, body.Monitors.ToList()) { ArrayElementType = BigQueryDbType.String },
        new("oldest_days_open", BigQueryDbType.Int64, body.OldestDaysOpen),
        new("status", BigQueryDbType.String, body.Status),
        new("stakeholder", BigQueryDbType.String, body.Stakeholder),
        new("contact", BigQueryDbType.String, body.Contact),
        new("date_contacted", BigQueryDbType.Date, body.DateContacted?.ToDateTime(TimeOnly.MinValue)),
        new("notes", BigQueryDbType.String, body.Notes),
        new("problems", BigQueryDbType.String, body.Problems?.GetRawText() ?? "null"),
        new("outcomes", BigQueryDbType.String, body.Outcomes?.GetRawText() ?? "null"),
    ];

    /// <summary>
    /// Reads the single summary row. Missing row or NULL columns become zero.
    /// </summary>
    public static PublisherNotificationSummary ParseSummary(Dictionary<string, object>? row) =>
        new()
        {
            Publishers = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("publishers")) ?? 0),
            Open = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("open")) ?? 0),
            InProgress = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("in_progress")) ?? 0),
            Resolved = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("resolved")) ?? 0),
            Closed = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("closed")) ?? 0),
            Excluded = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("excluded")) ?? 0),
            NeverContacted = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("never_contacted")) ?? 0),
            Responded = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("responded")) ?? 0),
            AwaitingResponse = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("awaiting_response")) ?? 0),
            NeedHelp = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("need_help")) ?? 0),
            Alerts = (int)(BigQueryValueParser.AsLong(row?.GetValueOrDefault("alerts")) ?? 0),
        };

    /// <summary>
    /// Turns one BigQuery row dictionary into the wire model.
    /// <c>id</c> is required; every other column is nullable and may be absent when NULL.
    /// </summary>
    /// <param name="row">One row as the query returned it.</param>
    /// <param name="jiraBaseUrl">
    /// The Jira site, from <c>Jira:BaseUrl</c>, used to build <c>jira_url</c> from the stored key.
    /// </param>
    public static PublisherNotificationRow ParseRow(Dictionary<string, object> row, string jiraBaseUrl)
    {
        var jiraKey = row.GetValueOrDefault("jira_key") as string;

        return new PublisherNotificationRow
        {
            Id = (string)row["id"],
            PublisherId = row.GetValueOrDefault("publisher_id") as string,
            PublisherName = row.GetValueOrDefault("publisher_name") as string,
            DatasetUrl = row.GetValueOrDefault("dataset_url") as string,
            ProblemCount = BigQueryValueParser.AsLong(row.GetValueOrDefault("problem_count")),
            OldestDaysOpen = BigQueryValueParser.AsLong(row.GetValueOrDefault("oldest_days_open")),
            Status = row.GetValueOrDefault("status") as string,
            Stakeholder = row.GetValueOrDefault("stakeholder") as string,
            Contact = row.GetValueOrDefault("contact") as string,
            Notes = row.GetValueOrDefault("notes") as string,
            Monitors = ParseMonitors(row.GetValueOrDefault("monitors")),
            Problems = BigQueryValueParser.ParseJson(row.GetValueOrDefault("problems")),
            Outcomes = BigQueryValueParser.ParseJson(row.GetValueOrDefault("outcomes")),
            DateContacted = ParseDate(row.GetValueOrDefault("date_contacted")),
            CreatedAt = ParseTimestamp(row.GetValueOrDefault("created_at")),
            UpdatedAt = ParseTimestamp(row.GetValueOrDefault("updated_at")),
            JiraKey = jiraKey,
            JiraUrl = TicketUrl(jiraBaseUrl, jiraKey),
            Acknowledged = BigQueryValueParser.AsBool(row.GetValueOrDefault("acknowledged")),
            ResponseStatus = row.GetValueOrDefault("response_status") as string,
            FixBy = ParseDate(row.GetValueOrDefault("fix_by")),
            ResponseDetails = row.GetValueOrDefault("response_details") as string,
            ResponseOrganisation = row.GetValueOrDefault("response_organisation") as string,
            RespondedAt = ParseTimestamp(row.GetValueOrDefault("responded_at")),
            ResponseAnswers = BigQueryValueParser.ParseJson(row.GetValueOrDefault("response_answers")),
            TypicalOpportunities = BigQueryValueParser.AsLong(row.GetValueOrDefault("typical_opportunities")),
            OpportunityShare = BigQueryValueParser.AsDouble(row.GetValueOrDefault("opportunity_share")),
            Provider = row.GetValueOrDefault("provider") as string,
        };
    }

    /// <summary>
    /// Where to read a Jira ticket, or null when the publisher has not replied. Built on every read
    /// rather than stored, so moving to another Jira site is a setting and not a rewrite of the table.
    /// </summary>
    private static string? TicketUrl(string baseUrl, string? key) =>
        string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(baseUrl)
            ? null
            : $"{baseUrl.TrimEnd('/')}/browse/{Uri.EscapeDataString(key)}";

    /// <summary>
    /// BigQuery REPEATED STRING arrives as a sequence of strings.
    /// Missing or unexpected shapes become an empty list, never null.
    /// </summary>
    private static IReadOnlyList<string> ParseMonitors(object? cell)
    {
        if (cell is null)
            return [];

        if (cell is string single)
            return [single];

        if (cell is not IEnumerable items)
            return [];

        var monitors = new List<string>();
        foreach (var item in items)
        {
            if (item is string s && s.Length > 0)
                monitors.Add(s);
            else if (item?.ToString() is { Length: > 0 } text)
                monitors.Add(text);
        }
        return monitors;
    }

    private static DateOnly? ParseDate(object? value) => value switch
    {
        DateTime dateTime => DateOnly.FromDateTime(dateTime),
        DateOnly day => day,
        not null when value.ToString() is { Length: > 0 } text &&
            DateOnly.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static DateTime? ParseTimestamp(object? value) =>
    value is DateTime dt ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : null;
}