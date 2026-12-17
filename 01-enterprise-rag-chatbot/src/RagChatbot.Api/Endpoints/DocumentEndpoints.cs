using Microsoft.Extensions.Options;
using RagChatbot.Api.Configuration;
using RagChatbot.Api.Ingestion;
using RagChatbot.Api.Retrieval;

namespace RagChatbot.Api.Endpoints;

public sealed record UploadError(string File, string Error);

public sealed record UploadResult(IReadOnlyList<DocumentInfo> Documents, IReadOnlyList<UploadError> Errors);

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/documents").WithTags("Documents");

        group.MapPost("", UploadAsync)
            .DisableAntiforgery()
            .WithSummary("Upload PDF, Word (.docx), text or markdown files for indexing");

        group.MapGet("", async (IDocumentCatalog catalog, CancellationToken ct) => TypedResults.Ok(await catalog.ListAsync(ct)))
            .WithSummary("List indexed documents");

        group.MapDelete("/{id}", async Task<IResult> (string id, IngestionService ingestion, CancellationToken ct) =>
                await ingestion.DeleteAsync(id, ct) ? TypedResults.NoContent() : TypedResults.NotFound())
            .WithSummary("Remove a document and its chunks from the index");

        return app;
    }

    private static async Task<IResult> UploadAsync(
        IFormFileCollection files,
        IngestionService ingestion,
        IOptions<RagOptions> options,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return TypedResults.BadRequest(new { error = "Attach at least one file using multipart/form-data." });
        }

        var maxBytes = options.Value.MaxUploadMegabytes * 1024L * 1024L;
        var documents = new List<DocumentInfo>();
        var errors = new List<UploadError>();

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file.FileName);
            if (!DocumentTextExtractor.IsSupported(fileName))
            {
                errors.Add(new UploadError(fileName, $"Unsupported type. Allowed: {string.Join(", ", DocumentTextExtractor.SupportedExtensions)}"));
                continue;
            }

            if (file.Length == 0 || file.Length > maxBytes)
            {
                errors.Add(new UploadError(fileName, $"File must be between 1 byte and {options.Value.MaxUploadMegabytes} MB."));
                continue;
            }

            try
            {
                await using var stream = file.OpenReadStream();
                documents.Add(await ingestion.IngestAsync(fileName, stream, cancellationToken));
            }
            catch (DocumentIngestionException ex)
            {
                errors.Add(new UploadError(fileName, ex.Message));
            }
        }

        return TypedResults.Ok(new UploadResult(documents, errors));
    }
}
