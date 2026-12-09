using MonitorApi;
using MonitorApi.Services.Admin;
using Scalar.AspNetCore;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services
	.AddOptions<BigQueryOptions>()
	.BindConfiguration(BigQueryOptions.SectionName)
	.ValidateDataAnnotations()
	.ValidateOnStart();

builder.Services
	.AddOptions<ApiOptions>()
	.BindConfiguration(ApiOptions.SectionName)
	.ValidateDataAnnotations()
	.ValidateOnStart();

builder.Services
	.AddOptions<ActivePlacesOptions>()
	.BindConfiguration(ActivePlacesOptions.SectionName);

// The Active Places coverage endpoints mirror two files published by the analysis job rather than
// querying BigQuery. The source is a singleton so its copy of those files is shared by every request,
// and holds them until the same daily refresh the output cache expires on.
builder.Services.AddHttpClient(ActivePlacesSource.HttpClientName);
builder.Services.AddSingleton<ActivePlacesSource>();

builder.Services
	.AddOptions<ActivityListOptions>()
	.BindConfiguration(ActivityListOptions.SectionName);

// /admin/activity-coverage reports only concepts from the OpenActive activity list, which is published
// as a file rather than held in BigQuery. A singleton for the same reasons as the Active Places source:
// one parsed copy, and its memoised label matches, shared by every request until the daily refresh.
builder.Services.AddHttpClient(ActivityVocabularySource.HttpClientName);
builder.Services.AddSingleton<ActivityVocabularySource>();

builder.Services
	.AddOptions<GitHubOptions>()
	.BindConfiguration(GitHubOptions.SectionName);
builder.Services
	.AddOptions<JiraOptions>()
	.BindConfiguration(JiraOptions.SectionName);

// /admin/catalog-requests and /admin/tooling-issues read the GitHub REST API. A singleton for the same
// reasons as the sources above, and to stay well inside GitHub's rate limit: one copy per day.
builder.Services.AddHttpClient(GitHubSource.HttpClientName, client =>
{
	client.BaseAddress = GitHubSource.ApiRoot;
	client.DefaultRequestHeaders.UserAgent.ParseAdd("openactive-monitor-api");
	client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
	client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
});
builder.Services.AddSingleton<GitHubSource>();

builder.Services.AddOutputCache(options =>
{
	options.SizeLimit = 100 * 1024 * 1024;       
    options.MaximumBodySize = 12 * 1024 * 1024;  
	options.AddPolicy("FourHours", policy => policy
		.Expire(TimeSpan.FromHours(4))
		.SetVaryByQuery("*"));
	// The admin monitors describe one ingestion day, which only changes once the overnight pipeline has
	// landed, so their responses are held until the next morning refresh rather than for a fixed span.
	options.AddPolicy(DailyRefreshCachePolicy.PolicyName, new DailyRefreshCachePolicy(DailyRefreshCachePolicy.AdminRefreshAt));
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    });

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
});

// Two OpenAPI documents, one per consumer: the analytics platform should not have to scroll past the
// admin dashboard's endpoints, and vice versa. Admin controllers are tagged via ApiExplorerSettings on
// AdminControllerBase; everything else is untagged and belongs to the analytics document.
builder.Services.AddOpenApi(ApiDocuments.Analytics, options =>
{
	options.ShouldInclude = api => api.GroupName != ApiDocuments.AdminGroupName;
	options.AddDocumentTransformer((document, _, _) =>
	{
		document.Info.Title = "OpenActive Monitor API";
		document.Info.Description =
			"Aggregated OpenActive data for the public dashboards. Every endpoint requires a valid " +
			"access token supplied as the `token` query parameter.";
		return Task.CompletedTask;
	});
});

builder.Services.AddOpenApi(ApiDocuments.Admin, options =>
{
	options.ShouldInclude = api => api.GroupName == ApiDocuments.AdminGroupName;
	options.AddDocumentTransformer((document, _, _) =>
	{
		document.Info.Title = "OpenActive Monitor Admin API";
		document.Info.Description =
			"Feed health monitors for the admin dashboard. Every endpoint requires the **admin** token " +
			"supplied as the `token` query parameter — the public access token is not accepted. " +
			"Responses share a `{ data, meta }` envelope and are paginated with `page` / `page_size`.";
		return Task.CompletedTask;
	});
});

var app = builder.Build();

app.MapOpenApi();

// Both documents in one reference, selectable from the dropdown.
app.MapScalarApiReference(options => options
	.AddDocument(ApiDocuments.Analytics, "Analytics API")
	.AddDocument(ApiDocuments.Admin, "Admin API"));

// The root would otherwise 404: ApiController's route template is "/" but every action on it has its
// own path. Send it to the API reference, which is what a bare host name is usually asking for.
app.MapGet("/", () => Results.Redirect("/scalar")).ExcludeFromDescription();

app.UseOutputCache();

app.MapControllers();

app.Run();

public partial class Program { }
