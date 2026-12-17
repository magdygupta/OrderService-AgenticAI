using Azure.Search.Documents.Indexes;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.RAGAI.Services;

namespace OrderService.Api.Endpoints;

public static class RagEndpoints
{
    public static IEndpointRouteBuilder MapRagEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/rag/ingest-from-db", async (
            InMemoryOrderDatabase db,
            TenantDocumentIngestionService ingestionService,
            CancellationToken ct) =>
        {
            var tenants = (await db.GetAllTenantsAsync())
                .ToDictionary(t => t.TenantId, StringComparer.OrdinalIgnoreCase);
            var docs = await db.GetAllTenantDocumentsAsync();

            var results = new List<object>();
            foreach (var doc in docs)
            {
                if (!tenants.TryGetValue(doc.TenantId, out var tenant))
                {
                    results.Add(new { doc.DocumentId, Status = "Skipped - Tenant not found" });
                    continue;
                }

                var fullPath = Path.Combine(doc.FtpPath, doc.DocumentUniqueName);
                if (!File.Exists(fullPath))
                {
                    results.Add(new { doc.DocumentId, File = fullPath, Status = "File not found on disk" });
                    continue;
                }

                var chunks = await ingestionService.IngestFileAsync(tenant, doc, fullPath, ct);
                results.Add(new
                {
                    doc.DocumentId,
                    doc.DocumentType,
                    File = doc.DocumentUniqueName,
                    ChunksIndexed = chunks
                });
            }
            return Results.Ok(new { Message = "Database document ingestion complete.", Results = results });
        }).RequireAuthorization();

        endpoints.MapDelete("/api/rag/reset-index", async (
            SearchIndexClient indexClient,
            CancellationToken ct) =>
        {
            await indexClient.DeleteIndexAsync("tenant-documents", ct);
            return Results.Ok(new { Message = "Index 'tenant-documents' deleted. Run /api/rag/ingest-from-db to recreate and populate." });
        }).RequireAuthorization("CanManagePolicies");

        return endpoints;
    }
}
