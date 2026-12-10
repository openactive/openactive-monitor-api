namespace MonitorApi.Admin.Tests.Notifications;

/// <summary>
/// Groups the test classes that write to <c>publisher_notifications</c> so they never run at the
/// same time.
/// </summary>
/// <remarks>
/// xUnit runs test classes in parallel, and both classes here seed a row, mutate it and delete it in
/// the one live table. BigQuery gives DML snapshot isolation, so an <c>UPDATE</c> overlapping another
/// statement can be applied against a snapshot that predates it: it matches nothing, succeeds, and
/// leaves the row unchanged — which reads as a webhook that answered 204 and wrote nothing. Tests in
/// one collection run one after another, which removes the overlap.
///
/// Both classes keep their own <see cref="AdminApiFixture"/>; this groups them for ordering only.
/// </remarks>
[CollectionDefinition(Name)]
public class PublisherNotificationsWrites
{
	public const string Name = "publisher-notifications writes";
}