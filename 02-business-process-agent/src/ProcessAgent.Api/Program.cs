using System.Text.Json.Serialization;
using GenAI.Labs.Common;
using Microsoft.SemanticKernel;
using ProcessAgent.Api.Agent;
using ProcessAgent.Api.Approvals;
using ProcessAgent.Api.Auditing;
using ProcessAgent.Api.Endpoints;
using ProcessAgent.Api.Erp;
using ProcessAgent.Api.Plugins;

var builder = WebApplication.CreateBuilder(args);

var aiOptions = builder.Configuration.GetSection(AzureOpenAIOptions.SectionName).Get<AzureOpenAIOptions>() ?? new AzureOpenAIOptions();
builder.Services.Configure<ApprovalOptions>(builder.Configuration.GetSection(ApprovalOptions.SectionName));

// Downstream line-of-business REST API with retries, timeouts and a circuit breaker.
var erpBaseUrl = builder.Configuration["Erp:BaseUrl"] ?? "http://localhost:5100/";
builder.Services
    .AddHttpClient(ErpApiClient.HttpClientName, client => client.BaseAddress = new Uri(erpBaseUrl.TrimEnd('/') + "/"))
    .AddStandardResilienceHandler();
builder.Services.AddSingleton<ErpApiClient>();

// Guardrails and state.
builder.Services.AddSingleton<ApprovalPolicy>();
builder.Services.AddSingleton<ApprovalStore>();
builder.Services.AddSingleton<AuditLog>();
builder.Services.AddSingleton<ConversationStore>();

// Semantic Kernel: Azure OpenAI chat + tools (plugins) + filters (audit outermost, then approval).
var kernelBuilder = builder.Services.AddAzureOpenAIKernel(aiOptions);
kernelBuilder.Plugins.AddFromType<CustomerPlugin>("Customers");
kernelBuilder.Plugins.AddFromType<OrderPlugin>("Orders");
kernelBuilder.Plugins.AddFromType<CommunicationPlugin>("Communications");
builder.Services.AddSingleton<IFunctionInvocationFilter, AuditFilter>();
builder.Services.AddSingleton<IFunctionInvocationFilter, ApprovalFilter>();

builder.Services.AddScoped<BusinessProcessAgent>();
builder.Services.AddScoped<ApprovalService>();

builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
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
app.MapAgentEndpoints();

app.Run();
