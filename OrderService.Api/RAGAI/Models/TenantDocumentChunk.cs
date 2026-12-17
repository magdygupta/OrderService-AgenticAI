using Microsoft.Extensions.VectorData;

namespace OrderService.Api.RAGAI.Models;

public sealed class TenantDocumentChunk
{
    // Unique key per chunk, e.g., "{DocumentId}_chunk_{ChunkIndex}"
    [VectorStoreKey]
    public string ChunkId { get; set; } = string.Empty;

    // Metadata from Tenant & TenantDocumentDetail (IsIndexed = true enables fast pre-filtering)
    [VectorStoreData(IsIndexed = true)]
    public string TenantId { get; set; } = string.Empty;

    [VectorStoreData(IsIndexed = true)]
    public string TenantName { get; set; } = string.Empty;

    [VectorStoreData(IsIndexed = true)]
    public string DocumentId { get; set; } = string.Empty;

    [VectorStoreData]
    public string DocumentName { get; set; } = string.Empty;
    [VectorStoreData(IsIndexed = true)]
    public DateTimeOffset Period { get; set; } = DateTimeOffset.MinValue;

    [VectorStoreData(IsIndexed = true)]
    public string DocumentType { get; set; } = string.Empty; // e.g., "LeaseAgreement", "Addendum", "IndexationNotice"

    [VectorStoreData]
    public int ChunkIndex { get; set; }

    // The actual paragraph text returned to the LLM as grounded context
    [VectorStoreData(IsFullTextIndexed = true)]
    public string Content { get; set; } = string.Empty;

    // Vector embedding (768 dimensions for Gemini embedding model)
    [VectorStoreVector(dimensions: 768, DistanceFunction = DistanceFunction.CosineSimilarity)]
    public ReadOnlyMemory<float> Embedding { get; set; }
}
