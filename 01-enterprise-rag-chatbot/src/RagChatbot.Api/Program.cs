using GenAI.Labs.Common;
using Microsoft.AspNetCore.Http.Features;
using RagChatbot.Api.Chat;
using RagChatbot.Api.Configuration;
using RagChatbot.Api.Endpoints;
using RagChatbot.Api.Ingestion;
using RagChatbot.Api.Retrieval;

var builder = WebApplication.CreateBuilder(args);

var aiOptions = builder.Configuration.GetSection(AzureOpenAIOptions.SectionName).Get<AzureOpenAIOptions>() ?? new AzureOpenAIOptions();
var ragSection = builder.Configuration.GetSection(RagOptions.SectionName);
var ragOptions = ragSection.Get<RagOptions>() ?? new RagOptions();
builder.Services.Configure<RagOptions>(ragSection);

// Generative AI: Semantic Kernel for chat, Microsoft.Extensions.AI for embeddings.
builder.Services.AddAzureOpenAIKernel(aiOptions);
builder.Services.AddSingleton(_ => AiClientFactory.CreateEmbeddingGenerator(aiOptions));

// Retrieval: Azure AI Search in production, in-memory for local runs.
if (ragOptions.VectorStore.UseAzureAISearch)
{
    builder.Services.AddSingleton<IVectorStore>(sp => new AzureAISearchVectorStore(
        ragOptions.VectorStore, aiOptions.EmbeddingDimensions, sp.GetRequiredService<ILogger<AzureAISearchVectorStore>>()));
    builder.Services.AddSingleton<IDocumentCatalog>(_ => new JsonFileDocumentCatalog(
        Path.Combine(builder.Environment.ContentRootPath, "App_Data", "catalog.json")));
}
else
{
    builder.Services.AddSingleton<IVectorStore, InMemoryVectorStore>();
    builder.Services.AddSingleton<IDocumentCatalog, InMemoryDocumentCatalog>();
}

builder.Services.AddSingleton(new TextChunker(ragOptions.MaxChunkChars, ragOptions.ChunkOverlapChars));
builder.Services.AddScoped<IngestionService>();
builder.Services.AddScoped<RagChatService>();

var maxRequestBytes = ragOptions.MaxUploadMegabytes * 1024L * 1024L * 4;
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = maxRequestBytes);
builder.Services.Configure<FormOptions>(form => form.MultipartBodyLengthLimit = maxRequestBytes);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:5173"])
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

await app.Services.GetRequiredService<IVectorStore>().EnsureReadyAsync(CancellationToken.None);

app.MapHealthChecks("/health");
app.MapDocumentEndpoints();
app.MapChatEndpoints();

app.Run();
