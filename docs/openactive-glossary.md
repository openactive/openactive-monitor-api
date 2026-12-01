# OpenActive glossary (for explaining the data in plain English)

Read this before you explain OpenActive data to colleagues who are not technical. It describes what the
terms mean **in this dataset**. Where the OpenActive specification and this data differ, the data wins.
For how to count, see `counting-rules.md`. For columns, see the schema file.

Figures are from `openactive-monitor.openactive_analytics` on 2026-12-01 and change daily. Use them
for orders of magnitude, not as current values.

## Where the data comes from

| Term | Meaning |
|---|---|
| **OpenActive** | An open-data standard. Sport and physical-activity providers use it to publish what can be booked, such as classes, courses and facility hire, so that apps and websites can show it. |
| **Catalogue** | A list of datasets. The pipeline reads 6 catalogues every day. |
| **Dataset** (`dataset_url`) | One publisher's published data, for example "Better Sessions and Facilities". It holds one or more feeds. In the monitoring dashboards **one dataset counts as one publisher**. About 170 datasets are listed. |
| **Feed** (`feed_id`) | A stream of one kind of item within a dataset. A leisure operator typically has a FacilityUse feed and a Slot feed, and often SessionSeries and ScheduledSession feeds too. There are about 500 feeds. |
| **Item / opportunity** | One record in a feed: a session, a course, a bookable slot, and so on. "Opportunity" means something a person could take part in or book. |
| **Publisher** (`publisher_name`, `publisher`) | The organisation whose system publishes the dataset. Often this is a booking-system supplier or leisure operator rather than the venue. |
| **Organiser / provider** (`organization_name`, `organization_names`) | The organisation running the activity, as stated on the item. It can differ from the publisher: one booking platform can publish for many clubs. "Activity providers" on the dashboard means these organisers. |
| **Ingestion / crawl** | The nightly pipeline run that reads every feed. `opportunity_ingestion` records each feed's result per day: `COMPLETE`, `WARNING` (which still succeeded) or `ERROR`. |
| **Regular vs preview feed** (`is_regular`) | Regular feeds are live production data. Preview feeds (`is_regular = FALSE`, 5 feeds in 3 datasets: England Squash, Better Sessions and Schools Plus) are published for testing and may not reflect real availability. Mention this when they affect an answer. |

The `opportunities` table is a **current snapshot**: what the feeds hold now, with no history. To
understand change over time, use `opportunity_ingestion` (daily from 2026-08-20) or the dated
`insight_*` tables.

## Kinds of opportunity

`kind` says what an item is. Items come in parent–child pairs. Both parent and child are rows in the
table, so a naive count counts the same activity more than once.

| Kind | What it is, in plain English | Parent / child | Rows |
|---|---|---|---:|
| **SessionSeries** | A recurring class or activity, such as "Monday Aqua Fit at Riverside". It describes what, where and who, not individual dates. | Parent of ScheduledSessions | 131k |
| **ScheduledSession** | One dated occurrence of a series, such as "Aqua Fit, Monday 14 Dec, 09:30". | Child of a SessionSeries | 1.2M |
| **FacilityUse** | A bookable facility at a venue, such as "Sports hall hire" or "Squash court". | Parent of Slots | 11.6k |
| **IndividualFacilityUse** | One specific bookable unit, such as "Court 3". | Parent of Slots | 3.9k |
| **Slot** | One bookable time window on a facility, such as "Court 3, 18:00–18:40". | Child of a FacilityUse | **8.1M** |
| **Event** | A one-off occurrence that stands alone, such as a parkrun-style event or a single workshop. | Usually standalone | 342k |
| **HeadlineEvent** | A large event made up of smaller ones, such as a festival. | Parent of Events | 2k |
| **CourseInstance** | A course booked as a whole, such as a 10-week swimming-lesson block. | Has sub-events | 29k |
| **OnDemandEvent** | Online or on-demand content with no time or place. | Standalone | 312 |
| *(NULL)* | Items the pipeline could not classify. They have no location, district or labels, so they drop out of every breakdown. | — | 60k |

Points that matter when explaining numbers:

- **Slots dominate raw row counts and mean something different.** Facility booking systems publish
  every bookable time window for weeks ahead, so 8.1M of the 9.7M rows are Slots. A slot is availability,
  not a separate thing to do. That is why the dashboards replace a facility's slots with the facility
  itself, counted once (see `counting-rules.md`). Never compare a raw Slot count with a session count.
- **Activities and facilities are counted separately.** The summary table marks each row
  `is_activity = TRUE` (sessions, events and courses) or `FALSE` (FacilityUse, IndividualFacilityUse
  and Slot). "Number of facilities" on the dashboard counts **facility uses on offer**. "Number of
  facility types" counts distinct facility labels.
- **A falling slot count is often not a decline.** It usually means the booking window is shorter.
  This is why the supply-decline monitor ignores Slot feeds.

## How parents and children link (`has_superEvent`)

A child names its parent in `has_superEvent`, in one of two ways:

- **By reference**, as a string id. All Slots and about half of ScheduledSessions (610k) do this. The
  child then lacks the parent's details, such as the activity name or organiser, unless the pipeline
  copies them across.
- **Inline**, by embedding the whole parent as an object. The other ScheduledSessions (586k) and most
  SessionSeries (103k, which embed a broader event series) do this.

Consequences you should explain rather than hide:

- **Missing activity labels are mostly an inheritance gap, not missing provision.** Sessions often
  inherit their activity from the parent. The pipeline fills this in from inline parents and
  grandparents but not yet from parents referenced by id. About a third of future activity
  opportunities have no activity label. Treat activity counts as a **lower bound**.
- **Orphans.** A child whose referenced parent is not in the same dataset, and which has no location
  of its own, cannot be used by an app. The admin dashboard reports these as "orphaned children".

## Labels: activities and facility types

- **`activity` and `facility` are JSON arrays of free-text labels written by publishers**, for example
  `["Swimming", "Lane Swimming"]`. Spelling, case and wording vary. One ScheduledSession feed puts
  "Swim Sesssions" in `facility`. Labels are **not** reliably in the column their name suggests, so
  check both when searching for an activity.
- **The OpenActive Activity List** is the standard vocabulary of about 770 activities, each with a
  canonical name and an `@id`. The admin "activity coverage" figures match free-text labels to it.
  About 17% of labelled volume matches nothing ("Gym Session", "Health Suite", "Leisure Swim"). The
  list's own label "Pool" means the cue sport, not a swimming pool.
- **Facility Types** is the equivalent vocabulary for facilities, such as Sports Hall and Squash Court.
- Activity filters on the dashboard match labels **exactly**, so "Yoga" does not match "yoga" or
  "Hatha Yoga". When a colleague asks about an activity, look for its variants and say which labels you
  included.

## Places

- **`location`** is the item's own coordinates, stored as JSON `{"latitude": …, "longitude": …}`.
  Some children carry none and take their place from the parent.
- **District, region and country** (`district_code`/`_name`, `region_code`/`_name`,
  `country_code`/`_name`) are ONS geography assigned by the pipeline from the coordinates. Districts are
  local authority districts (LADs) such as `E08000003` Manchester. Regions exist only for England, such
  as `E12000007` London. Filter by **code**, because names can repeat or vary.
- **NHS trust** (`nhstrust_code`/`_name`) is the trust area the location falls in. It is NULL outside
  every trust.
- **Items with no district** are left out of geographic breakdowns but included in national totals.
  This is why district figures add up to slightly less than the headline.
- **`socio_data`** holds population, deprivation (IMD 2025) and Active Lives figures per ONS code.
  Deprivation and Active Lives are England only and district level only. Use them for per-capita or
  deprivation comparisons, joining on the code.

## Feed health and quality terms (admin dashboard)

| Term | Meaning |
|---|---|
| **Stall** | A feed (or every feed in a dataset) has published no updates for 5 or more days. The data is going stale. |
| **Ingestion error** | The nightly read of a feed failed today, although it worked within the last 15 days. |
| **Future supply / future decline** | `total_future_opportunities` is how much a feed still has on offer. A sustained fall means people will soon have less to book. |
| **Completeness** | The percentage (0–100) of a feed's items that carry a property, such as location or age range. NULL means not measured, not zero. |
| **Required properties completeness** | How fully items carry the properties the OpenActive specification requires. |
| **Vocabulary adherence** | The share of activity or facility values that use a valid OpenActive Activity List or Facility Types id. |
| **Quality score / grade** | An overall 0–100 score from the properties present, and a Bronze, Silver or Gold grade. Only some feeds are scored. |
| **Custom properties** | Non-standard fields a publisher adds, for example with a `beta:` prefix. |

## Explaining to colleagues: phrasing that avoids common misreadings

- Say "**bookable sessions and facility uses**", not "classes", for the headline opportunity figure.
- Say "**upcoming**" for the summary-table figures. They cover start dates from today onwards, and they
  are not "per week" or "per month".
- Say "**at least**" for any figure that depends on activity labels.
- Say "**publishers**" or "**datasets**" for the organisations publishing data, and "**providers**" or
  "**organisers**" for the organisations running activities. They are different lists.
- Say "**no published data**", not "no provision", when a district or activity has no rows.
  OpenActive covers only providers whose booking systems publish to it.
