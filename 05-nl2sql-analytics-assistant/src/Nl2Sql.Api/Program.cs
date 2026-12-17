using GenAI.Labs.Common;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Nl2Sql.Api;
using Nl2Sql.Api.Configuration;
using Nl2Sql.Api.Endpoints;
using Nl2Sql.Api.Insights;
using Nl2Sql.Api.Schema;
using Nl2Sql.Api.Sql;

var builder = WebApplication.CreateBuilder(args);

var aiOptions = builder.Configuration.GetSection(AzureOpenAIOptions.SectionName).Get<AzureOpenAIOptions>() ?? new AzureOpenAIOptions();
builder.Services.Configure<Nl2SqlOptions>(builder.Configuration.GetSection(Nl2SqlOptions.SectionName));

var connectionString = builder.Configuration.GetConnectionString("AnalyticsDb")
    ?? throw new InvalidOperationException("ConnectionStrings:AnalyticsDb is required (use the read-only nl2sql_reader login).");

// Model access through Microsoft.Extensions.AI with usage tracking.
builder.Services.AddSingleton<TokenUsageLedger>();
builder.Services.AddChatClient(sp => AiClientFactory.CreateChatClient(aiOptions)
        .WithUsageTracking(sp.GetRequiredService<TokenUsageLedger>(), "nl2sql"))
    .UseLogging();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISchemaProvider>(sp => new SqlServerSchemaProvider(connectionString, sp.GetRequiredService<IOptions<Nl2SqlOptions>>()));
builder.Services.AddSingleton<IQueryExecutor>(sp => new ReadOnlyQueryExecutor(connectionString, sp.GetRequiredService<IOptions<Nl2SqlOptions>>()));
builder.Services.AddSingleton<SqlSafetyValidator>();
builder.Services.AddScoped<SqlGenerator>();
builder.Services.AddScoped<ResultSummarizer>();
builder.Services.AddScoped<Nl2SqlService>();

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:5174"])
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");
app.MapQueryEndpoints();
app.MapGet("/api/usage", (TokenUsageLedger ledger) => TypedResults.Ok(ledger.Snapshot())).WithTags("Operations");

app.Run();
