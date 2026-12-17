using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel;
using OrderService.Api.AgenticAI;
using OrderService.Api.RAGAI.Models;

namespace OrderService.Api.RAGAI.Plugins;

public sealed class TenantRagPlugin(
    VectorStoreCollection<string, TenantDocumentChunk> collection,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    PiiMaskingService maskingService)
{
    [KernelFunction("search_tenant_documents")]
    [Description(
        "Searches a specific tenant's indexed PDF documents (LeaseContract, Indexation notices, RentInvoice) " +
        "for clauses, terms, indexation calculations, or invoice details. Provide tenantId and/or tenantName.")]
    public async Task<string> SearchTenantDocumentsAsync(
        [Description("The specific question or clause to search for, e.g. 'termination notice period', 'indexation calculation 2026', or 'heating charges'.")]
        string query,

        [Description("Exact TenantId if known, e.g. '5-106-11-2'.")]
        string? tenantId = null,

        [Description("Exact TenantName if TenantId is not provided, e.g. 'SOS ejendomme 3 ApS'.")]
        string? tenantName = null,

        [Description("Optional filter by DocumentType: 'LeaseContract', 'Indexation', or 'RentInvoice'. Leave empty to search all document types.")]
        string? documentType = null,

        [Description("Optional period date filter in 'dd-MM-yyyy' or 'yyyy-MM-dd' format (e.g. '01-04-2026') to match a specific invoice or indexation period.")]
        string? periodDate = null,

        [Description("Number of top matching chunks to retrieve (default 5, max 10).")]
        int topK = 5,

        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantId) && string.IsNullOrWhiteSpace(tenantName))
            return "Error: Either tenantId or tenantName is required to search tenant documents.";

        if (string.IsNullOrWhiteSpace(query))
            return "Error: Search query cannot be empty.";

        topK = Math.Clamp(topK, 1, 10);

        // 1. Generate 768-dim query vector using Gemini
        var queryEmbedding = await embeddingGenerator.GenerateVectorAsync(query, cancellationToken: ct);

        // 2. Build metadata filter locked to TenantId / TenantName (+ optional DocumentType / Period)
        var filter = BuildFilter(tenantId, tenantName, documentType, periodDate);

        var searchOptions = new VectorSearchOptions<TenantDocumentChunk>
        {
            Filter = filter,
            IncludeVectors = false
        };

        // 3. Execute vector similarity search in Azure AI Search
        var results = new List<VectorSearchResult<TenantDocumentChunk>>();
        await foreach (var item in collection.SearchAsync(queryEmbedding, topK, searchOptions, ct))
        {
            results.Add(item);
        }

        if (results.Count == 0)
        {
            var targetLabel = !string.IsNullOrWhiteSpace(tenantId) ? $"TenantId '{tenantId}'" : $"TenantName '{tenantName}'";
            return $"No matching document excerpts found for {targetLabel}" +
                   (string.IsNullOrWhiteSpace(documentType) ? "." : $" with DocumentType '{documentType}'.");
        }

        // 4. Format grounded excerpts with RBAC-aware PII scrubbing and full citation metadata
        var sb = new StringBuilder();
        var first = results[0].Record;
        sb.AppendLine($"Found {results.Count} relevant document excerpt(s) for Tenant '{first.TenantName}' ({first.TenantId}):");
        sb.AppendLine();

        for (int i = 0; i < results.Count; i++)
        {
            var chunk = results[i].Record;
            var score = results[i].Score?.ToString("F3") ?? "N/A";
            var periodStr = chunk.Period == DateTimeOffset.MinValue
                ? "N/A"
                : chunk.Period.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

            // Scrub emails/phone numbers in PDF text for non-privileged operators
            var safeContent = maskingService.ScrubUnstructuredText(chunk.Content);

            sb.AppendLine($"--- Excerpt {i + 1} [Score: {score}] ---");
            sb.AppendLine($"Source: {chunk.DocumentName} (DocId: {chunk.DocumentId}, Type: {chunk.DocumentType}, Period: {periodStr}, Chunk: {chunk.ChunkIndex})");
            sb.AppendLine("<document_excerpt>");
            sb.AppendLine(safeContent);
            sb.AppendLine("</document_excerpt>");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static Expression<Func<TenantDocumentChunk, bool>> BuildFilter(
        string? tenantId,
        string? tenantName,
        string? documentType,
        string? periodDate)
    {
        bool hasId = !string.IsNullOrWhiteSpace(tenantId);
        bool hasName = !string.IsNullOrWhiteSpace(tenantName);
        bool hasDocType = !string.IsNullOrWhiteSpace(documentType);
        bool hasPeriod = TryParsePeriod(periodDate, out var parsedPeriod);

        var cleanId = tenantId?.Trim() ?? string.Empty;
        var cleanName = tenantName?.Trim() ?? string.Empty;
        var cleanDocType = documentType?.Trim() ?? string.Empty;

        if (hasId)
        {
            return (hasDocType, hasPeriod) switch
            {
                (true, true) => c => c.TenantId == cleanId && c.DocumentType == cleanDocType && c.Period == parsedPeriod,
                (true, false) => c => c.TenantId == cleanId && c.DocumentType == cleanDocType,
                (false, true) => c => c.TenantId == cleanId && c.Period == parsedPeriod,
                _ => c => c.TenantId == cleanId
            };
        }

        return (hasDocType, hasPeriod) switch
        {
            (true, true) => c => c.TenantName == cleanName && c.DocumentType == cleanDocType && c.Period == parsedPeriod,
            (true, false) => c => c.TenantName == cleanName && c.DocumentType == cleanDocType,
            (false, true) => c => c.TenantName == cleanName && c.Period == parsedPeriod,
            _ => c => c.TenantName == cleanName
        };
    }

    private static bool TryParsePeriod(string? input, out DateTimeOffset period)
    {
        period = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        string[] formats = ["dd-MM-yyyy", "yyyy-MM-dd", "d-M-yyyy"];
        if (DateTime.TryParseExact(input.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
        {
            period = new DateTimeOffset(DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc));
            return true;
        }

        return false;
    }
}
