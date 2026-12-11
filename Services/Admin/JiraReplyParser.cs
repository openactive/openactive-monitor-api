using System.Globalization;
using System.Text;
using System.Text.Json;
using MonitorApi.Models.Admin;

namespace MonitorApi.Services.Admin;

/// <summary>
/// Reads the issue JSON Jira posts when a publisher submits the reply form into a
/// <see cref="PublisherReply"/>.
/// </summary>
/// <remarks>
/// Deliberately free of BigQuery and ASP.NET types so every shape can be unit tested from a string
/// literal — see <c>MonitorApi.Admin.Tests/Admin/JiraReplyParserTests.cs</c>.
///
/// Jira has two ways of sending this. A Jira Automation "Send web request" with body
/// "Issue data (Jira format)" posts the issue at the top level; a classic Jira webhook wraps it in
/// an <c>issue</c> key. Both are read, so the rule can be rebuilt either way without a release.
///
/// The form is edited by people who do not ship releases, so the parser bends rather than breaks.
/// Field ids, the "Response status" options and any further questions all come from
/// <see cref="JiraOptions"/>. An answer that no longer fits its column — a renamed option, a date
/// question turned into a dropdown — is kept as text in <see cref="PublisherReply.Answers"/> and
/// the column is left null. The only failures are a body that is not JSON and a reply carrying no
/// notification reference, because there is then no row to write to. Both are a <c>400</c>, and
/// the reply stays in Jira.
/// </remarks>
public static class JiraReplyParser
{
	/// <summary>
	/// The <c>response_answers</c> key holding a "Response status" answer that matched no
	/// configured option in <see cref="JiraOptions.StatusValues"/>.
	/// </summary>
	/// <remarks>
	/// Mirrored by <c>UNREADABLE_STATUS_KEY</c> in the dashboard's
	/// <c>monitors/publisher_notifications.py</c>, and read by
	/// <see cref="PublisherNotificationsQuery.SummarySql"/> to raise the "needs help" alert for a
	/// reply whose status could not be read. Change it and that alert stops firing in both
	/// repositories with no error anywhere, so change all three together. It is a compile-time
	/// constant, not user input, so interpolating it into SQL is safe.
	/// </remarks>
	public const string UnreadableStatusKey = "Response status";

	/// <summary>Reads one form submission.</summary>
	/// <param name="json">The body Jira posted.</param>
	/// <param name="options">The field ids and option labels the form is built on.</param>
	/// <param name="receivedAt">
	/// When the webhook received it, used only when Jira sends no <c>updated</c> timestamp.
	/// </param>
	/// <exception cref="InvalidDataException">The body is not JSON, or carries no reference.</exception>
	public static PublisherReply Parse(string json, JiraOptions options, DateTime receivedAt)
	{
		using var document = Read(json);

		var root = document.RootElement;
		if (root.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException($"Jira posted a {root.ValueKind} where an issue was expected.");
		}

		var issue = root.TryGetProperty("issue", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object
			? wrapped
			: root;

		if (!issue.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException("Jira posted an issue without 'fields'.");
		}

		var reference = Text(fields, options.ReferenceField)
			?? throw new InvalidDataException(
				$"Jira posted a reply with no notification reference in '{options.ReferenceField}'.");

		var answers = Answers(fields, options);

		return new PublisherReply(
			Reference: reference,
			JiraKey: Text(issue, "key") ?? "",
			Acknowledged: Ticked(fields, options.AcknowledgedField),
			ResponseStatus: Status(fields, options, answers),
			FixBy: Date(fields, options.FixByField, "Expected fix date", answers),
			ResponseDetails: PlainText(fields, options.DetailsField),
			ResponseOrganisation: Text(fields, "summary"),
			RespondedAt: Timestamp(fields, "updated") ?? receivedAt,
			Answers: answers);
	}

	private static JsonDocument Read(string json)
	{
		try
		{
			return JsonDocument.Parse(json);
		}
		catch (JsonException e)
		{
			throw new InvalidDataException($"Jira posted unreadable JSON: {e.Message}", e);
		}
	}

	/// <summary>The configured extra questions that were answered, in configuration order.</summary>
	private static Dictionary<string, string> Answers(JsonElement fields, JiraOptions options)
	{
		var answers = new Dictionary<string, string>();
		foreach (var (field, label) in options.Questions)
		{
			if (Answer(fields, field) is { } value)
			{
				answers[label] = value;
			}
		}
		return answers;
	}

	/// <summary>
	/// One answer as plain text, whatever kind of question produced it: short text, number, date,
	/// checkbox, single or multi select, or rich text. Null when the question went unanswered.
	/// </summary>
	private static string? Answer(JsonElement fields, string property)
	{
		if (!fields.TryGetProperty(property, out var field))
		{
			return null;
		}

		switch (field.ValueKind)
		{
			case JsonValueKind.String:
			case JsonValueKind.Number:
				return Text(fields, property);
			case JsonValueKind.True:
				return "Yes";
			case JsonValueKind.False:
				return "No";
			case JsonValueKind.Object:
				// A select list is { "value": … }; a rich text answer is an ADF document.
				return Text(field, "value") ?? PlainText(fields, property);
			case JsonValueKind.Array:
				var chosen = field.EnumerateArray()
					.Select(option => option.ValueKind == JsonValueKind.Object ? Text(option, "value") : null)
					.OfType<string>()
					.ToList();
				return chosen.Count == 0 ? null : string.Join(", ", chosen);
			default:
				return null;
		}
	}

	/// <summary>A select list answer: <c>{ "value": "Need help" }</c>. Null when unanswered.</summary>
	/// <param name="fields">The issue's <c>fields</c> object.</param>
	/// <param name="options">The field ids and option labels the form is built on.</param>
	/// <param name="unusable">
	/// A label that matches no configured option goes here rather than being thrown away, so
	/// renaming an option in the form costs a null column and not a lost reply.
	/// </param>
	private static string? Status(JsonElement fields, JiraOptions options, IDictionary<string, string> unusable)
	{
		if (!fields.TryGetProperty(options.StatusField, out var field))
		{
			return null;
		}

		// A select list is { "value": … }; a question changed to short text is a bare string.
		var label = field.ValueKind == JsonValueKind.Object
			? Text(field, "value")
			: Answer(fields, options.StatusField);

		if (label is null)
		{
			return null;
		}

		foreach (var (option, slug) in options.StatusValues)
		{
			if (string.Equals(option, label, StringComparison.OrdinalIgnoreCase))
			{
				return slug;
			}
		}

		unusable[UnreadableStatusKey] = label;
		return null;
	}

	/// <summary>
	/// A checkbox answer: the list of options chosen. The question offers one box, so any choice at
	/// all is a tick. A bare <c>true</c> is read too, in case the question becomes a toggle. A
	/// question changed to free text reads as not ticked, because "yep" is not a boolean and
	/// guessing would be worse — of the five, this is the one to re-check after a form edit.
	/// </summary>
	private static bool Ticked(JsonElement fields, string property)
	{
		if (!fields.TryGetProperty(property, out var field))
		{
			return false;
		}

		return field.ValueKind switch
		{
			JsonValueKind.Array => field.EnumerateArray().Any(option => option.ValueKind != JsonValueKind.Null),
			JsonValueKind.Object => true,
			JsonValueKind.True => true,
			_ => false,
		};
	}

	/// <summary>A date answer, as <c>2026-12-16</c>. Null when unanswered.</summary>
	/// <param name="fields">The issue's <c>fields</c> object.</param>
	/// <param name="property">The Jira field id to read.</param>
	/// <param name="label">What to file the answer under if it has to be kept as text.</param>
	/// <param name="unusable">
	/// An answer that is not a date — the question became a dropdown of "this month", say — is kept
	/// here under <paramref name="label"/> instead of failing the reply.
	/// </param>
	private static DateOnly? Date(JsonElement fields, string property, string label, IDictionary<string, string> unusable)
	{
		if (Answer(fields, property) is not { } text)
		{
			return null;
		}

		if (DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
		{
			return date;
		}

		unusable[label] = text;
		return null;
	}

	/// <summary>
	/// Jira dates a change as <c>2026-12-09T10:14:02.024+0000</c>. Unreadable is null rather than a
	/// throw: the webhook's own clock is a good enough answer, and losing the reply is not.
	/// </summary>
	private static DateTime? Timestamp(JsonElement fields, string property)
	{
		var text = Text(fields, property);
		if (text is null)
		{
			return null;
		}

		return DateTime.TryParse(text, CultureInfo.InvariantCulture,
			DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
			? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
			: null;
	}

	/// <summary>
	/// A rich text answer. Jira stores it as an Atlassian Document Format tree
	/// (<c>{ "type": "doc", "content": [ … ] }</c>) and the reply column holds plain text, so the
	/// text nodes are collected and blocks separated by a blank line. A plain string is taken as it is.
	/// </summary>
	private static string? PlainText(JsonElement fields, string property)
	{
		if (!fields.TryGetProperty(property, out var field))
		{
			return null;
		}

		if (field.ValueKind == JsonValueKind.String)
		{
			return Text(fields, property);
		}

		if (field.ValueKind != JsonValueKind.Object)
		{
			return null;
		}

		var blocks = new List<string>();
		foreach (var block in Children(field))
		{
			var builder = new StringBuilder();
			Collect(block, builder);

			var text = builder.ToString().Trim();
			if (text.Length > 0)
			{
				blocks.Add(text);
			}
		}

		return blocks.Count == 0 ? null : string.Join("\n\n", blocks);
	}

	private static void Collect(JsonElement node, StringBuilder builder)
	{
		if (node.ValueKind != JsonValueKind.Object)
		{
			return;
		}

		switch (NodeType(node))
		{
			case "text":
				if (node.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
				{
					builder.Append(text.GetString());
				}
				return;
			case "hardBreak":
				builder.Append('\n');
				return;
		}

		foreach (var child in Children(node))
		{
			if (builder.Length > 0 && NodeType(child) is "paragraph" or "listItem")
			{
				builder.Append('\n');
			}
			Collect(child, builder);
		}
	}

	private static string? NodeType(JsonElement node) =>
		node.ValueKind == JsonValueKind.Object &&
		node.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
			? type.GetString()
			: null;

	private static IEnumerable<JsonElement> Children(JsonElement node) =>
		node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
			? content.EnumerateArray()
			: [];

	/// <summary>
	/// A trimmed string property, null when absent, null, blank or another kind. A number is read as
	/// its text, so the reference still works if that Jira field is ever made numeric.
	/// </summary>
	private static string? Text(JsonElement parent, string property)
	{
		if (!parent.TryGetProperty(property, out var value))
		{
			return null;
		}

		var text = value.ValueKind switch
		{
			JsonValueKind.String => value.GetString(),
			JsonValueKind.Number => value.ToString(),
			_ => null,
		};

		text = text?.Trim();
		return string.IsNullOrEmpty(text) ? null : text;
	}
}