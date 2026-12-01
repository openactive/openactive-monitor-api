# OpenActive Monitor counting rules (brief for BigQuery analysis)

Use these rules when you query the OpenActive BigQuery dataset directly, so your figures match the
OpenActive Monitor API and its dashboards. Every rule below is taken from the API's own queries.

## Ground rules

- Dataset: `openactive-monitor.openactive_analytics` (location `europe-west2`). Read-only. Run a single
  `SELECT`/`WITH` statement, always with a `LIMIT`.
- `JSON` columns are BigQuery `JSON`. Read them with `JSON_VALUE`, and unnest arrays with
  `UNNEST(JSON_EXTRACT_ARRAY(col))` or `UNNEST(JSON_QUERY_ARRAY(col))`.
- `opportunities` is about 15 GB, with one row per item and current state only (no history, no
  `ingestion_date`). Never `SELECT *` from it. Select only the columns you need and aggregate in one pass.
- Tables are rebuilt overnight (the insight run finishes around 03:00 UTC). The public API caches
  responses for 4 hours and the admin API caches until 07:00 UTC. A figure taken just after a rebuild
  can briefly differ from what the dashboard shows.

## 1. "How many opportunities?" Use the summary table and the narrow count

**Headline opportunity counts come from `active_opportunities_summary.opportunity_count_narrow`.**
Do not use `opportunity_count`, `insight_run_summary`, or a raw count of `opportunities`.

| Source | Value on 2026-12-01 | Use it? |
|---|---:|---|
| `SUM(active_opportunities_summary.opportunity_count_narrow)` | 665,012 | **Yes. This is the API figure.** |
| `SUM(active_opportunities_summary.opportunity_count)` | 6,252,510 | No. It counts every Slot. |
| `insight_run_summary.total_num_future_opportunity_items_narrow` | 751,133 | No. Different pipeline and scope. |

Why "narrow":

- `active_opportunities_summary` is pre-aggregated, with one row per (district, publisher, provider,
  activity/facility group). The pipeline rebuilds it every night and limits it to **future**
  opportunities (start date on or after the build day).
- `opportunity_count_narrow` **excludes Slot rows**. In their place, each Slot's embedded (inline)
  `superEvent` facility is counted **once**, de-duplicated by the superEvent `@id` within the group. A
  bookable facility with 500 slots therefore counts as 1, not 500.
- On activity rows (`is_activity = TRUE`), `opportunity_count_narrow = opportunity_count`. Only facility
  rows differ.
- Don't rebuild the narrow count from `opportunities`. The Slot→facility de-duplication happens in the
  pipeline and is easy to get wrong. Sum the summary table instead.

### Headline figures (the API's `/summary`)

```sql
-- number_of_opportunities
SELECT SUM(opportunity_count_narrow) FROM `openactive-monitor.openactive_analytics.active_opportunities_summary` LIMIT 1;

-- number_of_facilities (facility uses, not facility types)
SELECT SUM(opportunity_count_narrow) FROM `openactive-monitor.openactive_analytics.active_opportunities_summary` WHERE is_activity = FALSE LIMIT 1;

-- number_of_publishers
SELECT COUNT(DISTINCT publisher) FROM `openactive-monitor.openactive_analytics.active_opportunities_summary` LIMIT 1;

-- number_of_activities: distinct raw activity labels (exact, case-sensitive strings)
SELECT COUNT(DISTINCT JSON_VALUE(a))
FROM `openactive-monitor.openactive_analytics.active_opportunities_summary` AS o, UNNEST(JSON_EXTRACT_ARRAY(o.activity_or_facility)) AS a
WHERE is_activity = TRUE AND JSON_VALUE(a) IS NOT NULL LIMIT 1;

-- number_of_facility_types: same as above, with is_activity = FALSE

-- number_of_activity_providers: distinct organisation names across all rows (activities and facilities)
SELECT COUNT(DISTINCT JSON_VALUE(f))
FROM `openactive-monitor.openactive_analytics.active_opportunities_summary` AS o, UNNEST(JSON_EXTRACT_ARRAY(o.organization_names)) AS f
WHERE JSON_VALUE(f) IS NOT NULL LIMIT 1;

-- date shown with the figures: the latest insight run
SELECT run_date FROM `openactive-monitor.openactive_analytics.insight_run_summary` ORDER BY run_date DESC LIMIT 1;
```

- The headline totals include rows with a NULL district. A breakdown by district therefore sums to
  slightly less than the headline.

## 2. Filters and breakdowns on the summary table

These rules apply to every breakdown the public API serves (`/opportunities`, `/publishers`,
`/activities`, `/areas`, `/nhs-trusts`).

- **Several values for one filter are OR'd. Different filters are AND'd.**
- **Location is a single clause.** `district_code IN (...) OR region_code IN (...) OR country_code IN (...)`,
  with ONS GSS codes, not names.
- `publisher` matches the `publisher` column exactly.
- **Activity filter: a row counts once if any of its labels matches.**
  `EXISTS (SELECT 1 FROM UNNEST(JSON_EXTRACT_ARRAY(activity_or_facility)) a WHERE JSON_VALUE(a) IN (...))`.
  Matching is exact and case-sensitive, against raw labels, and covers activity and facility rows alike.
  For "Yoga OR Pilates", sum `opportunity_count_narrow` over matching **rows**. Do not unnest and sum
  per label, because a row labelled both Yoga and Pilates would then count twice.
- **Per-label totals do double count.** If you unnest and group by label, a row with three labels adds
  its count to all three, so per-label figures add up to more than the headline. That is expected. Say
  so when you present them.
- Organisation: `EXISTS` over the `organization_names` JSON array, exact match.
- NHS trust: `nhstrust_code IN (...)`. The special value `all` means `nhstrust_code IS NOT NULL`.
- A count "per district / per publisher / per activity" is `SUM(opportunity_count_narrow)` grouped by
  that column. It is never `COUNT(*)`, because a summary row is a group, not an opportunity.

## 3. Raw `opportunities` table: what counts as a "future opportunity"

Use the raw table only for item-level questions that the summary table cannot answer, such as listing
records or checking a property. The API's definition of a listable future opportunity
(`/opportunity-records`) is:

```sql
WHERE startDate >= TIMESTAMP(CURRENT_DATE())         -- from midnight UTC today
  AND district_name IS NOT NULL AND district_name != ''
  AND publisher_name IS NOT NULL AND publisher_name != ''
  AND kind IS NOT NULL AND kind != 'Slot'
```

- Raw `opportunities` filters use different columns from the summary table. Use `publisher_name` (not
  `publisher`) and `organization_name` (a single string, not an array). The activity filter matches if a
  value is in **either** the `activity` JSON array or the `facility` JSON array.
- The API's organisation list (`/organizations`) uses the same date, district and publisher conditions
  but does **not** exclude Slots.
- Kind volumes (2026-11-23): Slot 7.9M, ScheduledSession 1.2M, Event 326k, SessionSeries 138k, NULL 60k,
  CourseInstance 29k, FacilityUse 11.5k, IndividualFacilityUse 3.9k. A raw `COUNT(*)` that includes
  Slots will dwarf every published figure.
- Many items carry no activity label of their own because they inherit it from a parent event. About a
  third of future activity opportunities have no label, so treat any label-based count as a lower bound.

## 4. Activity coverage (matching labels to the OpenActive activity list)

The admin activity-coverage endpoints read `active_opportunities_summary` with `is_activity = TRUE`,
`district_code IS NOT NULL` and `opportunity_count_narrow`. They then match each free-text label to a
concept in the [OpenActive activity list](https://openactive.io/activity-list/activity-list.jsonld).
That matching happens in application code, so SQL alone will not reproduce it exactly. To approximate
it:

1. **Normalise both sides.** Lowercase; strip accents, ™ and ®; read `&` as "and"; drop bracketed
   asides such as "(8-15yrs)"; turn punctuation into spaces.
2. **Score every concept and keep the best.** Score 1.0 for an exact match, or an exact match ignoring
   spaces. Score 0.9 when every word of the concept appears in the label, with the most words winning
   ("lane swimming" → Swimming). Otherwise use Dice similarity over letter pairs. Accept the best score
   if it is **≥ 0.85**.
3. These everyday words never match by the 0.9 rule: Pool, Air, Bounce, Burn, Freestyle, Racing,
   Commercial, Modern, Urban, House, Funk, Latin, Jazz, Tap, Swing, Extend, Nova, Fierce, Eton. They
   still match exactly.

Counting rules:

- **Map and top-activities: an opportunity counts once per matched concept.** A group labelled
  "Swimming" and "Lane Swimming" adds to Swimming once. A group labelled "Swimming" and "Aqua Fit" adds
  to both.
- **The coverage summary counts each opportunity once overall.** It reports
  `activity_opportunities` (all activity rows, labelled or not), `labelled_opportunities` (at least one
  label) and `linked_opportunities` (at least one label matched to a concept). Both percentages are of
  `activity_opportunities`.
- Unmatched free text (about 17% of labelled volume) and unlabelled rows are dropped. Labels do not
  roll up to broader concepts.

## 5. Admin monitors: figures from `opportunity_ingestion`

`opportunity_ingestion` has one row per (crawl run, feed). History starts on 2026-08-20. Six days are
missing (08-21, 09-02, 09-16, 09-20, 09-27, 09-28), 08-20 is duplicated, and 11-04 is a partial crawl.
**Collapse same-day runs before you count anything**, and the right way to collapse depends on the
column:

| Question | Collapse rule per (feed, day) |
|---|---|
| Did the feed publish? (stalls) | `SUM(updated) > 0`. A day with no row extends a silence; it is not a publishing day. |
| Did the feed fail? (errors) | **Success wins.** Any `COMPLETE` makes the day complete. The day failed only if it has `ERROR` and no `COMPLETE`. `WARNING` counts as success. |
| How much future supply? (decline) | `total_future_opportunities` is a **level, not a counter**: take the **last `COMPLETE` run** of the day and never sum runs. Read only `status = 'COMPLETE'` rows. |
| Which dataset does a feed belong to? | The `dataset_id` of the feed's **most recent** run. Some feeds moved hostname and appear under two dataset ids. |

Note that `opportunity_ingestion` calls the dataset `dataset_id`, while other tables call it
`dataset_url`.

Monitor definitions, at their defaults:

- **Single-feed stall.** The feed published at least once in the last 120 days and has now been silent
  for 5 or more consecutive days (7 or more counts as past threshold). Feeds in datasets where *every*
  feed is silent are excluded, because those are counted as a dataset stall instead.
- **Dataset stall.** Every feed of the dataset has been silent for 5 or more days, and the dataset
  published within 120 days. A dataset's silence lasts as long as its most recently active feed's.
- **Feed ingestion error.** The feed failed on the snapshot day and completed at least once in the
  previous 15 days. Failures with `error_code` 401 or 403 are excluded.
- **Dataset future decline.** **Slot feeds are excluded**, because a slot count reflects how far ahead
  bookings are open, not how much is on offer. A feed raises an incident when it has at least 3
  `COMPLETE` observations in the last 5 days and had at least 50 future items at the first of them. It
  must also have either fallen at every observation or dropped at least 10% between two consecutive
  observations, where "consecutive" means consecutive observations, not calendar days. It is reported
  only if it also lost at least 10% over the last 10 days, or if `SUM(updated) - SUM(actual_deletes)`
  over the 5 days is negative. A drop of 25% or more over the window counts as past threshold. Results
  are counted as datasets.
- **Snapshot date.** For every monitor this is `MAX(DATE(ingestion_date))` in `opportunity_ingestion`.
- **Admin `publishers_with_issues`.** `COUNT(DISTINCT dataset_id)` with `status = 'ERROR'` and
  `ingestion_date >= TIMESTAMP(CURRENT_DATE())`, which covers today's run only.
- **Admin `datasets`, `feeds` and `publishers_monitored`.** These come from the latest `feed_ingestion`
  row (`number_of_datasets`, `number_of_feeds`). One dataset counts as one publisher.

## 6. Orphaned children (from `opportunities`, no date filter)

A child is a `Slot` or `ScheduledSession`. It is an **orphan** when all three of these hold:

1. `has_superEvent` is a JSON **string** (`JSON_TYPE = 'string'`). Inline objects cannot dangle and are
   never checked.
2. That string matches no `data_id` in `opportunities` for the **same `dataset_url`**.
3. The child's own `location` is SQL NULL, JSON `null` or `{}`.

- `child_count` counts every child, `checked_count` counts the children that meet conditions 1 and 3,
  and `orphan_count` counts the orphans. `orphan_share` is `orphan_count / child_count`.
- A dataset is reported when it has at least 1000 orphans **and** an `orphan_share` of at least 0.1.
  Past threshold is 10,000 orphans or more.
- The admin headline is the **sum of orphans** across reported datasets, which is a count of items, not
  of datasets. When joining parents, use `SELECT DISTINCT dataset_url, data_id` to avoid fan-out.

## 7. Ecosystem growth (monthly, counts dataset URLs)

- Crawled: a dataset URL listed in `feed_ingestion.datasets` on **any** run in the month. Use the union
  of runs, never a single day.
- Added / removed: compared with the previous month's union. Both are NULL when the previous month has
  no data.
- Not ingested: crawled, but with no `opportunity_ingestion` rows in the month.
- With future: `MAX(IFNULL(total_future_opportunities, 0)) > 0` over the month. **Slot is included
  here**, unlike the decline monitor. Every kind and status counts.
- Stopped: ingested, and `SUM(updated) + SUM(deleted) = 0` over the month. "All runs failed" means every
  row's status is `ERROR`.
- Identities: `with_future + without_future + not_ingested = crawled`, and
  `stopped_all_runs_failed ≤ stopped ≤ crawled − not_ingested`.

## 8. Data quality (`feed_quality`, one row per feed, current state)

- Completeness columns are **percentages (0–100)**, not fractions. **NULL means not measured, not 0.**
- Averages are **unweighted means over the feeds that report a value**. Exclude NULLs from both the
  numerator and the denominator, and state how many feeds reported.
- The exception is `required_properties_completeness`, which is headlined **item-weighted**:
  `SUM(pct × items) / SUM(items)`, with
  `items = SAFE_CAST(JSON_VALUE(required_properties_breakdown, '$.items') AS INT64)` and only feeds with
  `items > 0` counted. The unweighted per-feed mean is reported alongside it.
- Feeds with errors are counted from `status = 'ERROR'`, not from the `errors` JSON column.
- Publisher comes from `feeds`, joined on `dataset_url`. First collapse `feeds` to one row per dataset
  (`MIN(publisher_name)`), or the join fans each dataset out by its feed count. Use the same collapse
  for `dataset_name` from `feed_quality` (`MIN(dataset_name)` per `dataset_url`).
- Group feed types after trimming, case-insensitively. Treat a NULL or blank type as `unknown`. Round
  percentages to 2 decimals as the last step.

## Before you report a number

1. Did you use `opportunity_count_narrow` from `active_opportunities_summary` for opportunity counts?
2. Did you sum a count column rather than `COUNT(*)` the summary rows?
3. If you broke figures down by label, did you say that the label totals overlap?
4. For ingestion history, did you collapse same-day runs with the right rule for the column?
5. Did you treat NULL as "not measured" rather than as zero?
