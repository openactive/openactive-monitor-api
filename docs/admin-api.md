# Admin API

The `/admin` endpoints feed the **admin dashboard**. They are a separate surface from the public
analytics endpoints documented in [development.md](development.md):

|                | Analytics platform            | Admin dashboard                     |
|----------------|-------------------------------|-------------------------------------|
| Routes         | `/summary`, `/opportunities`, …| `/admin/*`                          |
| Token          | `Api:AccessToken`             | `Api:AdminToken`                    |
| Controller     | `Controllers/ApiController.cs` | `Controllers/Admin/*`               |
| Response shape | bare arrays / objects         | `{ "data": [...], "meta": {...} }`  |
| Output cache   | 4 hours                       | until 07:00 UTC daily               |
| Tests          | `MonitorApi.Tests`            | `MonitorApi.Admin.Tests`            |

The two tokens are **not** interchangeable in either direction. If `Api:AdminToken` is not configured,
every admin endpoint refuses every request — it never falls back to the public token.

```text
http://localhost:5268/admin/summary?token=<AdminToken>
http://localhost:5268/admin/single-feed-stall-incidents?token=<AdminToken>
http://localhost:5268/admin/single-feed-stall-trend?token=<AdminToken>
http://localhost:5268/admin/dataset-stall-incidents?token=<AdminToken>
http://localhost:5268/admin/dataset-stall-trend?token=<AdminToken>
http://localhost:5268/admin/feed-ingestion-error-incidents?token=<AdminToken>
http://localhost:5268/admin/feed-ingestion-error-trend?token=<AdminToken>
http://localhost:5268/admin/dataset-orphaned-children-incidents?token=<AdminToken>
http://localhost:5268/admin/dataset-future-decline-incidents?token=<AdminToken>
http://localhost:5268/admin/dataset-future-decline-trend?token=<AdminToken>
http://localhost:5268/admin/feed-quality?token=<AdminToken>
http://localhost:5268/admin/feed-custom-properties?token=<AdminToken>
http://localhost:5268/admin/active-places-site-mappings?token=<AdminToken>
http://localhost:5268/admin/active-places-coverage?token=<AdminToken>
http://localhost:5268/admin/publisher-notifications?token=<AdminToken>
http://localhost:5268/admin/publisher-notifications/summary?token=<AdminToken>
http://localhost:5268/admin/ecosystem-growth-trend?token=<AdminToken>
```

## API reference

The admin endpoints have their own OpenAPI document and Scalar page, containing only `/admin` routes:

```text
http://localhost:5268/scalar/admin        # interactive reference
http://localhost:5268/openapi/admin.json  # raw OpenAPI document
```

`/scalar` serves both documents with a dropdown to switch between the analytics and admin APIs. Neither
reference is token-gated. A new admin controller appears here automatically by deriving from
`AdminControllerBase`, which carries the `[ApiExplorerSettings(GroupName = "admin")]` tag.

## Response envelope

Every admin endpoint returns the same envelope, so the dashboard can paginate any of them identically:

```json
{
  "data": [ ... ],
  "meta": {
    "snapshot_date": "2026-09-01",
    "generated_at": "2026-09-02T11:08:47Z",
    "page": 1,
    "page_size": 500,
    "total": 126
  }
}
```

- `snapshot_date` — the day the analysis ran against: the latest day present in the source table, not
  today. Data lags by up to a day, so these differ routinely. (`/admin/summary` is the exception: its
  snapshot is the day of `generated_at`, the latest `feed_ingestion` run.)
- `total` — rows across all pages, before paging.
- `page` is one-based; `page_size` defaults to 500 and is capped at 1000. Out-of-range values are
  clamped rather than rejected.

`/admin/summary` answers with a single object rather than a list, so its `data` is that object and its
paging fields are fixed at `page: 1, page_size: 1, total: 1`. The `meta` keys are the same either way.

[`/admin/feed-quality`](#get-adminfeed-quality) and
[`/admin/feed-custom-properties`](#get-adminfeed-custom-properties) carry a **third key**, `summary`,
with estate-wide figures next to the rows. `data` and `meta` are unchanged and paging works
identically; `summary` describes every row the filters matched rather than the page, so it does not
move as the pages are walked.

## Caching

Admin responses are held in the output cache until **07:00 UTC** (except publisher-notifications), then discarded, whatever time of day
they were stored. The monitors describe one ingestion day at a time and those numbers do not move again
until the overnight pipeline has landed, so a fixed sliding window would either serve yesterday's
figures past the refresh or re-scan the ingestion history for nothing.

Entries vary by the full query string, so changing any parameter (including the token) is a separate
entry. Only `200` responses are cached — a `403` from a bad token is not. **When checking a change by
hand, expect the previous body**: restart the app, or vary a parameter, to force a fresh query.
**Exception:** `/admin/publisher-notifications` (list, summary, create, update, delete, replies) is not
cached — stewards need writes to show up immediately.

## Endpoints

### `GET /admin/summary`

The dashboard's landing figures: the size of the monitored estate, how much of it is currently
unhealthy, and one line per monitor. Takes no parameters.

```json
{
  "data": {
    "publishers_monitored": 179,
    "publishers_with_issues": 0,
    "open_incidents": null,
    "past_threshold": null,
    "feeds": 463,
    "datasets": 179,
    "monitors": [
      {
        "monitor_id": "single_feed_stall",
        "count": 126,
        "past_threshold_count": 119,
        "sparkline": [126, 127, 125, 122, 123, 124, 126]
      },
      {
        "monitor_id": "dataset_stall",
        "count": 1,
        "past_threshold_count": 1,
        "sparkline": [1, 1, 1, 2, 2, 1, 1]
      },
      {
        "monitor_id": "feed_ingestion_error",
        "count": 6,
        "past_threshold_count": 1,
        "sparkline": [1, 2, 1, 1, 6, 1, 6]
      },
      {
        "monitor_id": "dataset_future_decline",
        "count": 7,
        "past_threshold_count": 2,
        "sparkline": [9, 11, 8, 10, 8, 9, 7]
      },
      {
        "monitor_id": "dataset_orphaned_children",
        "count": 582352,
        "past_threshold_count": 0,
        "sparkline": []
      }
    ],
    "publishers_with_issues_delta": 2,
    "open_incidents_delta": null,
    "past_threshold_delta": 2
  },
  "meta": {
    "snapshot_date": "2026-09-01",
    "generated_at": "2026-09-01T00:00:27Z",
    "page": 1,
    "page_size": 1,
    "total": 1
  }
}
```

Field notes:

- `publishers_monitored`, `datasets` and `feeds` come from the latest `feed_ingestion` row, which also
  supplies `meta.generated_at`; `meta.snapshot_date` is that timestamp's day. One dataset is one
  publisher, so `publishers_monitored` and `datasets` always agree.
- `publishers_with_issues` is the number of distinct datasets with at least one `ERROR` row in
  `opportunity_ingestion` dated **today** — failures in today's run, not a running total. Before the
  day's pipeline has run it is legitimately `0`.
- `monitors` carries one entry per monitor, evaluated at the latest day in `opportunity_ingestion` with
  that monitor's default thresholds. `count` therefore equals the `meta.total` of the monitor's own
  incidents endpoint called without arguments, and `sparkline` is the last seven `open_count` values
  from its trend endpoint, oldest first, so `sparkline[^1] == count`. It is shorter than seven entries
  only when less history exists, and is never padded.
  - `dataset_orphaned_children` is the exception to all of this. Its `count` is the **total number of
    orphaned children across the estate** — a count of broken items, not of datasets — so it does
    *not* equal its incidents endpoint's `meta.total`, which counts the datasets responsible. It sums
    only the datasets that clear that endpoint's default gates (`min_orphans` and `min_share`), so the
    two stay consistent: 764,132 orphans across 12 datasets on 2026-09-15. The
    headline is the size of the defect, because a single dataset routinely accounts for hundreds of
    thousands of orphans. It reads `opportunities`, which holds no history, so it has no trend
    endpoint, its `sparkline` is always **empty**, and its `past_threshold_count` is always `0` (that
    threshold applies to datasets, not to this total). Its day-on-day change is unknowable rather than
    zero, so it contributes nothing to the two `*_delta` figures below instead of dragging them
    towards zero.
  - That day is the *ingestion* table's latest day and can differ from `meta.snapshot_date`, which dates
    the coverage figures from `feed_ingestion`.
- `publishers_with_issues_delta` and `past_threshold_delta` are day-on-day changes in the monitors'
  `count` and `past_threshold_count`, summed across `monitors` — the latest day minus the previous one.
  Positive means the estate got worse. Both are `null` when no monitor has a previous day to compare
  against; a monitor that individually lacks one is skipped rather than counted as zero.
- `open_incidents`, `past_threshold` and `open_incidents_delta` are always `null`. Incidents are derived
  per request rather than tracked, so there is no cross-monitor total to report; read the per-monitor
  figures in `monitors` instead.

## Monitors

### Delisted datasets are ignored

System providers sometimes remove a dataset from their OpenActive catalogue. That is a business
decision, not a fault, so the single-feed stall, dataset stall, feed ingestion error and
dataset future-decline monitors (incidents, trends, and their `/admin/summary` tiles) leave out every
feed whose dataset the catalogues no longer list.

- **Listed** means the dataset URL appears in `feed_ingestion.datasets` in **any of the last 3
  discovery runs on or before the snapshot date**. Discovery runs are sometimes partial (on 2026-11-04
  32 datasets dropped out for a single run), and one short run must not hide real incidents. A
  genuinely delisted dataset therefore drops out of the monitors at most two days after delisting.
- A feed is judged by the dataset it is attributed to now (its most recent ingestion). A publisher
  that moved hostname keeps its feeds under the new, listed URL, along with their full history.
- The listing is taken as of the snapshot date and applied to the whole window, so a trend omits a
  delisted dataset on every day, and `as_of` from before the delisting still shows it.
- If `feed_ingestion` has no run on or before the snapshot date, nothing is filtered.

The orphaned-children monitor reads current state from `opportunities` and is not filtered.

### `GET /admin/single-feed-stall-incidents`

Feeds that were publishing recently but have gone quiet, ordered longest-running first.

A feed raises an incident when it published at least once within `lookback_days` **and** has since been
silent for `stall_days` or more consecutive days. A day counts as published when the feed's
`opportunity_ingestion` rows for that day report at least one `updated` item.

Two rules are worth knowing:

- **Days with no ingestion run extend a silence rather than break it.** The absence of a run is not
  evidence that the feed published, so a pipeline gap looks like silence.
- **Datasets whose feeds have *all* gone quiet are excluded.** That is a dataset-wide outage, reported
  by [`dataset-stall-incidents`](#get-admindataset-stall-incidents), not a set of independent
  single-feed stalls. A feed that has never published also
  counts as "not publishing" for this check, so a dead dataset containing one never-seen feed cannot
  leak through as single-feed stalls.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `lookback_days` | `120` | How recently a feed must have published to count as live rather than retired |
| `stall_days` | `5` | Consecutive silent days that open an incident |
| `past_threshold_days` | `7` | Consecutive silent days that set `past_threshold`; never treated as looser than `stall_days` |
| `as_of` | latest ingestion day | Evaluate as at this date (`yyyy-MM-dd`) instead of the snapshot date |

The `trend` column always covers the trailing ten days, independently of `lookback_days`.

```json
{
  "monitor_id": "single_feed_stall",
  "publisher_id": "pub_actihire",
  "publisher_name": "Actihire",
  "feed_id": "actihire-bookteq-com-api-open-active-facility-uses",
  "feed_name": "facility-uses",
  "feed_type": "FacilityUse",
  "feed_url": "https://actihire.bookteq.com/api/open-active/facility-uses",
  "dataset_url": "https://actihire.bookteq.com/api/open-active",
  "dataset_name": "Actihire Facilities",
  "first_detected": "2026-08-20",
  "days_open": 12,
  "consecutive_days": 12,
  "past_threshold": true,
  "status": "open",
  "last_contacted": null,
  "trend": [0, 16, 0, 0, 0, 0, 0, 0, 0, 0],
  "detail": { "last_modified": "2026-08-20" },
  "quality_score": null
}
```

Field notes:

- `publisher_id` is a slug derived from `publisher_name` (`pub_<slug>`), not a stored identifier.
- `feed_name` is the last path segment of the feed URL.
- `dataset_url` is the dataset the feed belongs to, matching `feeds.dataset_url` and the identity of
  every dataset-level incident, so a feed incident can be lined up against them. `dataset_name` is the
  stored `feed_quality.dataset_name`, falling back to the host of the URL, so it is never empty.
- `first_detected` is the day the feed went quiet — its last publishing day — which is also
  `detail.last_modified`.
- `past_threshold` is `true` once `days_open` reaches `past_threshold_days`, which defaults to **7**.
  Every incident is open for at least `stall_days` (5), so the flag separates incidents in their first
  week of silence from those that have gone past it.
- `days_open` and `consecutive_days` always agree under the current model: an incident opens the day
  the feed goes quiet and closes when it publishes again. They would diverge only once incidents are
  tracked and resolved independently of the raw signal.
- `trend` is the feed's daily `updated` count from `opportunity_ingestion` over the trailing **ten
  days**, oldest first, ending on `snapshot_date`. It is always ten entries whatever the age of the
  incident, so entry *i* is the same day for every incident in the response and the column lines up as
  a sparkline. It is not filtered by whether the incident was open — the pre-stall activity is the
  point, so `[0, 16, 0, 0, 0, 0, 0, 0, 0, 0]` reads as "published 16 items nine days ago, nothing
  since".
  - `0` — the feed was polled that day and published nothing.
  - `null` — no ingestion row for that day at all, so nothing is known. Not the same as zero.
  - Multiple ingestion runs on one day are summed.
- `status` is always `open` and `last_contacted` always `null`. Outreach states such as
  `awaiting_reply` need an incident-tracking store, which does not exist yet.
- `quality_score` comes from `feed_quality.score` and is `null` for feeds that have not been assessed
  (most of them).

### `GET /admin/single-feed-stall-trend`

Open stall counts for each of the last `trend_days` days, oldest first. Each day is evaluated
independently against the same rules as the incidents endpoint, so a point shows what that endpoint
would have reported on that day — the final point always agrees with it. `past_threshold_count` is
always a subset of `open_count`.

Accepts `page`, `page_size`, `lookback_days`, `stall_days`, `past_threshold_days`, `as_of` as above,
plus:

| Parameter | Default | Meaning |
|---|---|---|
| `trend_days` | `30` | Days of history to return |

```json
{
  "data": [
    { "date": "2026-08-30", "open_count": 123, "past_threshold_count": 118 },
    { "date": "2026-08-31", "open_count": 124, "past_threshold_count": 117 },
    { "date": "2026-09-01", "open_count": 126, "past_threshold_count": 119 }
  ],
  "meta": { "snapshot_date": "2026-09-01", "generated_at": "2026-09-02T11:09:01Z", "page": 1, "page_size": 500, "total": 30 }
}
```

### `GET /admin/dataset-stall-incidents`

Datasets in which **every** feed has stopped publishing, ordered longest-running first. Nothing new or
updated is reaching consumers from that publisher at all, so all of their downstream data is frozen —
as opposed to one feed of an otherwise healthy dataset going quiet, which is the single-feed monitor's
job.

A dataset raises an incident when it published at least once within `lookback_days` **and** every one
of its feeds has since been silent for `stall_days` or more consecutive days. A dataset counts as
publishing on any day one of its feeds reported at least one `updated` item, so it goes quiet only when
its last remaining feed does, and it has been silent for as long as its most recently active feed has.

The rules worth knowing:

- **Days with no ingestion run extend a silence rather than break it**, exactly as for single feeds: the
  absence of a run is not evidence that anything published.
- **A dataset that never published inside the lookback window is not an incident.** There is nothing to
  say it ever worked. Nor is one silent for longer than `lookback_days` — that is retired, not stalled.
- **A feed that never published does not stop the dataset being reported.** It says nothing about when
  the dataset was last live, but it is still one of the feeds the incident accounts for and appears in
  `detail.feeds` with a `null` `last_published`.
- **This monitor and `single-feed-stall-incidents` partition the same signal.** That one excludes
  datasets whose feeds have all gone quiet, precisely so they are reported here once instead of as a
  handful of unrelated feed stalls. At the default thresholds no feed appears in both.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `lookback_days` | `120` | How recently the dataset must have published to count as live rather than retired |
| `stall_days` | `5` | Consecutive days with no feed publishing that open an incident |
| `past_threshold_days` | `7` | Consecutive silent days that set `past_threshold`; never treated as looser than `stall_days` |
| `as_of` | latest ingestion day | Evaluate as at this date (`yyyy-MM-dd`) instead of the snapshot date |

The defaults match the single-feed monitor's deliberately: the two only partition the silence cleanly
while they agree on what silence is. The `trend` column always covers the trailing ten days,
independently of `lookback_days`.

```json
{
  "monitor_id": "dataset_stall",
  "publisher_id": "pub_shirley-high-school",
  "publisher_name": "Shirley High School",
  "dataset_url": "https://shirleyhighschool.bookteq.com/api/open-active",
  "dataset_name": "Shirley High School Facilities",
  "feed_count": 2,
  "first_detected": "2026-09-01",
  "days_open": 9,
  "consecutive_days": 9,
  "past_threshold": true,
  "status": "open",
  "last_contacted": null,
  "trend": [404, null, 0, 0, 0, 0, 0, 0, 0, 0],
  "detail": {
    "last_modified": "2026-09-01",
    "feeds": [
      {
        "feed_id": "shirleyhighschool-bookteq-com-api-open-active-slots",
        "feed_name": "slots",
        "feed_type": "Slot",
        "feed_url": "https://shirleyhighschool.bookteq.com/api/open-active/slots",
        "last_published": "2026-09-01",
        "consecutive_days": 9
      },
      {
        "feed_id": "shirleyhighschool-bookteq-com-api-open-active-facility-uses",
        "feed_name": "facility-uses",
        "feed_type": "FacilityUse",
        "feed_url": "https://shirleyhighschool.bookteq.com/api/open-active/facility-uses",
        "last_published": null,
        "consecutive_days": null
      }
    ]
  }
}
```

Field notes:

- The incident's identity is `dataset_url`, matching `feeds.dataset_url`. `dataset_name` is the stored
  `feed_quality.dataset_name`, falling back to the host of the URL, so it is never empty.
- `first_detected` is the day the dataset went quiet — the last day *any* of its feeds published — which
  is also `detail.last_modified` and the `last_published` of the first entry in `detail.feeds`.
- `days_open` and `consecutive_days` always agree, as on the single-feed monitor: the incident opens the
  day the dataset goes dark and closes as soon as any feed publishes again.
- `feed_count` is the feeds seen for the dataset in the ingestion history, all of them silent.
  `detail.feeds` lists them, most recently active first, so the first entry is the feed that went quiet
  last and dates the incident, and the rest show whether the dataset stopped all at once or wound down
  feed by feed. A feed's own `consecutive_days` is therefore never smaller than the incident's, and is
  `null` — with `last_published` — for a feed never seen to publish.
- `detail.feeds[].feed_type` and `detail.feeds[].feed_url` are the feed's stored `feeds.type` and
  `feeds.url`, or `null` when the feed has no `feeds` row.
- `trend` is the dataset's daily `updated` total from `opportunity_ingestion` over the trailing **ten
  days**, oldest first, ending on `snapshot_date` — every feed's counts added up. Always ten entries, so
  entry *i* is the same day for every incident in the response.
  - `0` — at least one feed was polled that day and the dataset published nothing.
  - `null` — no feed of the dataset had an ingestion row that day, so nothing is known. Not the same as
    zero.
- `status` is always `open` and `last_contacted` always `null`, as on every monitor.
- There is no `feed_id`, `feed_name`, `feed_type`, `feed_url` or `quality_score`: the incident is about
  a dataset, its feeds are in `detail.feeds`, and `feed_quality.score` is per-feed with no dataset-level
  equivalent. As on `dataset-orphaned-children-incidents`, these are absent rather than always-null.

### `GET /admin/dataset-stall-trend`

Open dataset-wide stall counts for each of the last `trend_days` days, oldest first. Each day is
evaluated independently against the same rules as the incidents endpoint, so a point shows what that
endpoint would have reported on that day — the final point always agrees with it.
`past_threshold_count` is always a subset of `open_count`. Counts are of **datasets**, so a publisher
with six dark feeds is one, not six.

Accepts `page`, `page_size`, `lookback_days`, `stall_days`, `past_threshold_days`, `as_of` as above,
plus:

| Parameter | Default | Meaning |
|---|---|---|
| `trend_days` | `30` | Days of history to return |

```json
{
  "data": [
    { "date": "2026-09-08", "open_count": 1, "past_threshold_count": 1 },
    { "date": "2026-09-09", "open_count": 1, "past_threshold_count": 1 },
    { "date": "2026-09-10", "open_count": 1, "past_threshold_count": 1 }
  ],
  "meta": { "snapshot_date": "2026-09-10", "generated_at": "2026-09-10T14:54:51Z", "page": 1, "page_size": 500, "total": 30 }
}
```

### `GET /admin/feed-ingestion-error-incidents`

Feeds whose ingestion is failing now but was completing recently, ordered longest-failing first.

A feed raises an incident when its ingestion **failed on the snapshot day** and it **completed at least
once in the `success_lookback_days` days before it**. A day counts as failed when the feed's
`opportunity_ingestion` rows for that day report `ERROR` and none of them report `COMPLETE`.

The rules worth knowing:

- **Success wins within a day.** A feed polled twice, once failing and once completing, counts as
  completed: it did deliver. `WARNING` is also a successful ingestion, not a failure.
- **Days with no ingestion run are not evidence of failure.** A pipeline gap cannot open an incident —
  that silence is the stall monitor's business — but it does count towards `days_open`, which measures
  days since the last *completed* ingestion.
- **Feeds that have not completed within `success_lookback_days` are left out** as permanently broken
  rather than newly failing. This is the bulk of the exclusion: on 2026-09-09, 32 feeds failed and only
  8 of them had completed inside the window.
- **Authorisation failures are left out.** A failure whose `error_code` is `401` or `403` is a
  credentials problem rather than a broken feed and gets its own monitor. There is no way to turn this
  off; the codes are fixed in `FeedIngestionErrorDetector.AuthErrorCodes`.
- **No dataset-wide exclusion**, unlike the stall monitor. A publisher whose whole estate fails on one
  day is exactly what this monitor should surface, and the shared `error_code` across its feeds is the
  evidence for it.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `success_lookback_days` | `15` | How recently the feed must have completed an ingestion for its current failure to count as a regression |
| `error_days` | `1` | Days of failure that open an incident; at the default a single failing day is enough |
| `past_threshold_days` | `3` | Days of failure that set `past_threshold`; never treated as looser than `error_days` |
| `as_of` | latest ingestion day | Evaluate as at this date (`yyyy-MM-dd`) instead of the snapshot date |

The `trend` column always covers the trailing ten days, independently of `success_lookback_days`.

```json
{
  "monitor_id": "feed_ingestion_error",
  "publisher_id": "pub_find-my-facility",
  "publisher_name": "Find My Facility",
  "feed_id": "api-findmyfacility-com-v1-openactive-sessionSeries",
  "feed_name": "sessionSeries",
  "feed_type": "SessionSeries",
  "feed_url": "https://api.findmyfacility.com/v1/openactive/sessionSeries",
  "dataset_url": "https://api.findmyfacility.com/v1/openactive",
  "dataset_name": "Find My Facility",
  "first_detected": "2026-09-02",
  "days_open": 8,
  "consecutive_days": 8,
  "past_threshold": true,
  "status": "open",
  "last_contacted": null,
  "trend": [0, 0, 0, 1, 1, 1, 1, 1, 1, 1],
  "detail": {
    "error_code": "500",
    "error_message": "HTTP 500 fetching https://api.findmyfacility.com/v1/openactive/sessionSeries?afterTimestamp=1786030803&afterId=247e3083-abaf-4275-9227-13d2e88eb2af",
    "last_completed": "2026-09-01"
  },
  "quality_score": null
}
```

The identifier, publisher, feed and dataset fields carry the same meaning as on a stall incident; the
rest:

- `first_detected` is the day after `detail.last_completed` — the first day the feed can be shown to
  have been failing.
- `days_open` and `consecutive_days` are both days since the last completed ingestion, so they always
  agree, and both are between `error_days` and `success_lookback_days` by construction.
- `past_threshold` is `true` once `days_open` reaches `past_threshold_days`, which defaults to **3**.
- `detail.error_code` is the failure's code on the snapshot day: an HTTP status (`500`, `404`) or a
  pipeline code (`BATCH_FAILED`, `CONNECTION_ERROR`, `MISSING_ITEMS`, `EMPTY_PAGE`).
  `detail.error_message` is that failure's message. Both are `null` for a failure recorded before the
  columns existed, and both always come from the same run.
- `trend` is one flag per day over the trailing **ten days**, oldest first, ending on `snapshot_date`.
  Always ten entries, so entry *i* is the same day for every incident in the response and the column
  lines up as a bar strip.
  - `1` — the feed's ingestion failed that day.
  - `0` — anything else: it completed, it warned, or there was no ingestion run at all. Unlike the stall
    monitor's `trend`, a missing day is not distinguished — the series answers "did this feed fail that
    day", and an absent run did not. In the example above, 2026-09-02 (the day missing from the table)
    reads `0` alongside the two completed days before it.
  - The last entry is always `1`: that is what opened the incident.
  - A `1` can appear before `first_detected` if the feed had an earlier failure spell inside the ten
    days; the column is not filtered to this incident.
- `status` is always `open` and `last_contacted` always `null`, as on every monitor.

### `GET /admin/feed-ingestion-error-trend`

Open ingestion error counts for each of the last `trend_days` days, oldest first. Each day is evaluated
independently against the same rules as the incidents endpoint, so a point shows what that endpoint
would have reported on that day — the final point always agrees with it. `past_threshold_count` is
always a subset of `open_count`.

Accepts `page`, `page_size`, `success_lookback_days`, `error_days`, `past_threshold_days`, `as_of` as
above, plus:

| Parameter | Default | Meaning |
|---|---|---|
| `trend_days` | `30` | Days of history to return |

```json
{
  "data": [
    { "date": "2026-09-07", "open_count": 6, "past_threshold_count": 1 },
    { "date": "2026-09-08", "open_count": 1, "past_threshold_count": 1 },
    { "date": "2026-09-09", "open_count": 6, "past_threshold_count": 1 }
  ],
  "meta": { "snapshot_date": "2026-09-09", "generated_at": "2026-09-09T09:03:48Z", "page": 1, "page_size": 500, "total": 30 }
}
```

Two things to expect in the series:

- **A step down on the first day carrying `error_code`.** The column was added recently, so on earlier
  days the `401`/`403` exclusion has nothing to match and those points count authorisation failures as
  ingestion errors.
- **A zero on days with no ingestion run**, such as 2026-09-02: no rows means no failures can be shown.
  The count recovers the next day, so the series is spiky rather than smooth.

### `GET /admin/dataset-orphaned-children-incidents`

Datasets publishing children that are unplaceable: their parent event is missing from the same dataset
*and* they carry no location of their own. Ordered worst first.

An OpenActive child names its parent through `has_superEvent`: a `Slot` names its `FacilityUse`, a
`ScheduledSession` names its `SessionSeries`. When that reference points at a `data_id` that is not in
`opportunities` for the same `dataset_url`, **and** the child's own `location` is `null` or `{}`, the
child is an **orphan** — bookable availability hanging off an event no consumer of the dataset can
resolve, with nothing on the item itself to fall back on. A dataset raises an incident when it has at
least `min_orphans` of them (**1000**) *and* they are at least `min_share` of everything it publishes
(**10%**). On 2026-09-15 that reports 12 datasets out of the 21 with any orphan at all, covering
764,132 of the estate's 767,209 — the nine it drops account for 3,077 between them.

The rules worth knowing:

- **One incident per dataset, not per feed.** The missing parent may be published by a different feed
  of the same dataset, so the check only means anything at dataset scope — and a publisher fixes it
  once. `detail.by_kind` splits every count between `Slot` and `ScheduledSession`.
- **`missing_parent_count` is the figure to act on, not `orphan_count`.** One absent parent can orphan
  thousands of children. On 2026-09-15 Loughborough University reported 432,830 orphaned Slots arising
  from just **59** missing `FacilityUse` records — fifty-nine things to fix, not four hundred thousand.
- **Only a scalar reference can dangle.** A child that inlines its `superEvent` as a JSON object
  carries its parent with it, so it counts in `child_count` but is never examined. This is most of what
  the check excludes, and it is concentrated in `ScheduledSession`: of the ~1.38M published, about 637k
  inline the parent and are never checked.
- **The child must also publish no location.** `location` has to be SQL `NULL`, a JSON `null`, or the
  empty object `{}`. A child carrying a real location can still be found, mapped and booked by a
  consumer who cannot resolve its parent, so it is counted in `child_count` but never in
  `checked_count` or `orphan_count`. The monitor therefore reports items a consumer genuinely cannot
  use rather than every dangling reference — on 2026-09-15 this took Loughborough University's checked
  Slots from 472,676 to 432,830 while removing only 184 orphans, so the two conditions overlap heavily
  but not entirely.
- **Both conditions narrow the numerator only.** `child_count` stays every `Slot` and
  `ScheduledSession` the dataset publishes, so `orphan_share` remains comparable across datasets.
- **Nothing is filtered by date.** Every child the table holds is counted, however long ago it was
  added: `opportunities` is current state, so anything in it is something a consumer can see today.
  Ageing either side out would report stable datasets as broken — a `FacilityUse` is ingested once and
  then sits unchanged while the publisher churns slots against it — and would quietly duplicate the
  stall monitor.
- **A parent published by somebody else still counts as missing.** The check is scoped to one
  `dataset_url`, because a consumer of this dataset cannot resolve anything outside it.
- **Two gates open an incident, and both must be met.** `min_orphans` alone lets a large publisher in
  on a rounding error of its catalogue; `min_share` alone lets a three-child dataset in on a full
  house. A dataset has to be broken in absolute terms *and* broken as a proportion of itself. Pass
  `min_orphans=1&min_share=0` to see everything with a single orphan, which is what this endpoint did
  before 2026-09-15.
- **`min_share` is measured against `child_count`**, the same denominator as `orphan_share`, not
  against `checked_count`. A dataset whose children mostly inline their parent therefore reads lower
  against the gate than its ratio over the examined set would suggest.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `min_orphans` | `1000` | Orphaned children that open an incident, counted across both kinds |
| `min_share` | `0.1` | Smallest `orphan_share` that opens an incident. `0` turns the gate off; values outside `0..1` are clamped, so `min_share=5` becomes 1 and leaves only wholly orphaned datasets |
| `past_threshold_orphans` | `10000` | Orphaned children that set `past_threshold`; never treated as looser than `min_orphans` |

There is **no date parameter at all** — no `as_of`, no lookback. `opportunities` is a current-state
mirror with no per-day snapshots, so a past date cannot be answered and accepting one would return
today's figures under yesterday's label; and since the whole table is current, there is nothing a
window would usefully exclude.

```json
{
  "monitor_id": "dataset_orphaned_children",
  "publisher_id": "pub_loughborough-university",
  "publisher_name": "Loughborough University",
  "dataset_url": "https://loughboroughuniversity-openactive.legendonlineservices.co.uk/OpenActive",
  "dataset_name": "Loughborough University Sessions and Facilities",
  "child_count": 478192,
  "checked_count": 432830,
  "orphan_count": 432830,
  "orphan_share": 0.9051385217653161,
  "missing_parent_count": 59,
  "past_threshold": true,
  "status": "open",
  "last_contacted": null,
  "detail": {
    "by_kind": [
      { "kind": "Slot", "child_count": 472676, "checked_count": 432830, "orphan_count": 432830, "missing_parent_count": 59 },
      { "kind": "ScheduledSession", "child_count": 5516, "checked_count": 0, "orphan_count": 0, "missing_parent_count": 0 }
    ],
    "missing_parents": [
      { "missing_id": "https://loughboroughuniversity-openactive.legendonlineservices.co.uk/api/facility-uses/664-1", "child_count": 10853 },
      { "missing_id": "https://loughboroughuniversity-openactive.legendonlineservices.co.uk/api/facility-uses/686-1", "child_count": 10853 }
    ]
  }
}
```

Field notes:

- `dataset_url` is the incident's identity; `dataset_name` is the display name from `feed_quality`,
  falling back to the URL's host so it is never empty. `publisher_id` is a slug derived from
  `publisher_name` (`pub_<slug>`), the same value the feed monitors use for the same publisher.
- `child_count` counts **every** child of the two kinds the dataset publishes, whatever its age;
  `checked_count` counts only those examined, meaning those that name their parent with a scalar
  reference *and* publish no location of their own. The gap between them is children that inline their
  `superEvent` plus children that carry a location. So
  `orphan_count <= checked_count <= child_count` always.
- `orphan_share` is `orphan_count / child_count`, so its numerator covers only the children that could
  be checked while its denominator covers all of them. Divide `orphan_count` by `checked_count`
  yourself for the ratio over exactly what was examined; the two diverge for a dataset whose children
  mostly inline their parent, which is common for `ScheduledSession`, or mostly publish a location.
- `past_threshold` is `true` once `orphan_count` reaches `past_threshold_orphans`, which defaults to
  **10,000**. On 2026-09-15 that split the 12 open incidents into 9 escalated and 3 not.
- `detail.by_kind` entries sum to the incident's own counts and are ordered worst kind first. A kind
  the dataset does not publish is absent rather than present with zeros.
- `detail.missing_parents` is a sample of at most **five** missing ids, most children first, merged
  across both kinds so it is the dataset's worst offenders rather than one kind's. Paste one into the
  publisher's feed to show them what is missing. `missing_parent_count` is the full count the sample is
  drawn from.
- `status` is always `open` and `last_contacted` always `null`, as on every monitor.

**Fields this monitor does not have**, and why — they are *absent*, not present and null:

- `feed_id`, `feed_name`, `feed_type`, `feed_url` — the entity is a dataset, not a feed.
- `first_detected`, `days_open`, `consecutive_days`, `trend` — `opportunities` carries no history, so
  none of them can be computed. These would be **added** if a snapshot source appeared; carrying them
  as always-null fields now would mean narrowing them later, which breaks any consumer that had handled
  the null.
- `quality_score` — `feed_quality.score` is per-feed and there is no dataset-level equivalent.

### `GET /admin/dataset-future-decline-incidents`

Datasets whose forward supply is draining, ordered by the largest loss first. The signal is
`total_future_opportunities` — how much a publisher still has on offer — so an incident here means
consumers are running out of things to book, whether or not anything looks broken. It is the gap the
other four monitors leave between them: these feeds are ingesting successfully every day and simply
have less to give each time.

A feed raises an incident when it completed at least three runs inside the last `window_days` days,
carried at least `min_future_opportunities` at the first of them, **and** then either fell at *every*
observation in the window, however gently, **or** lost at least `drop_percent` of its supply between two
consecutive observations. The two rules are independent and either is enough.

It is then **reported** only if it also clears a qualifying gate over the longer `qualify_window_days`
window: either it has lost at least `qualify_drop_percent` of its supply across that window, **or** its
`updated − actual_deletes` across the detection window is negative. Detection is deliberately sensitive
and finds plenty of wobble; the gate is what separates a slide worth an operator's morning from noise.
On 2026-09-15 it took the list from 11 datasets to 7.

The rules worth knowing:

- **Only `COMPLETE` ingestion runs are read.** A feed that failed or was not polled has no observation
  that day at all. That is what keeps a publisher's outage — already reported by the stall and
  ingestion-error monitors — from being turned into a second, duplicate incident with a bogus fall to
  zero.
- **Comparisons are between consecutive observations, not consecutive calendar days.** A missing day
  neither breaks a run of falls nor invents a drop across the gap it leaves.
- **The gate's two clauses catch different things.** A steep slide qualifies on the drop however
  healthily the feed publishes. A shallow one qualifies only if the feed is removing more than it adds,
  which is what tells erosion apart from a publisher whose catalogue is simply smaller this week. Only
  the second clause reads `updated` and `actual_deletes`; neither *raises* an incident, and the rules
  that do read supply alone.
- **The drop clause looks back further than detection does.** A slide that has been running for a
  fortnight reads as trivial through a five-day slot — `qualify_drop_percent` is measured over
  `qualify_window_days`, so the ten-day figure is the one that decides. The delta, by contrast, is
  summed over the five-day detection window only: deletions older than that do not resurrect a feed.
- **`qualify_window_days` is never treated as shorter than `window_days`**, so the days it judges are
  always a superset of the days the decline was found in.
- **`Slot` feeds are excluded entirely.** A slot count says how far ahead a publisher has opened
  bookings, not how much it has to offer, so it falls every time that rolling window shortens — a
  decline that means nothing. Session, session-series and facility-use feeds carry the real signal. The
  list lives on `DatasetSupplyController.IgnoredKinds` and is shared with the `/admin/summary` tile so
  the two cannot disagree.
- **The monotonic rule exists because a percentage threshold cannot see erosion.** A feed shedding two
  percent a day loses a tenth of its supply a week and never trips a single-step threshold; one that
  halves overnight and then holds never trips a cumulative one. `detail.reason` says which fired, and is
  `both` where the dataset's feeds between them did each.
- **The dataset is the incident and `detail.feeds` names the feeds responsible.** Its totals cover only
  those feeds, never the dataset's healthy ones, so `drop` and `drop_percent` always describe the same
  thing. A dataset's healthy feed is simply not in the list.
- **`past_threshold` follows the percentage, not the raw loss**, so a small publisher losing most of
  what it had escalates alongside a large one losing a quarter.
- **A dataset can appear here and on a stall monitor at once.** They answer different questions: a feed
  that is polled daily, publishes nothing new and watches its listings expire is both silent and
  draining. That is not double-reporting, it is two true statements, and the supply figure is the one
  that says how urgent it is.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `window_days` | `5` | Trailing days the decline is measured over |
| `drop_percent` | `10` | Percentage lost between two consecutive runs that raises an incident on its own |
| `qualify_window_days` | `10` | Longer window the decline must also show up over; never treated as shorter than `window_days` |
| `qualify_drop_percent` | `10` | Percentage that must have been lost across `qualify_window_days`, unless the feed's delta is negative |
| `past_threshold_drop_percent` | `25` | Net percentage lost across the window that sets `past_threshold`; never treated as looser than `drop_percent` |
| `min_future_opportunities` | `50` | Forward supply a feed must have had at the start of the window to be worth reporting |
| `as_of` | latest ingestion day | Evaluate as at this date (`yyyy-MM-dd`) instead of the snapshot date |

A feed needs three observations inside the window, or the whole window where that is shorter, and never
fewer than two — so `window_days=1` reports nothing rather than everything. The `trend` column always
covers the trailing ten days, independently of `window_days`.

```json
{
  "monitor_id": "dataset_future_decline",
  "publisher_id": "pub_better-better-admin",
  "publisher_name": "Better (better-admin)",
  "dataset_url": "https://better-admin.org.uk/api/openactive/better",
  "dataset_name": "Better Sessions and Facilities",
  "feed_count": 1,
  "first_detected": "2026-09-11",
  "days_open": 4,
  "consecutive_days": 4,
  "past_threshold": false,
  "status": "open",
  "last_contacted": null,
  "trend": [206069, 202140, 198974, 196018, 193009, 190167, 187137, 183814, 180114, 177186],
  "detail": {
    "reason": "monotonic_decline",
    "window_days": 5,
    "start_total": 190167,
    "current_total": 177186,
    "drop": 12981,
    "drop_percent": 6.83,
    "qualify_window_days": 10,
    "qualify_start_total": 206069,
    "qualify_drop_percent": 14.02,
    "feeds": [
      {
        "feed_id": "better-admin-org-uk-api-openactive-better-scheduled-sessions",
        "feed_name": "scheduled-sessions",
        "feed_type": "ScheduledSession",
        "reason": "monotonic_decline",
        "start_future": 190167,
        "current_future": 177186,
        "drop": 12981,
        "drop_percent": 6.83,
        "qualify_start_future": 206069,
        "qualify_drop_percent": 14.02,
        "consecutive_declining_days": 4,
        "largest_daily_drop_percent": 2.01,
        "updated_in_window": 332,
        "deletes_in_window": 16131,
        "delta_in_window": -15799
      }
    ]
  }
}
```

Field notes:

- The incident's identity is `dataset_url`, matching `feeds.dataset_url`. `dataset_name` is the stored
  `feed_quality.dataset_name`, falling back to the host of the URL, so it is never empty.
- `feed_count` is the number of **declining** feeds, not the dataset's feed count. It always equals
  `detail.feeds.length`.
- `first_detected` is the day the decline began: the start of the unbroken run of falls that ends the
  window, or — when the window does not end in a fall — the day the steepest drop fell from. It is
  always inside the window, so `days_open` never exceeds `window_days - 1`, and `consecutive_days`
  always equals it.
- `detail.start_total` and `detail.current_total` are the contributing feeds' supply at the first and
  last observation in the window; `drop` is the difference and `drop_percent` that difference over
  `start_total`, to two decimal places. A dataset's own feeds may each have fallen over different pairs
  of days, which is why the per-feed figures are given too.
- `detail.feeds[].feed_type` is the feed's stored `feeds.feed_type`, or `null` when the feed has no
  `feeds` row. It is never `Slot`: Slot feeds are excluded from this monitor.
- `detail.feeds[].largest_daily_drop_percent` is the steepest single step down in the window — the
  figure the `sharp_drop` rule tests. For a monotonic decline it is simply the worst of many small falls
  and may be well under `drop_percent`.
- `detail.feeds[].updated_in_window` and `deletes_in_window` are **context and never raise anything**.
  Read together they say what kind of decline it is: the sample above shows 15,368 deletions against
  309 updates, a feed removing far more than it adds. A fall with no deletions behind it is supply
  quietly expiring because nothing new is being scheduled.
- `trend` is the contributing feeds' daily `total_future_opportunities` over the trailing **ten days**,
  oldest first, ending on `snapshot_date`. Always ten entries, so entry *i* is the same day for every
  incident in the response, and it covers the healthy days before the decline began because the supply
  the dataset used to carry is the point of the column.
  - `null` — no contributing feed completed a run that day, so nothing is known. Not the same as zero.
- `status` is always `open` and `last_contacted` always `null`, as on every monitor.
- There is no `feed_id`, `feed_name`, `feed_type`, `feed_url` or `quality_score`: the incident is about
  a dataset, its feeds are in `detail.feeds`, and `feed_quality.score` is per-feed with no dataset-level
  equivalent. As on the two other dataset-scoped monitors, these are absent rather than always-null.

### `GET /admin/dataset-future-decline-trend`

Counts of datasets losing forward supply on each of the last `trend_days` days, oldest first. Each day
is evaluated independently against the same rules as the incidents endpoint, so a point shows what that
endpoint would have reported on that day — the final point always agrees with it.
`past_threshold_count` is always a subset of `open_count`. Counts are of **datasets**, so a publisher
with six draining feeds is one, not six.

Accepts `page`, `page_size`, `window_days`, `drop_percent`, `qualify_window_days`,
`qualify_drop_percent`, `past_threshold_drop_percent`, `min_future_opportunities`, `as_of` as above,
applies the same qualifying gate and excludes the same kinds, plus:

| Parameter | Default | Meaning |
|---|---|---|
| `trend_days` | `30` | Days of history to return |

```json
{
  "data": [
    { "date": "2026-09-12", "open_count": 18, "past_threshold_count": 4 },
    { "date": "2026-09-13", "open_count": 15, "past_threshold_count": 3 },
    { "date": "2026-09-14", "open_count": 10, "past_threshold_count": 0 }
  ],
  "meta": { "snapshot_date": "2026-09-14", "generated_at": "2026-09-14T15:22:37Z", "page": 1, "page_size": 500, "total": 30 }
}
```

Expect this series to move about far more than the stall ones. A stall persists until a feed publishes
again; a decline is a statement about a five-day window, so a dataset leaves the list as soon as one
good day pushes the fall out of it.

The **spine every monitor's incidents share**, and all the dashboard should rely on across them, is
`monitor_id`, `publisher_id`, `publisher_name`, `past_threshold`, `status` and `last_contacted`.
Everything else, including which entity the incident is about, is monitor-specific.

## Data quality

Not a monitor: these endpoints report how good the published data *is*, rather than detecting and
opening incidents against it. Nothing here has a `monitor_id`, a threshold, a trend endpoint or a tile
on `/admin/summary`.

### `GET /admin/feed-quality`

Every assessed feed in `feed_quality` with its quality assessment, best-scoring first, and a `summary`
of the whole set alongside them.

One row per feed. A dataset appears once per feed it publishes, so `dataset_url` and `dataset_name`
repeat down the page; `summary.total_datasets` is the distinct count.

The rules worth knowing:

- **The response has a third key.** `summary` sits next to `data` and `meta`. It describes every row
  the filters matched, **not** the page returned, so it can be read once and the rows paged beneath it.
  It is reduced from those same rows rather than from a second query, so the two cannot disagree.
- **Counts account for every feed.** A feed whose `status`, `grade`, `feed_type` or `feed_version` is
  missing is counted as `unknown` rather than dropped, so each breakdown's `feed_count` sums to
  `summary.total_feeds`. `status` and `grade` are matched case-insensitively.
- **Averages are unweighted means over the feeds that report the value.** A feed whose completeness is
  `null` is excluded from both the numerator and the denominator, and every mean carries the
  `feeds_reporting` it was taken over. Read that first — the denominators differ sharply between
  properties. A property no feed reports averages to `null`, never to `0`.
- **`null` is never zero.** Every field but `feed_id` and `dataset_url` is nullable because every
  column but those two is, and `null` always means the assessment did not report the value. A stored
  `0` is a real measurement.
- **The JSON columns are passed through exactly as stored.** `warnings`, `errors`,
  `missing_required_fields`, `activity_vocabulary_adherence` and`facility_vocabulary_adherence` 
  are the assessor's shape, not this API's. Nothing counts, parses or aggregates them, and no 
  summary figure is derived from them — `summary.feeds_with_errors` counts feeds whose `status` 
  is `ERROR`, which is not the same thing.
- **Filters combine as they do across the API.** Values within one parameter are OR'd, different
  parameters are AND'd. `publisher` is resolved through `feeds`, which is where publisher identity
  lives; `feed_quality` has no publisher column, and a feed whose dataset has no `feeds` row has no
  publisher and is therefore matched by no `publisher` value.

This is not history-derived, and three things follow. It takes no date parameter of any kind — no
`as_of`, no lookback — because `feed_quality` holds current state only. There is no sibling trend
endpoint. And the row carries no `monitor_id`, `first_detected`, `days_open`, `consecutive_days`,
`past_threshold` or `trend` — those fields are absent rather than null.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `dataset_url` | all | One or more dataset URLs, matched exactly. Repeated (`?dataset_url=a&dataset_url=b`) or comma-separated (`?dataset_url=a,b`) |
| `publisher` | all | One or more publisher names, matched exactly, resolved through `feeds`. Same two forms |

```json
{
  "data": [
    {
      "feed_id": "opendata-leisurecloud-live-api-feeds-ActiveLeeds-live-slots",
      "feed_url": "https://opendata.leisurecloud.live/api/feeds/ActiveLeeds-live-slots",
      "feed_type": "Slot",
      "feed_version": "V2.0",
      "is_regular": true,
      "dataset_url": "https://activeleeds-oa.leisurecloud.net/OpenActive/",
      "dataset_name": "Active Leeds Sessions and Facilities",
      "publisher_id": "pub_active-leeds",
      "publisher_name": "Active Leeds",
      "status": "OK",
      "grade": "Gold",
      "score": 100,
      "num_future_opportunity_items": 10493,
      "completeness": {
        "location": 100,
        "start_date": 100,
        "end_date": 100,
        "activities": 0,
        "facilities": 100,
        "age_range": 0,
        "level": 0,
        "accessibility_support": 0,
        "gender_restriction": 0
      },
      "warnings": [],
      "errors": [],
      "missing_required_fields": {},
      "activity_vocabulary_adherence": null,
      "facility_vocabulary_adherence": {
        "adherence_pct": 100.0, "items": 48, "valid_id": 48, "invalid_id": 0,
        "other_scheme": 0, "label_match_only": 0, "unrecognised": 0, "top_unmatched": []
      },
      "last_assessed": "2026-09-15T01:56:24.156787Z"
    },
    {
      "feed_id": "halo-openactive-legendonlineservices-co-uk-api-facility-uses-events",
      "feed_url": "https://halo-openactive.legendonlineservices.co.uk/api/facility-uses/events",
      "feed_type": "Slot",
      "feed_version": "V2.0",
      "is_regular": true,
      "dataset_url": "https://halo-openactive.legendonlineservices.co.uk/OpenActive",
      "dataset_name": "Halo Sessions and Facilities",
      "publisher_id": "pub_halo",
      "publisher_name": "Halo",
      "status": "ERROR",
      "grade": null,
      "score": 100,
      "num_future_opportunity_items": 63585,
      "completeness": {
        "location": 100,
        "start_date": 100,
        "end_date": 100,
        "activities": 100,
        "facilities": 0,
        "age_range": 0,
        "level": 0,
        "accessibility_support": 0,
        "gender_restriction": 0
      },
      "warnings": ["No future opportunities scheduled"],
      "errors": ["Data parsing error (invalid JSON or missing 'items')"],
      "missing_required_fields": { "FacilityUse": ["activity"] },
      "activity_vocabulary_adherence": null,
      "facility_vocabulary_adherence": {
        "adherence_pct": 91.3, "items": 23, "valid_id": 21, "invalid_id": 1,
        "other_scheme": 0, "label_match_only": 1, "unrecognised": 0, "top_unmatched": []
      },
      "last_assessed": "2026-09-15T01:56:24.156787Z"
    }
  ],
  "summary": {
    "total_feeds": 460,
    "total_datasets": 180,
    "total_publishers": 179,
    "regular_feeds": 455,
    "irregular_feeds": 5,
    "regularity_unknown": 0,
    "feeds_ok": 346,
    "feeds_with_warnings": 37,
    "feeds_with_errors": 77,
    "feeds_status_unknown": 0,
    "datasets_with_errors": 37,
    "feeds_with_future_data": 242,
    "datasets_with_future_data": 154,
    "total_future_opportunity_items": 5322705,
    "feeds_scored": 258,
    "average_score": 73.98,
    "median_score": 92.7,
    "min_score": 29.2,
    "max_score": 100,
    "score_buckets": [
      { "lower": 0,  "upper": 20,  "feed_count": 0 },
      { "lower": 20, "upper": 40,  "feed_count": 29 },
      { "lower": 40, "upper": 60,  "feed_count": 60 },
      { "lower": 60, "upper": 80,  "feed_count": 32 },
      { "lower": 80, "upper": 100, "feed_count": 137 }
    ],
    "completeness": {
      "location": { "average": 95.07, "feeds_reporting": 263 },
      "start_date": { "average": 90.07, "feeds_reporting": 263 },
      "end_date": { "average": 82.66, "feeds_reporting": 263 },
      "activities": { "average": 23.79, "feeds_reporting": 263 },
      "facilities": { "average": 69.89, "feeds_reporting": 263 },
      "age_range": { "average": 7.23, "feeds_reporting": 263 },
      "level": { "average": 5.43, "feeds_reporting": 263 },
      "accessibility_support": { "average": 1.01, "feeds_reporting": 263 },
      "gender_restriction": { "average": 12.81, "feeds_reporting": 263 }
    },
    "status_breakdown": [
      { "value": "OK", "feed_count": 346, "dataset_count": 158, "share": 0.752 },
      { "value": "ERROR", "feed_count": 77, "dataset_count": 37, "share": 0.167 },
      { "value": "WARNING", "feed_count": 37, "dataset_count": 25, "share": 0.08 }
    ],
    "grade_breakdown": [
      { "value": "unknown", "feed_count": 257, "dataset_count": 169, "share": 0.559 },
      { "value": "Gold", "feed_count": 149, "dataset_count": 124, "share": 0.324 },
      { "value": "Silver", "feed_count": 40, "dataset_count": 38, "share": 0.087 },
      { "value": "Bronze", "feed_count": 14, "dataset_count": 11, "share": 0.03 }
    ],
    "feed_type_breakdown": [
      { "value": "FacilityUse", "feed_count": 155, "dataset_count": 154, "share": 0.337 }
    ],
    "feed_version_breakdown": [
      { "value": "V2.0", "feed_count": 258, "dataset_count": 151, "share": 0.561 },
      { "value": "Unknown", "feed_count": 200, "dataset_count": 145, "share": 0.435 },
      { "value": "V0.x", "feed_count": 2, "dataset_count": 2, "share": 0.004 }
    ],
    "oldest_assessment": "2026-09-15T01:56:24.156787Z",
    "newest_assessment": "2026-09-15T01:56:24.156787Z"
  },
  "meta": {
    "snapshot_date": "2026-09-15",
    "generated_at": "2026-09-16T17:33:55Z",
    "page": 1,
    "page_size": 500,
    "total": 460
  }
}
```

Field notes on the rows:

- `publisher_id` is a slug derived from `publisher_name` (`pub_<slug>`), not a stored identifier, and is
  the same value the monitors report for that publisher. `publisher_name` is `""` when the dataset has
  no `feeds` row.
- `dataset_name` is the stored name, falling back to the host of `dataset_url` and then to the URL
  itself, so it is never empty. `feed_id` and `dataset_url` are the only fields that can never be null.
- `score` is a normalised 0–100 quality score over required/recommended/optional property presence.
  `grade` is the coarse banding the column documents as `None`, `Bronze`, `Silver` or `Gold`, though
  in practice an ungraded feed carries `null` rather than `"None"`. The two are independent: a feed can
  score 100 and carry no grade, as the second `data` row above does, and on 2026-09-15 most scored
  feeds were ungraded.
- `completeness` values are **percentages, 0–100**, not fractions. `0` means no item carries the
  property; `null` means the assessment did not measure it.
- `status` is the assessment outcome (`OK`, `WARNING`, `ERROR`), unrelated to the `status: "open"` that
  every monitor's incidents carry.
- `is_regular` is `null` when regularity was not determined — not the same as `false`.
- `last_assessed` is when *this feed* was assessed and may be older than `meta.snapshot_date`.
- Rows are ordered by `score` descending with unscored feeds last, then by `dataset_url` and `feed_id`.
  The last two are what make the order total, so paging cannot show one feed twice and another never.

Field notes on the summary:

- `total_publishers` counts distinct non-blank publisher names. Feeds whose dataset has no `feeds` row
  contribute to none of them, so it can sit below `total_datasets` for reasons other than one publisher
  owning several datasets.
- `feeds_with_errors` counts feeds whose **`status`** is `ERROR`; it is not a count of entries in the
  `errors` column. `datasets_with_errors` is the distinct datasets behind those feeds — the number of
  publishers worth contacting.
- `feeds_with_future_data` counts feeds reporting more than zero future items. A feed reporting no
  figure at all contributes to neither that count nor `total_future_opportunity_items`.
- `average_score` and the completeness averages are means over the feeds that carry the value, whose
  counts (`feeds_scored`, `feeds_reporting`) differ from `total_feeds` and from each other. Read
  `median_score` next to `average_score`: a handful of very poor feeds drag the mean but not the median.
- `score_buckets` is always five buckets of twenty in ascending order, so the histogram keeps its shape
  whatever the data. `lower` is inclusive and `upper` exclusive, except the top bucket which includes
  100. Counts sum to `feeds_scored`, so unscored feeds are in no bucket.
- Every breakdown is ordered by `feed_count` descending, then `value` ascending. `dataset_count` is the
  distinct datasets with at least one feed of that value, so those sum above `total_datasets` wherever a
  dataset's feeds differ. Values differing only in case are one group, labelled with whichever the
  ordering reaches first — which is why a stored `"Unknown"` feed version and a missing one are counted
  together.
- `oldest_assessment` and `newest_assessment` bracket the `last_assessed` timestamps. They are equal
  whenever the assessor last ran over the whole table at once, which is the normal case.

### `GET /admin/feed-custom-properties`

Schema drift: every assessed feed in `custom_properties` that publishes at least one property outside
the OpenActive vocabulary, most custom properties first, with the properties it uses and a `summary`
of the whole set alongside them.

One row per assessed feed, identified by **`(dataset_url, feed_id)`** — `feed_id` alone is not unique
in this table. A publisher serving the same feeds under two dataset URLs is assessed once per dataset
and appears twice (on 2026-09-29, Chelmsford City Sports' four feeds under both `leisurecloud.net` and
`gs-signature.cloud`, with different counts under each).

The rules worth knowing:

- **Only feeds with custom properties are returned.** A feed is a row when `num_custom_properties > 0`.
  Feeds with none, or with no count recorded, are left out of `data` and `meta.total` but still counted
  in `summary.feeds_assessed`, so `summary.feed_share` is the fraction of the estate drifting.
- **The response has a third key**, `summary`, exactly as on
  [`/admin/feed-quality`](#get-adminfeed-quality): it describes every row the filters matched, not the
  page, and is reduced from those same rows.
- **`custom_properties` has one entry per (property, entity type)**, most widely present first. A
  property used on both `SessionSeries` and `ScheduledSession` appears twice. `presence_pct` is the
  percentage (0–100) of the sampled instances of that type carrying it — drawn from `sampled_items`
  sampled opportunities, not the whole feed.
- **`namespace` is `null` for unprefixed keys and full URIs.** `beta:formattedDescription` is in
  `beta`; `bestRating` is in none.
- **Property keys are compared exactly.** They are JSON keys, so `beta:foo` and `beta:Foo` are two
  properties.
- **Filters combine as they do across the API.** Values within one parameter are OR'd, different
  parameters are AND'd. `publisher` matches the `publisher_name` stored with the assessment (unlike
  `/admin/feed-quality`, which resolves it through `feeds`).
- **Some source columns are deliberately not returned:** `vocab_source` and `last_assessed` at feed
  level, and `property_kind`, `occurrences` and `entity_instances` inside `custom_properties`. They are
  not read at all.

Not a monitor: `custom_properties` is a snapshot, so there is no `as_of`, no trend endpoint, no tile on
`/admin/summary`, and no incident fields on the row. `meta.snapshot_date` is `MAX(DATE(last_assessed))`
across the table, as on `/admin/feed-quality`.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `dataset_url` | all | One or more dataset URLs, matched exactly. Repeated (`?dataset_url=a&dataset_url=b`) or comma-separated (`?dataset_url=a,b`) |
| `publisher` | all | One or more publisher names, matched exactly against the assessment's `publisher_name`. Same two forms |

Arrays are truncated below; the response carries every entry.

```json
{
  "data": [
    {
      "feed_id": "api-letsride-co-uk-public-v1-rides",
      "feed_url": "http://api.letsride.co.uk/public/v1/rides",
      "feed_type": "",
      "is_regular": true,
      "dataset_url": "http://data.letsride.co.uk/",
      "dataset_name": "British Cycling Let's Ride Sessions",
      "publisher_id": "pub_british-cycling",
      "publisher_name": "British Cycling",
      "sampled_items": 500,
      "num_custom_properties": 18,
      "num_custom_property_usages": 18,
      "custom_properties": [
        { "property": "bestRating", "namespace": null, "entity_type": "AggregateRating", "presence_pct": 100 },
        { "property": "beta:attendeeCount", "namespace": "beta", "entity_type": "Event", "presence_pct": 100 },
        { "property": "beta:distance", "namespace": "beta", "entity_type": "Event", "presence_pct": 100 }
      ]
    }
  ],
  "summary": {
    "feeds_assessed": 397,
    "datasets_assessed": 159,
    "feeds_with_custom_properties": 161,
    "datasets_with_custom_properties": 62,
    "publishers_with_custom_properties": 61,
    "feed_share": 0.4055,
    "distinct_custom_properties": 57,
    "total_custom_property_usages": 463,
    "namespace_breakdown": [
      { "namespace": "beta", "property_count": 25, "feed_count": 160, "dataset_count": 62 },
      { "namespace": null, "property_count": 18, "feed_count": 29, "dataset_count": 26 },
      { "namespace": "britishcycling", "property_count": 6, "feed_count": 1, "dataset_count": 1 }
    ],
    "entity_type_breakdown": [
      { "entity_type": "Place", "property_count": 2, "feed_count": 58, "dataset_count": 28 },
      { "entity_type": "Organization", "property_count": 6, "feed_count": 57, "dataset_count": 28 }
    ],
    "property_breakdown": [
      {
        "property": "beta:formattedDescription",
        "namespace": "beta",
        "entity_types": ["Course", "CourseInstance", "Event", "EventSeries", "FacilityUse", "Organization", "Place", "SessionSeries"],
        "feed_count": 68,
        "dataset_count": 34
      },
      {
        "property": "beta:sportsActivityLocation",
        "namespace": "beta",
        "entity_types": ["Event", "ScheduledSession", "Slot"],
        "feed_count": 57,
        "dataset_count": 32
      }
    ]
  },
  "meta": {
    "snapshot_date": "2026-09-29",
    "generated_at": "2026-09-30T08:17:31Z",
    "page": 1,
    "page_size": 500,
    "total": 161
  }
}
```

Field notes:

- `publisher_id`, `dataset_name` and `publisher_name` follow the same derivations as
  `/admin/feed-quality`, but from the names stored in `custom_properties` itself.
- `feed_type` is passed through as stored; some feeds carry `""` rather than `null`.
- `num_custom_property_usages` is the number of `(entity type, property)` pairs — the length of
  `custom_properties` — and is at least `num_custom_properties`.
- Rows are ordered by `num_custom_properties` descending, then `dataset_url`, then `feed_id`, which is
  total. Within a row, `custom_properties` is ordered by `presence_pct` descending, then `property`,
  then `entity_type`.
- In the summary, every figure but `feeds_assessed` and `datasets_assessed` describes the returned
  rows only; `feeds_with_custom_properties` always equals `meta.total`. Feed counts in the breakdowns
  count `(dataset_url, feed_id)` pairs.
- `total_custom_property_usages` sums the rows' `num_custom_property_usages`.
- `namespace_breakdown` groups unprefixed keys and full URIs under `namespace: null`; its
  `property_count` values sum to `distinct_custom_properties`. `entity_type_breakdown` labels a missing
  type `unknown`. A property found on several types counts towards each, so those do not sum.
- `property_breakdown` lists every distinct property, most feeds first then alphabetically — the
  candidates for adoption into the vocabulary.
- Every breakdown is ordered by `feed_count` descending, then its value ascending (a `null` namespace
  after named ones on a tie).

## Active Places coverage

How much of Sport England's [Active Places](https://www.activeplacespower.com/) register of the built
sporting estate in England is visible in the OpenActive data — and, read the other way, how much of the
OpenActive data is not Active Places estate at all.

**These two endpoints are the one part of the API that does not read BigQuery.** The analysis needs the
Active Places export and an OS Code-Point Open lookup, neither of which is in the warehouse, so it runs
in the `openactive-monitor` jobs repository and publishes two files. These endpoints mirror those files
and recompute nothing:

| File | Endpoint |
|---|---|
| `site_oa_mapping.csv` | `GET /admin/active-places-site-mappings` |
| `active_places_coverage.json` | `GET /admin/active-places-coverage` |

They are configured in the `ActivePlaces` section of `appsettings.json`, which is where to point a
deployment at a fork, a branch or a pinned revision. Neither URL is a secret. The files are fetched over
HTTP and held in memory until the same 07:00 UTC refresh the responses expire on, so every request in a
day — and both endpoints — answer from one run of the analysis. When the files cannot be fetched or
read, both answer **`502`** with `{ "message": "The Active Places coverage report is currently
unavailable: …" }`; that failure is not cached, so the next request retries.

Neither is a monitor. There is no `as_of`, no threshold, no trend endpoint and no tile on
`/admin/summary` — the analysis publishes one run at a time and a past run cannot be fetched. Both take
`meta.snapshot_date` from the report's own `run_date`, which is why the mapping endpoint fetches the
coverage report too.

The background write-up, including how the match channels were calibrated, is
[`active_places_coverage.md`](https://github.com/openactive-contrib/openactive-monitor/blob/main/jobs/opportunity-insights/reports/active_places/active_places_coverage.md)
next to the two files.

### `GET /admin/active-places-site-mappings`

Every Active Places site the OpenActive data reaches, paired with the venue that reaches it — the
published CSV served as JSON. Ordered by site name, then nearest venue first within a site.

The rules worth knowing:

- **A row is a site/venue pair, not a site.** A site covered by three publishers appears three times,
  and a venue near two sites appears once per site. `meta.total` counts pairs; the distinct site count
  is `headline.sites_matched` on the coverage endpoint. Filter on `is_primary_for_venue` client-side
  for one row per venue, or on `is_mutual_best` for the most confident rows only.
- **Only matched sites are here.** The Active Places sites no OpenActive venue reaches — three quarters
  of the register — are not in the file at all. This is the covered estate, not the register. The
  OpenActive venues that match no site are not here either; they are summarised under `unmatched` on
  the coverage endpoint.
- **`match_method` is how strong the evidence is**, and the only sound way to filter out the weaker
  rows — reading `distance_metres` alone will not do it, because two of the channels deliberately reach
  beyond the 200m buffer:

  | `match_method` | What it asserts |
  |---|---|
  | `spatial_and_postcode` | Within 200m **and** sharing the postcode. The strongest evidence available |
  | `spatial` | Within 200m, on surveyed coordinates |
  | `spatial_centroid_only` | Within 200m, but the venue's coordinates are a postcode centroid and the postcodes disagree — the proximity is partly an artefact of where the centroid fell |
  | `postcode` | Postcodes match at 200–1000m. This is what recovers venues published at a postcode centroid |
  | `name` | Last resort: names agree at ≥ 0.8 within 500m, applied only where the other channels found nothing. `name_similarity` is set on these rows and null on every other |

- **The multi-valued columns are arrays.** `oa_location_names`, `oa_dataset_urls`,
  `oa_publisher_names`, `oa_postal_codes`, `oa_kinds` and `oa_location_json` are pipe-joined in the CSV
  and split here. Any of them can be empty — a venue is a *cluster* of published points, and not every
  point carries a name or a postcode. A name may contain newlines: some publishers put the whole
  address in the field.
- **`oa_location_json` is the key back to the data.** Each entry is one point's `location` JSON byte for
  byte as published, so `WHERE TO_JSON_STRING(location) = '<value>'` against `opportunities` returns
  that point's items. Nothing here re-serialises it.
- **Some columns of the CSV are not served**: `region_code`, `region_name`, `management_type_group`,
  `ap_facility_types`, `venue_id`, `oa_point_count`, `oa_dataset_count` and `is_primary_for_site`.
  Regional and management-group figures are on the coverage endpoint, and the facility type codes have
  no published lookup to resolve them against.
- **Nothing is recomputed.** Every value is as published, and a blank cell becomes `null` or an empty
  array — never a zero.
- **Filters combine as they do across the API.** Values within one parameter are OR'd, different
  parameters are AND'd. `publisher` matches when *any* of the row's publishers is any of the values.

The row carries no `monitor_id`, `first_detected`, `days_open`, `consecutive_days`, `past_threshold`,
`status` or `trend` — those fields are absent rather than null. It carries no `publisher_id` either:
publisher identity elsewhere on this surface is a slug over a `feeds` row, whereas the names here come
from the analysis job's own join and a row can hold several of them.

| Parameter | Default | Meaning |
|---|---|---|
| `page` | `1` | One-based page number |
| `page_size` | `500` | Rows per page, capped at 1000 |
| `site_id` | all | One or more Active Places site identifiers, matched exactly. Repeated (`?site_id=a&site_id=b`) or comma-separated (`?site_id=a,b`) |
| `local_authority_code` | all | One or more ONS local authority codes, e.g. `E07000223`, matched ignoring case. Same two forms |
| `publisher` | all | One or more publisher names, matched exactly against any of `oa_publisher_names`. Same two forms |
| `match_method` | all | One or more match channels, matched ignoring case. Same two forms |

```json
{
  "data": [
    {
      "site_id": "1042120",
      "site_name": "1610 ROBERT BLAKE AND ELMWOOD LEISURE",
      "postcode": "TA6 6AW",
      "local_authority_code": "E06000066",
      "local_authority_name": "Somerset",
      "ownership_type_group": "Education",
      "site_lat": 51.12057,
      "site_lng": -3.005673,
      "ap_facility_count": 6,
      "oa_location_names": ["Robert Blake Science College"],
      "oa_lat": 51.12039249506526,
      "oa_lng": -3.005744989225123,
      "oa_dataset_urls": [
        "http://data.letsride.co.uk/",
        "https://playwaze.com/opendata/openactive"
      ],
      "oa_publisher_names": ["British Cycling", "Playwaze"],
      "oa_postal_codes": ["TA6 6AW"],
      "oa_kinds": ["Event", "ScheduledSession", "SessionSeries"],
      "oa_opportunity_count": 122,
      "oa_location_json": [
        "{\"latitude\":51.120354,\"longitude\":-3.005741}",
        "{\"latitude\":51.120431,\"longitude\":-3.005749}"
      ],
      "distance_metres": 20.4,
      "match_method": "spatial_and_postcode",
      "name_similarity": null,
      "spatial_match": true,
      "postcode_match": true,
      "is_primary_for_venue": true,
      "is_mutual_best": true
    },
    {
      "site_id": "1008333",
      "site_name": "ABBEY MEADOWS OUTDOOR POOL",
      "postcode": "OX14 3JD",
      "local_authority_code": "E07000180",
      "local_authority_name": "Vale of White Horse",
      "ownership_type_group": "Local Authority",
      "site_lat": 51.66989,
      "site_lng": -1.276613,
      "ap_facility_count": 1,
      "oa_location_names": [
        "Abbey Close Car Park\nAbingdon\nOX14 3NJ",
        "Abbey Meadows\n1 Abbey Close\nAbingdon\nOX14 3NJ"
      ],
      "oa_lat": 51.6709389955123,
      "oa_lng": -1.2738249879552628,
      "oa_dataset_urls": ["https://data.bookwhen.com/"],
      "oa_publisher_names": ["Bookwhen"],
      "oa_postal_codes": [],
      "oa_kinds": ["SessionSeries"],
      "oa_opportunity_count": 2,
      "oa_location_json": ["{\"latitude\":51.670939,\"longitude\":-1.273825}"],
      "distance_metres": 225.4,
      "match_method": "name",
      "name_similarity": 0.8333333333333333,
      "spatial_match": false,
      "postcode_match": false,
      "is_primary_for_venue": true,
      "is_mutual_best": false
    }
  ],
  "meta": {
    "snapshot_date": "2026-09-17",
    "generated_at": "2026-09-17T15:20:46Z",
    "page": 1,
    "page_size": 500,
    "total": 10034
  }
}
```

### `GET /admin/active-places-coverage`

The analysis's summary report, passed through in `data` exactly as generated. Takes no parameters.

`headline.coverage_pct` is the figure to lead on. What the document carries:

| Section | What it holds |
|---|---|
| `headline` | Sites in scope, matched, missing, coverage %, and the same read from the OpenActive side |
| `source`, `parameters` | What was analysed, and the thresholds it was analysed with |
| `channels` | What each match channel contributed, with per-method pair/site/venue counts and median distances |
| `distance_sensitivity` | Coverage at 25m–1000m, with the buffer in use flagged |
| `coverage_by_region`, `coverage_by_local_authority`, `coverage_by_ownership`, `coverage_by_management`, `coverage_by_facility_type` | The same four counts cut five ways |
| `publishers` | Which publishers account for the coverage, by sites covered |
| `coordinate_provenance` | How many OpenActive points sit exactly on a postcode centroid, overall and per publisher |
| `unmatched` | The OpenActive side: venues matching no site, by district, by publisher, and the largest of them |
| `data_quality` | What was excluded from the OpenActive side and why, plus clustering diagnostics |

The rules worth knowing:

- **`data` is passed through unmodelled.** The report is generated by the analysis job and carries its
  own `schema_version`, so a section added upstream reaches the dashboard without a release here. Read
  it defensively and check `schema_version` rather than assuming a key exists. Its keys are already
  snake_case, like the rest of the API.
- **`meta.generated_at` is the analysis's, not this response's.** This is the one endpoint on the
  surface where those differ: it says when the report was computed. `meta.snapshot_date` is its
  `run_date`.
- **Read the headline as a lower bound.** Active Places records one point per *site* while OpenActive
  records the point a *session* happens at, and about 31% of OpenActive points are postcode centroids
  rather than surveyed coordinates. Both push genuine matches outside the 200m buffer — which is what
  `distance_sensitivity` is there to show.
- **A high "absent from Active Places" figure is not a data-quality problem.** Parks, halls, streets and
  outdoor meeting points host OpenActive opportunities and are outside the Active Places remit by
  construction.
- **England only**, because Active Places is an England-only register. `data_quality` accounts for every
  OpenActive point excluded on the way.
- **A site is counted once per facility type it offers**, so `coverage_by_facility_type` sums to more
  than the site total.

```json
{
  "data": {
    "schema_version": 1,
    "generated_at": "2026-09-17T13:07:34+00:00",
    "run_date": "2026-09-17",
    "source": {
      "opportunities_table": "openactive-monitor.openactive_analytics.opportunities",
      "active_places_data_version": "2026-09-17 03:30:29",
      "geography_scope": "England",
      "excluded_kinds": ["Slot"]
    },
    "parameters": {
      "buffer_metres": 200.0,
      "postcode_max_metres": 1000.0,
      "name_max_metres": 500.0,
      "name_threshold": 0.8,
      "venue_cluster_metres": 50.0
    },
    "headline": {
      "coverage_pct": 26.4,
      "sites_total": 27857,
      "sites_matched": 7351,
      "sites_missing": 20506,
      "local_authorities": 296,
      "venues_total": 16405,
      "venues_matched": 7840,
      "venues_unmatched": 8565,
      "venues_unmatched_pct": 52.2,
      "pairs": 10034
    },
    "channels": {
      "sites_by_proximity": 6762,
      "sites_added_by_postcode": 503,
      "sites_added_by_name": 86,
      "breakdown": [
        {
          "method": "spatial",
          "pairs": 5236,
          "sites": 4407,
          "venues": 4243,
          "median_distance_metres": 97.9
        }
      ]
    },
    "distance_sensitivity": [
      { "threshold_metres": 200, "sites_matched": 6762, "coverage_pct": 24.3, "is_configured_buffer": true }
    ],
    "coverage_by_region": [
      { "region_name": "South East", "sites_total": 5186, "sites_matched": 1263, "sites_missing": 3923, "coverage_pct": 24.4 }
    ],
    "publishers": [
      { "publisher": "British Cycling", "ap_sites_covered": 2631, "oa_venues": 2493, "local_authorities": 279 }
    ]
  },
  "meta": {
    "snapshot_date": "2026-09-17",
    "generated_at": "2026-09-17T13:07:34Z",
    "page": 1,
    "page_size": 1,
    "total": 1
  }
}
```

## Ecosystem growth

Not a monitor: a month-by-month view of how big the ecosystem is and how it is changing. How many
datasets are crawled, which came into and dropped out of the catalogues, which have nothing on offer,
and which stopped publishing. Nothing here has a `monitor_id` or a tile on `/admin/summary`.

One point per **calendar month** keeps the series small enough to chart years of it. Every figure
counts **datasets** (dataset URLs). Two tables feed it:

- **`feed_ingestion`** gives the crawl figures. Each daily run records the datasets the 6 catalogues
  listed (`datasets`), so a month's crawl list is every dataset listed on any run in it.
  `datasets_crawled` therefore agrees with `feed_ingestion.number_of_datasets`: 173 in November 2026.
- **`opportunity_ingestion`** gives the activity figures: what each dataset's feeds did, aggregated over
  all its feeds and every day of the month. A crawled dataset with no rows here is **not ingested**, and
  is left out of every activity figure except `datasets_not_ingested`.

| Figure | Source | A dataset counts when… |
|---|---|---|
| `datasets_crawled` | `feed_ingestion` | listed by a catalogue on at least one run in the month, whatever came of crawling it |
| `datasets_added` | `feed_ingestion` | listed this month, not listed the month before |
| `datasets_removed` | `feed_ingestion` | listed the month before, not listed this month |
| `datasets_not_ingested` | both | listed, but the pipeline ingested not one of its feeds all month |
| `datasets_with_future` / `datasets_without_future` | `opportunity_ingestion` | ingested, and some feed reported a non-zero `total_future_opportunities` on some day (or none did) |
| `datasets_stopped` | `opportunity_ingestion` | ingested, and `SUM(updated) + SUM(deleted)` across the month is zero |
| `datasets_stopped_all_runs_failed` | `opportunity_ingestion` | stopped, and every feed run ended in `ERROR` |

Things to know when reading the numbers:

- **`datasets_not_ingested` describes the pipeline, not the publisher.** Feeds are found by fetching the
  dataset page and reading the `distribution` in its JSON-LD. When that fails, or the feeds are claimed
  by another dataset, none of the dataset's feeds are ingested, even though its page may well show them
  in a browser. These datasets are counted as crawled (so never as removed), but in none of the future
  or stopped figures, because nothing was read to judge them by. In November 2026 there were six, for
  different reasons:
  - England Squash: the crawler gets a Cloudflare 403.
  - Strikers Indoor Football and Marston Moretaine: their bookteq dataset pages return 404, though
    the catalogue still lists them.
  - `openactive.goodgym.org`: its only feed is also published by `www.goodgym.org/api/openactive/`, and
    feed ids come from the feed URL, so it is ingested daily under that dataset instead.
  - `data.runtogether.co.uk`: a "Nothing to see here..." placeholder page.
  - Courtside Hubs: the page and feeds look healthy, but nothing has been ingested since 2026-08-20.
    That points to the pipeline itself.

  Counting from `opportunity_ingestion` alone would drop all of these out of the crawl list and report
  them as removed when they never left the catalogues.
- **The activity figures are `null` before 2026-08-20**, when `opportunity_ingestion` begins, because
  nothing says what those datasets published. `feed_ingestion` goes back to 2026-05-07, so the crawl
  figures (crawled, added, removed) do too. August 2026 is measured over its 11 days of feed data
  (`days_with_feed_data`), against 25 days of crawls (`days_with_data`).
- **The month in progress is included once it has at least 5 days of crawls**, as the last point with
  `in_progress: true`. Until then the series ends at the last complete month. An in-progress month
  covers only the days so far and changes daily. Its "stopped" and "without future" figures are
  measured over a shorter window than a complete month's, so treat them as provisional. The threshold
  counts days with data, not days elapsed, so missed pipeline days delay it.
- **A month's crawl list is the union of all its runs.** There are missing days and partial crawls
  (the 2026-11-04 run lists 141 datasets against the usual 173), and comparing single days would report
  a dataset as removed because one crawl missed it.
- `datasets_added` and `datasets_removed` are **`null`** when the month before has no data. With no
  baseline there is nothing to compare, and reporting all ~180 datasets as "added" in the first
  month would invent a burst of growth.
- **A hostname move counts as one removed and one added**, because that is what the catalogue shows.
  Chelmsford City Sports moving from `leisurecloud.net` to `gs-signature.cloud` (2026-08-23) is a removal
  in September. This differs on purpose from the feed-health monitors, which follow the feed ids across
  the move.
- **Every feed kind counts towards future items, `Slot` included.** The future-decline monitor
  excludes `Slot`, but many facility-booking datasets publish nothing else. Without them roughly 100
  datasets a month would read as having no future items.
- Identities hold: `datasets_with_future + datasets_without_future + datasets_not_ingested =
  datasets_crawled`; each month's `datasets_crawled` equals the previous month's, minus
  `datasets_removed`, plus `datasets_added`; and `datasets_stopped_all_runs_failed <= datasets_stopped <=
  datasets_crawled - datasets_not_ingested`.

### `GET /admin/ecosystem-growth-trend`

One point per calendar month, oldest first, ending with the month in progress when it has 5 days of
crawls. Months from before the crawl history begins are left out, so the series can be shorter than
`months`.

| Parameter | Default | Meaning |
|---|---|---|
| `page`, `page_size` | `1`, `500` | As every admin list |
| `months` | `12` | Months to return, counting the month in progress when it is included. Clamped to 1–60 |
| `as_of` | latest `opportunity_ingestion` day | Treat this day as the latest day of data. Its month is the month in progress, built from the days up to `as_of` only |

Beside every count except `datasets_crawled` and `datasets_with_future` there is a `_list` naming the
datasets behind it:

| List | Datasets |
|---|---|
| `datasets_added_list` | new to the catalogues this month |
| `datasets_removed_list` | listed last month, no longer listed by any catalogue |
| `datasets_without_future_list` | no future opportunities on any feed on any day |
| `datasets_stopped_list` | no updates or deletes all month |
| `datasets_stopped_all_runs_failed_list` | stopped, with every feed run ending in `ERROR` |
| `datasets_not_ingested_list` | listed, but not one of its feeds ingested all month |

Each entry carries `dataset_url`, `dataset_name`, `publisher_id` and `publisher_name`, and entries are
ordered by `dataset_name` then `dataset_url`. A list's length always equals its count, and a list is
`null` exactly when its count is `null`. `datasets_stopped_all_runs_failed_list` is a subset of
`datasets_stopped_list`, and `datasets_not_ingested_list` shares no dataset with either
`datasets_stopped_list` or `datasets_without_future_list`. The whole series, May to November 2026, is about 50 KB.

```json
{
  "data": [
    { "period_start": "2026-07-01", "period_end": "2026-07-31", "in_progress": false,
      "days_with_data": 31, "days_with_feed_data": 0,
      "datasets_crawled": 179,
      "datasets_added": 3, "datasets_added_list": [ … ],
      "datasets_removed": 5, "datasets_removed_list": [ … ],
      "datasets_with_future": null,
      "datasets_without_future": null, "datasets_without_future_list": null,
      "datasets_stopped": null, "datasets_stopped_list": null,
      "datasets_stopped_all_runs_failed": null, "datasets_stopped_all_runs_failed_list": null,
      "datasets_not_ingested": null, "datasets_not_ingested_list": null },
    { "period_start": "2026-11-01", "period_end": "2026-11-30", "in_progress": true,
      "days_with_data": 12, "days_with_feed_data": 12,
      "datasets_crawled": 173,
      "datasets_added": 0, "datasets_added_list": [],
      "datasets_removed": 1,
      "datasets_removed_list": [
        { "dataset_url": "https://leisuresk.leisurecloud.net/OpenActive/", "dataset_name": "…",
          "publisher_id": "pub_…", "publisher_name": "…" }
      ],
      "datasets_with_future": 149,
      "datasets_without_future": 18, "datasets_without_future_list": [ … ],
      "datasets_stopped": 14, "datasets_stopped_list": [ … ],
      "datasets_stopped_all_runs_failed": 8,
      "datasets_stopped_all_runs_failed_list": [
        { "dataset_url": "https://gll-openactive.legendonlineservices.co.uk/OpenActive", "dataset_name": " Sessions and Facilities",
          "publisher_id": "pub_gll", "publisher_name": "gll" },
        …
      ],
      "datasets_not_ingested": 6,
      "datasets_not_ingested_list": [
        { "dataset_url": "https://www.englandsquash.com/openactive", "dataset_name": "England Squash Sessions",
          "publisher_id": "pub_england-squash", "publisher_name": "England Squash" },
        …
      ] }
  ],
  "meta": { "snapshot_date": "2026-11-12", "generated_at": "2026-11-12T10:41:03Z", "page": 1, "page_size": 500, "total": 7 }
}
```

(Abridged: five of the seven months are omitted, and lists are cut short with `…`.)

`dataset_name` comes from `feed_quality` as stored, falling back to the URL's host when there is none.
Some stored names are malformed (the Legend datasets' names lack their publisher prefix), and a dataset
with no `feed_quality` row is named after its host. That applies to the old Chelmsford URL and to
datasets that have never been ingested.

## Publisher notifications

Steward work list of publishers that need contacting. Rows live in BigQuery
`publisher_notifications`. v1 uses dummy data; live monitor scanning comes later.
These routes are **not** output-cached.

Statuses: `open`, `in_progress`, `resolved`, `closed`, `excluded`. The API does not validate them.

Two columns hold JSON the stewards dashboard owns, passed through unvalidated:

- `problems`: the monitoring problems on the row, written by the dashboard's daily job.
- `outcomes`: what came of the outreach, written by a steward, one entry per problem keyed by
  `incident_key`, with a `resolution` and a list of `metrics` (`{metric, before, after, value}`,
  where `value` is the amount recovered, e.g. `orphan_items_recovered`). The metric names are the
  dashboard's catalogue, so a new one needs no API change. `null` when nothing has been recorded.

### `GET /admin/publisher-notifications`

Paged list of notification rows. Query params: `page`, `page_size` (same as other admin lists).

Each row also carries the publisher's reply, if they have sent one, and four **read-only** fields
computed when the row is read and never stored. POST and PATCH accept none of them, and every write's
response carries them too. Each is `null` when unknown.

| Field | Meaning |
|---|---|
| `typical_opportunities` | Median, over the last 120 days, of the publisher's daily future-opportunity total from `opportunity_ingestion`. Every feed kind counts as reported, Slots included, so a slot-booking publisher counts every slot. A feed's day is its last `COMPLETE` run (a level, never summed); a feed belongs to the dataset of its latest run, and a dataset to `MIN(feeds.publisher_name)`. The median rather than today's figure, because the problems on this list push today's figure down. |
| `opportunity_share` | `typical_opportunities` over the sum of every publisher's, from 0 to 1. |
| `provider` | `feeds.provider`: the host of the platform publishing the publisher's catalogue, e.g. `app.bookteq.com`, `opendata.leisurecloud.live`, `openactive.io`. |
| `jira_url` | Where to read the reply in full, built from `jira_key` and `Jira:BaseUrl`. Null until the publisher replies. |

The reply itself is stored, and written only by
[`POST /admin/publisher-notifications/replies`](#post-adminpublisher-notificationsreplies):

| Field | Meaning |
|---|---|
| `jira_key` | The ticket holding the reply, e.g. `OAT-3`. |
| `acknowledged` | They ticked "we've received this notification". |
| `response_status` | `fixed`, `fixing`, `need_help` or `not_an_issue`. |
| `fix_by` | When they fixed the problems, or plan to. |
| `response_details` | What they have done or plan to do, as plain text. |
| `response_organisation` | The organisation they typed on the form. Worth comparing against `publisher_name`: a mismatch usually means the notification reached someone at a different organisation. |
| `responded_at` | When the reply was submitted in Jira, UTC. |
| `response_answers` | Answers to any other form question, and any answer that no longer fits a column of its own, as `{ "label": "text" }`. Display only — nothing filters or counts on it. |

The figures add one scan of `opportunity_ingestion` (about 7 MB) to each list read.

### `GET /admin/publisher-notifications/summary`

Counts for the whole table: `publishers`, `open`, `in_progress`, `resolved`, `closed`, `excluded`,
`never_contacted`, `responded`, `awaiting_response`, `need_help`, `alerts`.

The five status counters cover every value the column holds, so they add up to `publishers`.

`resolved` is the status the stewards dashboard's daily job sets on a row whose problems have
all cleared by themselves; a steward reviews it and closes it.

`alerts` counts the rows that need attention, by the dashboard's rules. A row counts once,
however many of these apply:

| Raised when | Notes |
|---|---|
| Never contacted | An Open or In progress row with no `date_contacted`. Nothing holds this back: a row nobody has written to is chased whatever else it says. |
| No follow-up for more than 5 days | Held back while a `fixed` or `fixing` reply carries a `fix_by` that has not arrived — we are waiting by agreement, and chasing before the date is noise. A publisher who asked for help and happened to give a date has promised nothing, so that row is still chased. |
| A problem past its alert threshold | 5 days for `dataset_stall`, 10 for `feed_ingestion_error`, 10 for a `single_feed_stall` on a Slot or ScheduledSession feed. A resolved problem never counts, because its `days_open` stopped the day it closed. |
| A problem resolved since the publisher last heard from us | On an In progress row, or a Resolved row with a contact date. |
| The publisher asked for help | `response_status` is `need_help`, **or** they answered with a status the parser could not read. |
| A promised fix date has gone by | `response_status` is `fixing` and `fix_by` is before today. A `fixed` row's date is when they say they fixed it, not a date to chase. |

The second reply rule above is keyed on `response_answers` holding a `Response status` entry, not
on `response_status` being null — a null also covers a publisher who simply left the dropdown
blank, which needs nobody. Without it a renamed form option would drop that publisher out of every
queue: counted as responded, so not awaiting a reply, and not `need_help` either.

The dashboard escalates the wording on a contacted row with no reply from "Follow up" to "No reply"
after 10 days. That changes what a steward reads, not whether the row alerts, so this counter has no
10-day condition.

The three reply counters are deliberately not scoped alike. `responded` counts every publisher who
has ever answered, whatever state their row is in now, because it measures how well the emails land.
`awaiting_response` (contacted, no reply) and `need_help` (replied asking for help) count only
`open` and `in_progress` rows, because they are queues to act on and a closed row is nobody's queue.

### `POST /admin/publisher-notifications`

Create a row. Body fields match the list row (including `id`, `monitors`, optional `problems` and
`outcomes` JSON).
Returns `201` with the created row in `{ data, meta }`.

The caller supplies `id`, and it must be new: a row that already has it answers `409` and nothing is
written. The table has no primary key, so this check is what stops a retried POST inserting a second
row with the same id. It is a read followed by an insert, not a constraint, so two concurrent POSTs of
one id can still both land.

### `PATCH /admin/publisher-notifications/{id}`

Update writable fields on a row (publisher details, monitors, problems, outcomes, status, contact,
notes, etc.).
Id comes from the URL. `created_at` is not changed; `updated_at` is set by BigQuery.
**Every writable column is overwritten:** a field the body omits becomes `NULL` (`monitors` becomes
`[]`), so a caller changing one field must send the whole row back. Returns `404` if the id is missing.

### `DELETE /admin/publisher-notifications/{id}`

Remove a row. Returns `204` when deleted, `404` if the id is missing.

### `POST /admin/publisher-notifications/replies`

Where Jira posts a publisher's answer to a notification email. Called by a Jira Automation rule on
the reply form's request type, with the body set to **Issue data (Jira format)**. The dashboard never
calls it.

**It does not take the admin token.** Jira cannot hold one, and a token in a URL Jira posts to would
be written to Jira's own audit log and to every proxy log on the way. Instead it checks a shared
secret in the `X-Webhook-Secret` header against `Jira:WebhookSecret`. An unset secret refuses every
request, as an unset `AdminToken` closes the rest of the surface. The admin token opens neither the
header nor the query string.

The body is the Jira issue, either at the top level or wrapped in an `issue` key — both are read, so
the rule can be rebuilt either way without a release. Which Jira field carries which answer is
configuration, not code:

| Setting | Default | Holds |
|---|---|---|
| `Jira:ReferenceField` | `customfield_10550` | The `id` of the row being answered, pre-filled from the link in the email |
| `Jira:AcknowledgedField` | `customfield_10554` | The "we've received this notification" checkbox |
| `Jira:StatusField` | `customfield_10552` | Fixed / Fixing / Need help / Not an issue |
| `Jira:FixByField` | `customfield_10553` | When they fixed it, or plan to |
| `Jira:DetailsField` | `customfield_10555` | What they have done or plan to do (rich text) |
| `Jira:StatusValues` | the four labels above | Maps each form label to what `response_status` stores |
| `Jira:Questions` | empty | Any further question, as field id → label; answers land in `response_answers` |

The organisation comes from the ticket's `summary` and the time from its `updated`. The publisher's
email address stays in Jira and is deliberately not stored.

The write names reply columns only, so it cannot disturb a steward's work on the row, and a steward's
`PATCH` cannot erase a reply. Only the latest reply is kept — Jira holds the history, and `jira_key`
links back to it.

**The form can change without a release.** An answer the API can no longer use — a renamed dropdown
option, a date question turned into a dropdown — is kept as text in `response_answers` and its own
column left `null`, rather than failing the request. `Jira:Questions` is an allowlist rather than a
sweep of every field Jira sends, so a question somebody adds without thinking cannot put an email
address or a phone number into BigQuery by accident.

| Status | When |
|---|---|
| `204` | The reply was written. No body: Jira logs response bodies into the audit trail beside publishers' tickets, and the row carries the steward's contact address and private notes. |
| `400` | The body was not readable, or carried no reference. Logged with the field ids that were answered — never their values, because the body carries the publisher's own words. |
| `403` | The secret was missing, wrong, or not configured on this API. |
| `404` | No notification row has that reference. Not retried; the ticket stays in Jira for someone to handle by hand. |

## Activity coverage

Not a monitor: a coverage map. For each local authority district, it gives the number of **future**
opportunities offered for each activity in the
[OpenActive activity list](https://openactive.io/activity-list/activity-list.jsonld). Two companion
endpoints give national figures from the same data and matching: `summary` (headline statistics) and
`top-activities` (the national ranking). There is no `as_of`, no trend and no tile on
`/admin/summary`.

### `GET /admin/activity-coverage`

One row per (district, activity) with at least one future opportunity. Rows are ordered by
`activity`, then `opportunity_count` (largest first), then `district_code`.

| Parameter | Default | Meaning |
|---|---|---|
| `page`, `page_size` | `1`, `500` | Standard paging; `page_size` capped at `1000` |
| `activity` | — | Activities to return, each as the concept's label in any case (`swimming`) or its `@id`. Repeat or comma-separate; values are OR'd. A value that names no concept matches nothing. |
| `district`, `region`, `country` | — | ONS codes. Repeat or comma-separate. The three are OR'd together as one location filter. |
| `min_similarity` | `0.85` | Lowest label-match score accepted, `0`–`1` (clamped). `1` accepts exact matches only. |

```json
{
  "data": [
    {
      "district_code": "E08000003",
      "district_name": "Manchester",
      "region_code": "E12000002",
      "region_name": "North West",
      "country_code": "E92000001",
      "country_name": "England",
      "activity": "Swimming",
      "activity_id": "https://openactive.io/activity-list#2750229d-b725-4171-9276-376be913957c",
      "opportunity_count": 2350
    }
  ],
  "meta": { "snapshot_date": "2026-11-20", "generated_at": "2026-11-20T10:12:03Z", "page": 1, "page_size": 500, "total": 5114 }
}
```

**Source.** The endpoint reads `active_opportunities_summary`. The pipeline rebuilds this table every
night and limits it to future opportunities (start date on or after the build day). Its activity
counts match `opportunities` exactly for non-Slot, non-facility kinds with a district set. Only
activity rows are read (`is_activity = TRUE`), so facility bookings (Slot, FacilityUse) are excluded.
`meta.snapshot_date` is the latest `opportunity_ingestion` day, as on the monitors, because that run
rebuilt the summary.

**Matching labels to the activity list.** Publishers write activity labels as free text. Each label
is matched to one concept and reported under the concept's canonical `prefLabel` and `@id`, so
"Swimming", "Lane Swimming" and "public swimming" all land in one Swimming row.

1. **Normalise both sides.** Lowercase; strip accents, ™ and ®; read `&` as "and"; drop bracketed
   asides such as "(8-15yrs)"; turn punctuation into spaces.
2. **Score every concept and keep the best.**
   - **1.0** when they are equal, or equal ignoring spaces: "body pump" → Bodypump™, "zumba" →
     Zumba®, "crèche" → Creche.
   - **0.9** when every word of the concept appears in the label, in any order: "lane swimming" →
     Swimming, "squash booking" → Squash, "les mills sprint" → Sprint®. When several concepts qualify,
     the one with the most words wins: "pilates - reformer - beginner" → Reformer Pilates.
   - **Dice similarity** over letter pairs, for typos and reordered words: "mind, body and soul" →
     Body Mind and Soul.
3. **Accept the best concept if its score is at least `min_similarity`.**

A few single-word concepts that are also everyday words are **excluded from the 0.9 rule**: Pool,
Air, Bounce, Burn, Freestyle, Racing, Commercial, Modern, Urban, House, Funk, Latin, Jazz, Tap,
Swing, Extend, Nova, Fierce and Eton. So "learner pool" is not counted as the cue sport. A label
that *is* one of these words still matches it exactly.

**Why the default threshold is 0.85.** It was chosen against the live labels. Every candidate scoring
0.85 or more was correct, and the best-scoring wrong candidates sat just below it: "mind and body" →
Body Mind and Soul at 0.83, "swimming sessions" → *Swimming Lessons* and "dance fit" → *Popdance Fit*
at about 0.82. The last two still resolve correctly, to Swimming and Dance, through the 0.9 rule.
Against exact matching (`min_similarity=1`), the default added about 6% more opportunities on
2026-11-20, and Swimming gained the most.

Things to know when reading the numbers:

- **An opportunity counts once per activity.** A group labelled "Swimming" and "Lane Swimming" adds to
  Swimming once. One labelled "Swimming" and "Aqua Fit" adds to both, so the sum across activities is
  more than the number of distinct opportunities. Aggregation happens in C# rather than SQL for this
  reason: only after matching is it known that two labels are the same concept.
- **Free text that matches no concept is dropped.** "Gym Session", "Fitness Classes", "Health Suite",
  "Leisure Swim" and similar labels are about 17% of labelled volume. There is no rollup to `broader`
  concepts.
- **Opportunities with no activity label are not counted.** That is about a third of future activity
  opportunities on 2026-11-20. Sessions often inherit their activity from a parent event, and the
  pipeline resolves embedded parents and grandparents but not yet parents referenced by URL. Some rows
  ingested before the grandparent fix still lack labels too. Treat counts as a lower bound, and a low
  count as "little published data" rather than proof of little provision.
- **The label "pool" maps to Pool, the cue sport,** although in session data it usually means a
  swimming pool. That is the vocabulary's label, and an exact match.
- **Rows are sparse.** A district with no opportunities for an activity has no row. Fill the gaps
  against your own district list. `socio_data` holds all 361 UK districts with populations, if you
  want per-capita figures.

The activity list is fetched from `ActivityList:Url` (default the published JSON-LD) and held until
the next 07:00 UTC refresh, like the Active Places files. When it cannot be fetched or read, the
endpoint answers `502` with a `message`.

### `GET /admin/activity-coverage/summary`

National headline figures for the dashboard, as one object in the single-document envelope.

| Parameter | Default | Meaning |
|---|---|---|
| `min_similarity` | `0.85` | As above. Affects `linked_*` and `activities_offered` only. |

```json
{
  "data": {
    "activity_opportunities": 675217,
    "labelled_opportunities": 446696,
    "labelled_percentage": 66.2,
    "linked_opportunities": 365471,
    "linked_percentage": 54.1,
    "activities_offered": 285,
    "vocabulary_size": 768
  },
  "meta": { "snapshot_date": "2026-11-20", "generated_at": "2026-11-20T10:12:03Z", "page": 1, "page_size": 1, "total": 1 }
}
```

- **`activity_opportunities`**: every future activity opportunity in the summary, with or without a
  label. Facility bookings are excluded.
- **`labelled_*`**: opportunities publishing at least one activity label.
- **`linked_*`**: opportunities with at least one label matched to the activity list at
  `min_similarity`, by the rules above.
- **`activities_offered`**: distinct activity-list concepts with at least one future opportunity, out
  of `vocabulary_size`. It equals `meta.total` on `top-activities` at the same threshold.

Both percentages are of `activity_opportunities`, so `linked_percentage ≤ labelled_percentage`. They
are rounded to one decimal place, and `null` when there are no activity opportunities.

**Each opportunity counts once** here, however many activities it carries. The summary groups
opportunities by their label set, so "has a linked activity" is decided per group. The map and
`top-activities` count an opportunity under each of its activities, so their totals are larger than
`linked_opportunities`.

### `GET /admin/activity-coverage/top-activities`

Activity-list concepts ranked nationally by future opportunities, largest first, then by `activity`.
The default page size is 10, so a plain call returns the top 10. Later pages continue the ranking.

| Parameter | Default | Meaning |
|---|---|---|
| `page`, `page_size` | `1`, `10` | Standard paging; `page_size` capped at `1000` |
| `min_similarity` | `0.85` | As above. |

```json
{
  "data": [
    {
      "rank": 1,
      "activity": "Swimming",
      "activity_id": "https://openactive.io/activity-list#2750229d-b725-4171-9276-376be913957c",
      "opportunity_count": 146659,
      "district_count": 172
    }
  ],
  "meta": { "snapshot_date": "2026-11-20", "generated_at": "2026-11-20T10:12:03Z", "page": 1, "page_size": 10, "total": 285 }
}
```

- **`rank`** is the 1-based position in the whole ranking, not on the page. Equal counts take
  consecutive ranks, ordered by `activity`.
- **`opportunity_count`** follows the map's counting rule, so it equals the sum of the concept's
  `/admin/activity-coverage` rows. **`district_count`** equals how many rows it has there.
- Activities only. Facility bookings, unmatched free text and unlabelled opportunities are not
  ranked, as on the map.

## GitHub stewardship

How quickly stewards respond to the community on GitHub. Two tables: dataset addition requests on the
data catalog, and community issues on the OpenActive tooling repositories.

**These endpoints read the GitHub REST API, not BigQuery.** Everything is configured in the `GitHub`
section:

| Key | Where | Meaning |
|---|---|---|
| `CatalogRepository` | `appsettings.json` | Repository dataset addition requests are raised on. Default `openactive/data-catalogs` |
| `ToolingRepositories` | `appsettings.json` | Tooling repositories whose issues are tracked, each `owner/name` |
| `LookbackDays` | `appsettings.json` | How far back an item may have been opened. Default `365` |
| `TimeoutSeconds` | `appsettings.json` | Per-request timeout. Default `30` |
| `Stewards` | **secret** | `[{ "Login": "...", "Name": "..." }]`. Who counts as a steward, and the name shown for them |

The steward list is never committed. Supply it as follows:

- **Locally:** in the gitignored `appsettings.Development.json`.
- **On App Service:** as application settings `GitHub__Stewards__0__Login`, `GitHub__Stewards__0__Name`,
  `GitHub__Stewards__1__Login`, …. Use the indexed form: Linux setting names cannot
  hold the hyphens many logins contain.
- **In CI:** from the `GH_STEWARDS_JSON` repository secret.

Logins are matched ignoring case.

Rules shared by both endpoints:

- **Stewards and bots are not the community.** Items opened by a listed steward, or by an account
  GitHub marks as a bot, are left out.
- **One year back.** Only items opened in the last `LookbackDays` are listed.
- **Stewards are optional.** The list is empty by default and both endpoints still answer. Until it is
  filled in, every author counts as community, `first_contact_at` is always `null`, `stewards` is
  empty and assignees are shown by login.
- **Upstream failures.** When GitHub is unreachable or rate-limits the API, both answer **`502`**
  `{ "message": "GitHub is currently unavailable: …" }`.
- **Caching.** GitHub is read at most once a day. The answer is held until the 07:00 UTC refresh, like
  every admin response, and a failure is not cached.
- **Not monitors.** There is no `as_of`, no trend endpoint and no tile on `/admin/summary`.
  `meta.snapshot_date` is the UTC date GitHub was read.

### `GET /admin/catalog-requests`

Pull requests on the catalog repository, newest first, with a `summary` over every row the filter
matched.

| Param | Default | Meaning |
|---|---|---|
| `page`, `page_size` | `1`, `500` | As on every admin list |
| `status` | all | `open`, `closed`, `merged`. Repeated or comma-separated, ignoring case |

- **`status`** is `merged` when the PR was merged, `closed` when it was closed without merging, and
  `open` otherwise.
- **`first_contact_at`** is the earliest comment, review or inline review comment by a steward.
  Assigning a steward, requesting their review or closing without a word is not contact.
- **`completed_at`** is the merge time, or else the close time. It is `null` while open.
- **`stewards`** lists, by display name, the stewards who commented, reviewed, were assigned or were
  asked to review. Who pressed merge is not recorded.
- **`*_hours`** are measured from `created_at`, to one decimal place.
- **Summary medians** skip rows that have no value yet. `open + merged + closed = total`.

```json
{
  "data": [
    {
      "number": 56,
      "title": "Add FitTrybe dataset site",
      "url": "https://github.com/openactive/data-catalogs/pull/56",
      "author_login": "franschezco",
      "created_at": "2026-08-17T00:00:54Z",
      "status": "open",
      "stewards": ["A Steward"],
      "first_contact_at": "2026-08-18T13:52:34Z",
      "first_contact_hours": 37.9,
      "completed_at": null,
      "completion_hours": null
    }
  ],
  "summary": {
    "total": 4, "open": 2, "merged": 1, "closed": 1, "awaiting_first_contact": 0,
    "median_first_contact_hours": 45.7, "median_merge_hours": 356.4, "median_close_hours": 0.4
  },
  "meta": { "snapshot_date": "2026-11-24", "generated_at": "2026-11-24T10:29:41Z", "page": 1, "page_size": 500, "total": 4 }
}
```

### `GET /admin/tooling-issues`

Issues (never pull requests) opened by the community on the tooling repositories, newest first.

| Param | Default | Meaning |
|---|---|---|
| `page`, `page_size` | `1`, `500` | As on every admin list |
| `repo` | all | `owner/name` or just `name`. Repeated or comma-separated, ignoring case |
| `status` | all | `open`, `closed` |

- **`assignees`** shows a steward by display name and anyone else by GitHub login.
- **`closed_at`** is `null` while open.
- **An empty `data` is a real answer.** These repositories had no community issues in the year to
  2026-11-24.

```json
{
  "data": [
    {
      "repo": "openactive/rpde-validator",
      "number": 42,
      "title": "Validator rejects a valid next URL",
      "url": "https://github.com/openactive/rpde-validator/issues/42",
      "author_login": "someone",
      "created_at": "2026-09-01T10:00:00Z",
      "status": "closed",
      "assignees": ["A Steward"],
      "closed_at": "2026-09-03T16:20:00Z"
    }
  ],
  "meta": { "snapshot_date": "2026-11-24", "generated_at": "2026-11-24T10:29:45Z", "page": 1, "page_size": 500, "total": 1 }
}
```

## Metric snapshots

The only endpoint on this surface whose rows are a **history**. Everything else reports current
state, because the tables behind it hold current state only — `feed_quality`, `opportunities` and
`active_opportunities_summary` are each overwritten in place. The measures defined as a trend
therefore have nothing to read, and this is where a month-by-month series is kept so that they do.

Rows live in BigQuery `metric_snapshots`, one per `(period, source, field)`. These routes are **not**
output-cached: the capture job writes and reads back in one run.

**A period that is never captured cannot be recovered afterwards.** There is no way to reconstruct
last month's figure from today's tables.

### What a row holds

A row is a **source field, not a finished measure**. `completeness_location` is a row; a KPI computed
from nine of those is not. Measures are computed when the report is produced, so one whose definition
changes later can be recomputed for every period already captured. Storing the finished percentage
would freeze today's definition into the history instead.

| Field | Meaning |
|---|---|
| `period` | The month the figure describes, given as its first day, e.g. `2026-11-01` |
| `source` | Where the figure came from, e.g. `feed_quality`, `activity_coverage`, `summary` |
| `field` | The field within that source, e.g. `completeness_location`, `labelled_percentage` |
| `value` | The figure. Counts and rates share the column |
| `denominator` | What `value` is out of, for a rate or a volume-weighted mean. Null for a plain count |
| `snapshot_date` | The `meta.snapshot_date` of the response the figure was read from |
| `captured_at` | When the row was written, UTC. Set by BigQuery, never by the caller |

### `GET /admin/metric-snapshots`

Paged list, newest period first. Query params: `source`, `field`, `from`, `to`, `page`, `page_size`.

Every filter is optional, and **omitting one means every value, not none**. `source` and `field`
accept repeated (`?source=a&source=b`) or comma-separated (`?source=a,b`) values; values within one
filter are OR'd and different filters are AND'd, as elsewhere on this surface. `from` and `to` are
inclusive and compare against `period`.

### `POST /admin/metric-snapshots`

Capture measurements. The body is a **flat array** of rows, which may mix periods and sources:

```json
[
  { "period": "2026-11-01", "source": "feed_quality", "field": "completeness_location",
    "value": 88.4, "denominator": 242, "snapshot_date": "2026-11-25" },
  { "period": "2026-11-01", "source": "summary", "field": "feeds", "value": 446 }
]
```

Returns `201` with the written rows in `{ data, meta }`, read back from BigQuery so the response
carries the real `captured_at`. The whole batch goes in one `INSERT`, so capturing every field for a
month costs one statement.

A measurement may be captured **once**. The batch is refused in full, and nothing is written, when:

| Status | Cause |
|---|---|
| `400` | the array is empty, a `source` or `field` is blank, or the same `(period, source, field)` appears twice in the batch |
| `409` | any `(period, source, field)` in the batch has already been captured |

Both name the offending measurements, which makes a retried capture safe rather than a source of
duplicates. The table carries no uniqueness constraint, so this check is the only thing holding the
series to one row per measure per month. The check and the insert are two statements, so two captures
of the same period running at once could still both land; the monthly job is the only writer and runs
alone.

`captured_at` is set by BigQuery and ignored if supplied.

There is **no delete or update route**. Correcting a bad capture means going to the table directly.

### Capturing the series

The capture runs from **`openactive-admin-dashboard`**, beside the other scheduled jobs that write
to this surface — `publisher-notifications` is the same shape. This repository owns the endpoint and
the table; it does not own the job that fills them.

What a capture stores is a contract the report depends on, so it is recorded here rather than only
in the job:

- Rows are **source fields, not finished measures.** Nothing in the table is called "KPI4"; the
  report computes that from the nine completeness rows when it runs. A measure whose definition
  changes can then be recomputed for every period already captured.
- Completeness is stored **twice**, `_weighted` and `_unweighted`. `/admin/feed-quality` reports
  unweighted averages in its summary, while the measurement asks for a figure adjusted by volume of
  feed — and that one has to be computed from the per-feed `num_future_opportunity_items`. Which of
  the two a measure means is unsettled, and keeping only one would decide it by accident.
- The three monitor counts behind the critical-error measure are stored **one per monitor** rather
  than summed, so it can be redefined without losing the periods already captured.
- A month still in progress keeps its `datasets_crawled` out of the capture. That figure is an
  aggregate over the month rather than a reading taken on one day, and it changes until the month
  ends. Everything else is a point-in-time reading, dated by the `snapshot_date` stored beside it.

A capture reads `/admin/feed-quality`, `/admin/activity-coverage/summary`, `/admin/summary` and
`/admin/ecosystem-growth-trend` here, and `number_of_facilities` from the analytics `/summary`, so
it needs **both** tokens. They are not interchangeable.

Run it **after 07:00 UTC**: every admin response is output-cached until then, so an earlier capture
records the previous day's figures.

## Source data

Everything below describes the BigQuery-backed endpoints. The two
[Active Places](#active-places-coverage) endpoints read no table at all — they mirror two files
published by the analysis job, as that section explains.
[Activity coverage](#activity-coverage) reads `active_opportunities_summary` and also mirrors one
file, the OpenActive activity list.

The feed-health monitors read `opportunity_ingestion` (daily ingestion result per feed), joined to
`feeds` for descriptive fields and `feed_quality` for the score. The two stall monitors read exactly
the same per-feed publishing history — one feed at a time, one dataset at a time — which is what lets
them partition the silence between them rather than each having its own idea of it. All four
`opportunity_ingestion` monitors also read the last few `feed_ingestion` runs to drop
[delisted datasets](#delisted-datasets-are-ignored). The orphaned-children monitor reads
`opportunities` instead — see below. Multiple ingestion runs on the same day are
collapsed into one day — summed for the stall monitors' `updated` counts, collapsed with success
winning for the error monitors' status, and taken from the day's **last completed run** for the
future-decline monitor, because `total_future_opportunities` is a level rather than a counter and must
not be added up. That monitor reads only `status = 'COMPLETE'` rows, so a failed or missing run leaves
a gap in its history rather than a figure.

`error_code` and `warning_message` were added to the table recently and are populated only for the most
recent days; older `ERROR` rows carry neither.

A feed id can appear against two `dataset_id`s: a publisher that moves its dataset to a new hostname
keeps its feed ids, so the feed has rows under the old name before the move and the new name after it
(ChelmsfordCitySports moved from `leisurecloud.net` to `gs-signature.cloud` on 2026-08-23). All of it is
the same feed's history and is kept; the feed is attributed to the dataset of its **most recent**
ingestion, so it is reported under the name the dataset has now, and the old name disappears from the
monitors once every feed has moved.

`opportunities` is a different shape entirely: one row per opportunity item, **current state only**,
with no `ingestion_date` and so no history of any kind. Consequences:

- It cannot date itself, which is why the orphaned-children monitor takes `meta.snapshot_date` from
  `opportunity_ingestion` like every other monitor: `opportunities` is a mirror refreshed by that same
  pipeline, so the ingestion day is its provenance. Its own `last_updated` is publisher-supplied and
  can sit in the future when a publisher's clock is wrong.
- There is no trend endpoint and no date parameter of any kind for that monitor, and its incidents
  carry no `days_open`-style fields. Every row in the table is counted, however old.
- `dataset_url` is the join key to `feeds` (for `publisher_name`) and `feed_quality` (for
  `dataset_name`). On 2026-09-09, 159 of the 160 dataset URLs in `opportunities` matched a `feeds` row;
  the one that does not would report with empty descriptive fields.
- It is large — a single orphan query scans roughly 2.8 GB, of which about 100 MB is the `location`
  column the empty-location test reads — which the daily cache absorbs but which makes
  `/admin/summary` noticeably slower than it was.

`feed_quality` is the third current-state table, and the shape `/admin/feed-quality` is built around:
one row per feed, overwritten by the assessment pipeline, with `last_assessed` its only temporal
column and no history of any kind. Consequences:

- It **can** date itself, unlike `opportunities`, so `/admin/feed-quality` takes its
  `meta.snapshot_date` from `MAX(DATE(last_assessed))` rather than from `opportunity_ingestion`. That
  is the one place on this surface where `snapshot_date` does not come from the ingestion run, and
  deliberately so: the assessments are written by their own pipeline, and dating them from the
  ingestion day would label them with a day the assessor may not have run.
- No trend endpoint, no `as_of`, no date window.
- It has no publisher column. `publisher_name` is joined from `feeds` on `dataset_url`, which holds one
  row per feed and so is collapsed to one row per dataset before the join — joining it raw would fan a
  dataset's assessments out by its feed count.
- It is small — one row per feed, 460 of them on 2026-09-15 — which is why `/admin/feed-quality` loads
  the whole filtered set and reduces the summary from it in C# rather than running a second aggregate
  query. Every other monitor aggregates in SQL because its source table is orders of magnitude larger.
- The completeness columns are stored as **percentages, 0–100**, not fractions.

`custom_properties` is the fourth current-state table, read by `/admin/feed-custom-properties`: one
row per assessed `(dataset_url, feed_id)` — `feed_id` alone repeats where a publisher serves the same
feeds under two dataset URLs — with the custom properties in a `REPEATED RECORD`. It dates itself
from `last_assessed` as `feed_quality` does, carries its own `publisher_name` so no join to `feeds`
is needed, and is small (397 rows on 2026-09-29), so the endpoint loads every assessed feed and
decides which to report in C#.

**`opportunity_ingestion` holds history only from 2026-08-20** (78 days by 2026-11-11), with 2026-08-20
duplicated, six days missing (08-21, 09-02, 09-16, 09-20, 09-27, 09-28) and 2026-11-04 a partial crawl. Consequences worth remembering when reading the numbers:

- The 120-day stall lookback is aspirational — it can only see as far back as the table goes.
- Stall trend points read zero for the first `stall_days` (and `past_threshold_count` for the first
  `past_threshold_days`) after the earliest day of data: no feed can yet be *shown* to have been silent
  that long.
- Most open stall incidents are currently past threshold, because the bulk of them date back to the
  first day of data. Expect that proportion to fall as history accumulates. The same applies to the
  dataset-wide stalls, which are drawn from the same history.
- A dataset counts as dark only once *every* feed has been silent for `stall_days`, so
  `dataset-stall-incidents` is a short list — a single dataset on 2026-09-10 — while
  `single-feed-stall-incidents` runs to dozens. That ratio is the monitor working, not a gap in it.
- The ingestion error monitor's 15-day success lookback is inside what the table holds, so it is the one
  window the data can currently exercise in full. So is the future-decline monitor's five-day window,
  which is the other; its 30-day trend, though, can only have points for the days the table covers.
- The duplicated day and the missing one are both absorbed by the future-decline monitor without
  special handling: same-day runs collapse to one figure, and a missing day is simply one fewer
  observation in the window rather than a fall.

## Tests

```bash
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj

# just the pure rules and arithmetic — no BigQuery credentials needed
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~SingleFeedStallDetectorTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~DatasetStallDetectorTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~FeedIngestionErrorDetectorTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~MonitorSummariesTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~OrphanedChildrenDetectorTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~DatasetFutureDeclineDetectorTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~FeedQualitySummariserTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~AdminSlugTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~EcosystemGrowthCalculatorTests"

# the Active Places readers and filter — pure, and with no network either
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~ActivePlacesMappingParserTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~ActivePlacesCoverageReaderTests"
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~ActivePlacesMappingFilterTests"

# the GitHub parser and stewardship rules — pure, no network
dotnet test MonitorApi.Admin.Tests/MonitorApi.Admin.Tests.csproj \
  --filter "FullyQualifiedName~GitHubParserTests|FullyQualifiedName~CatalogRequestsTests|FullyQualifiedName~ToolingIssuesTests"
```

The Active Places endpoint tests need the admin token and network access to wherever the `ActivePlaces`
section points, but no BigQuery credentials — they read no table.

The detection rules live in `Services/Admin/SingleFeedStallDetector.cs`,
`Services/Admin/DatasetStallMonitor.cs`, `Services/Admin/FeedIngestionErrorMonitor.cs`,
`Services/Admin/OrphanedChildrenMonitor.cs` and `Services/Admin/DatasetFutureDeclineMonitor.cs`, the
ecosystem growth rules in `Services/Admin/EcosystemGrowthCalculator.cs`, and the
summary arithmetic in `Services/Admin/MonitorSummaries.cs` and
`Services/Admin/FeedQualityMonitor.cs`. The Active Places readers in
`Services/Admin/ActivePlacesMonitor.cs` are split the same way, with every byte of network handling kept
out in `Services/Admin/ActivePlacesSource.cs`. All of them are deliberately free of BigQuery and
ASP.NET types, and pinned
by deterministic unit tests against hand-written inputs. The
endpoint tests then only have to check wiring, the envelope, and invariants that hold whatever the live
data looks like on the day.
