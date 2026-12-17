using System.Text.Json.Serialization;
using GenAI.Labs.Common;
using Microsoft.EntityFrameworkCore;
using SupportAssistant.Api.Ai;
using SupportAssistant.Api.Data;
using SupportAssistant.Api.Endpoints;
using SupportAssistant.Api.Escalation;
using SupportAssistant.Api.Hubs;
using SupportAssistant.Api.Services;

var builder = WebApplication.CreateBuilder(args);

var aiOptions = builder.Configuration.GetSection(AzureOpenAIOptions.SectionName).Get<AzureOpenAIOptions>() ?? new AzureOpenAIOptions();
var escalationOptions = builder.Configuration.GetSection(EscalationOptions.SectionName).Get<EscalationOptions>() ?? new EscalationOptions();

// Data: SQL Server (default) or EF Core in-memory for a zero-setup demo.
var provider = builder.Configuration["Database:Provider"] ?? "SqlServer";
builder.Services.AddDbContext<SupportDbContext>(options =>
{
    if (provider.Equals("InMemory", StringComparison.OrdinalIgnoreCase))
    {
        options.UseInMemoryDatabase("support-assistant");
    }
    else
    {
        var connectionString = builder.Configuration.GetConnectionString("SupportDb")
            ?? throw new InvalidOperationException("ConnectionStrings:SupportDb is required when Database:Provider is SqlServer.");
        options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
    }
});

// AI: Semantic Kernel on Azure OpenAI.
builder.Services.AddAzureOpenAIKernel(aiOptions);
builder.Services.AddScoped<ConversationAnalyzer>();
builder.Services.AddScoped<SupportResponder>();
builder.Services.AddSingleton(escalationOptions);
builder.Services.AddSingleton<EscalationPolicy>();
builder.Services.AddScoped<SupportConversationService>();
builder.Services.AddSingleton<SupportNotifier>();

// Real time.
builder.Services
    .AddSignalR(options => options.EnableDetailedErrors = builder.Environment.IsDevelopment())
    .AddJsonProtocol(json => json.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    // EnsureCreated keeps the lab self-contained; use EF Core migrations in production.
    var db = scope.ServiceProvider.GetRequiredService<SupportDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");
app.MapHub<SupportHub>("/hubs/support");
app.MapSupportEndpoints();

app.Run();
