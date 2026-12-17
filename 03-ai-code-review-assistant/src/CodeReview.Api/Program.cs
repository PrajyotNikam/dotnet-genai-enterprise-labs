using System.Net.Http.Headers;
using CodeReview.Api.Analysis;
using CodeReview.Api.Endpoints;
using CodeReview.Api.GitHub;
using CodeReview.Api.Review;
using GenAI.Labs.Common;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);

var aiOptions = builder.Configuration.GetSection(AzureOpenAIOptions.SectionName).Get<AzureOpenAIOptions>() ?? new AzureOpenAIOptions();
var gitHubOptions = builder.Configuration.GetSection(GitHubOptions.SectionName).Get<GitHubOptions>() ?? new GitHubOptions();

// Microsoft.Extensions.AI pipeline: Azure OpenAI → usage tracking → logging.
builder.Services.AddSingleton<TokenUsageLedger>();
builder.Services.AddChatClient(sp => AiClientFactory.CreateChatClient(aiOptions)
        .WithUsageTracking(sp.GetRequiredService<TokenUsageLedger>(), "code-review"))
    .UseLogging();

builder.Services.AddSingleton(builder.Configuration.GetSection("StaticAnalysis").Get<StaticAnalysisOptions>() ?? new StaticAnalysisOptions());
builder.Services.AddSingleton<StaticAnalyzer>();
builder.Services.AddScoped<CodeAssistantService>();

builder.Services
    .AddHttpClient<GitHubPullRequestClient>(client =>
    {
        client.BaseAddress = new Uri(gitHubOptions.ApiBaseUrl.TrimEnd('/') + "/");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("dotnet-genai-code-review/1.0");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        if (!string.IsNullOrWhiteSpace(gitHubOptions.Token))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", gitHubOptions.Token);
        }
    })
    .AddStandardResilienceHandler();

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");
app.MapReviewEndpoints();
app.MapGet("/api/usage", (TokenUsageLedger ledger) => TypedResults.Ok(ledger.Snapshot()))
    .WithTags("Operations")
    .WithSummary("Cumulative model calls and tokens since startup");

app.Run();
