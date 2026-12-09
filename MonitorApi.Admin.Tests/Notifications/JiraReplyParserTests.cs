using MonitorApi.Services.Admin;

namespace MonitorApi.Admin.Tests.Notifications;

/// <summary>
/// Reading a Jira form submission, from literals trimmed to the fields the parser uses. No network
/// and no credentials.
/// </summary>
/// <remarks>
/// Several cases pin the decision that a form edit must not cost a reply: a renamed option or a
/// question whose type changed is kept as text, not rejected. Only a body that is not JSON and a
/// reply with no reference fail.
/// </remarks>
public class JiraReplyParserTests
{
	/// <summary>
	/// The OAT-3 submission, trimmed to the fields the parser reads, with the organisation and the
	/// publisher's answer replaced. The field ids are the live form's.
	/// </summary>
	private const string Reply = """
		{
			"key": "OAT-3",
			"fields": {
				"summary": "Example Leisure Trust",
				"updated": "2026-12-09T10:14:02.024+0000",
				"customfield_10550": "pn_test",
				"customfield_10552": {
					"self": "https://theodi.atlassian.net/rest/api/3/customFieldOption/10067",
					"value": "Need help",
					"id": "10067",
					"color": "PURPLE"
				},
				"customfield_10553": "2026-12-16",
				"customfield_10554": [
					{
						"self": "https://theodi.atlassian.net/rest/api/3/customFieldOption/10069",
						"value": "Yes, we've received this notification",
						"id": "10069"
					}
				],
				"customfield_10555": {
					"type": "doc",
					"version": 1,
					"content": [
						{ "type": "paragraph", "content": [{ "type": "text", "text": "We are on it." }] }
					]
				}
			}
		}
		""";

	/// <summary>A reply where the publisher filled in nothing but the hidden reference.</summary>
	private const string Bare = """{ "key": "OAT-9", "fields": { "customfield_10550": "pn_1" } }""";

	private static readonly DateTime Received = new(2026, 12, 9, 11, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void Reply_ReadsEveryField()
	{
		var reply = JiraReplyParser.Parse(Reply, Options(), Received);

		Assert.Equal("pn_test", reply.Reference);
		Assert.Equal("OAT-3", reply.JiraKey);
		Assert.True(reply.Acknowledged);
		Assert.Equal("need_help", reply.ResponseStatus);
		Assert.Equal(new DateOnly(2026, 12, 16), reply.FixBy);
		Assert.Equal("We are on it.", reply.ResponseDetails);
		Assert.Equal("Example Leisure Trust", reply.ResponseOrganisation);
		Assert.Equal(new DateTime(2026, 12, 9, 10, 14, 2, 24, DateTimeKind.Utc), reply.RespondedAt);
		Assert.Equal(DateTimeKind.Utc, reply.RespondedAt.Kind);
		Assert.Empty(reply.Answers);
	}

	[Fact]
	public void IssueWrappedInAnIssueKey_IsRead()
	{
		var wrapped = $$"""{ "webhookEvent": "jira:issue_updated", "issue": {{Reply}} }""";

		var reply = JiraReplyParser.Parse(wrapped, Options(), Received);

		Assert.Equal("pn_test", reply.Reference);
		Assert.Equal("OAT-3", reply.JiraKey);
	}

	[Fact]
	public void RichText_KeepsParagraphsAndLineBreaks()
	{
		var details = Only("customfield_10555", """
			{
				"type": "doc",
				"version": 1,
				"content": [
					{ "type": "paragraph", "content": [
						{ "type": "text", "text": "Feed is back up." },
						{ "type": "hardBreak" },
						{ "type": "text", "text": "The cache was stale." }
					]},
					{ "type": "paragraph", "content": [{ "type": "text", "text": "Sorry for the delay." }] }
				]
			}
			""");

		var reply = JiraReplyParser.Parse(details, Options(), Received);

		Assert.Equal("Feed is back up.\nThe cache was stale.\n\nSorry for the delay.", reply.ResponseDetails);
	}

	[Fact]
	public void RenamedStatusOption_IsKeptAsTextNotRejected()
	{
		var json = Only("customfield_10552", """{ "value": "Working on it" }""");

		var reply = JiraReplyParser.Parse(json, Options(), Received);

		Assert.Null(reply.ResponseStatus);
		Assert.Equal("Working on it", Assert.Contains("Response status", reply.Answers));
	}

	[Fact]
	public void FixByThatIsNoLongerADate_IsKeptAsText()
	{
		var json = Only("customfield_10553", """{ "value": "Within a month" }""");

		var reply = JiraReplyParser.Parse(json, Options(), Received);

		Assert.Null(reply.FixBy);
		Assert.Equal("Within a month", Assert.Contains("Expected fix date", reply.Answers));
	}

	[Fact]
	public void ConfiguredQuestions_AreRead()
	{
		const string json = """
			{
				"key": "OAT-9",
				"fields": {
					"customfield_10550": "pn_1",
					"customfield_10560": "sessions feed",
					"customfield_10561": [{ "value": "Sessions" }, { "value": "Facilities" }],
					"customfield_10562": { "value": "Yes" },
					"customfield_10563": true
				}
			}
			""";

		var options = Options(new Dictionary<string, string>
		{
			["customfield_10560"] = "Which feed?",
			["customfield_10561"] = "Feed kinds",
			["customfield_10562"] = "Seen the docs?",
			["customfield_10563"] = "Happy to be contacted",
		});

		var reply = JiraReplyParser.Parse(json, options, Received);

		Assert.Equal("sessions feed", Assert.Contains("Which feed?", reply.Answers));
		Assert.Equal("Sessions, Facilities", Assert.Contains("Feed kinds", reply.Answers));
		Assert.Equal("Yes", Assert.Contains("Seen the docs?", reply.Answers));
		Assert.Equal("Yes", Assert.Contains("Happy to be contacted", reply.Answers));
	}

	[Fact]
	public void QuestionsThatAreNotConfigured_AreNotStored()
	{
		const string json = """
			{
				"key": "OAT-9",
				"fields": {
					"customfield_10550": "pn_1",
					"customfield_10570": "someone@example.org"
				}
			}
			""";

		var reply = JiraReplyParser.Parse(json, Options(), Received);

		Assert.Empty(reply.Answers);
	}

	[Fact]
	public void NullAnswers_AreTreatedAsUnanswered()
	{
		const string json = """
			{
				"key": "OAT-9",
				"fields": {
					"customfield_10550": "pn_1",
					"customfield_10552": null,
					"customfield_10553": null,
					"customfield_10554": null,
					"customfield_10555": null
				}
			}
			""";

		var reply = JiraReplyParser.Parse(json, Options(), Received);

		Assert.Null(reply.ResponseStatus);
		Assert.Null(reply.FixBy);
		Assert.False(reply.Acknowledged);
		Assert.Null(reply.ResponseDetails);
		Assert.Empty(reply.Answers);
	}

	[Fact]
	public void UntickedAcknowledgement_IsFalse()
	{
		var reply = JiraReplyParser.Parse(Only("customfield_10554", "[]"), Options(), Received);

		Assert.False(reply.Acknowledged);
	}

	[Fact]
	public void UnansweredQuestions_AreNull()
	{
		var reply = JiraReplyParser.Parse(Bare, Options(), Received);

		Assert.False(reply.Acknowledged);
		Assert.Null(reply.ResponseStatus);
		Assert.Null(reply.FixBy);
		Assert.Null(reply.ResponseDetails);
		Assert.Null(reply.ResponseOrganisation);
		Assert.Empty(reply.Answers);
	}

	[Fact]
	public void ReplyWithNoUpdatedTime_IsDatedWhenItArrived()
	{
		var reply = JiraReplyParser.Parse(Bare, Options(), Received);

		Assert.Equal(Received, reply.RespondedAt);
	}

	[Fact]
	public void ReplyWithNoReference_IsRejected()
	{
		const string json = """{ "key": "OAT-9", "fields": { "summary": "Example Leisure Trust" } }""";

		Assert.Throws<InvalidDataException>(() => JiraReplyParser.Parse(json, Options(), Received));
	}

	[Fact]
	public void BodyThatIsNotJson_IsRejected()
	{
		Assert.Throws<InvalidDataException>(() => JiraReplyParser.Parse("not json", Options(), Received));
	}

	/// <summary>
	/// The live form's options. <c>StatusValues</c> is empty on <see cref="JiraOptions"/> and filled
	/// from <c>appsettings.json</c>, so the tests supply it rather than relying on a default.
	/// </summary>
	private static JiraOptions Options(Dictionary<string, string>? questions = null) => new()
	{
		StatusValues = new Dictionary<string, string>
		{
			["Fixed"] = "fixed",
			["Fixing"] = "fixing",
			["Need help"] = "need_help",
			["Not an issue"] = "not_an_issue",
		},
		Questions = questions ?? [],
	};

	/// <summary>A reply carrying the reference and one field, given as raw JSON.</summary>
	private static string Only(string field, string valueJson) => $$"""
		{ "key": "OAT-9", "fields": { "customfield_10550": "pn_1", "{{field}}": {{valueJson}} } }
		""";
}