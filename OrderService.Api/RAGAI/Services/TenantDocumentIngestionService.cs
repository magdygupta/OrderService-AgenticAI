using System.ClientModel;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using OrderService.Api.RAGAI.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace OrderService.Api.RAGAI.Services;

public sealed partial class TenantDocumentIngestionService(
    VectorStoreCollection<string, TenantDocumentChunk> collection,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    ILogger<TenantDocumentIngestionService> logger)
{
    private const int MaxChunkChars = 1500;
    private const int OverlapChars = 200;
    private const int EmbeddingBatchSize = 25; // 4 batches * 25 = 100 RPM Free Tier cap
    private const int MaxRetriesPerBatch = 4;

    /// <summary>
    /// Ingests a PDF or text file from a local path (or downloaded FTP temp file) into Azure AI Search.
    /// </summary>
    public async Task<int> IngestFileAsync(
        TenantRecord tenant,
        TenantDocumentDetailRecord docDetail,
        string localFilePath,
        CancellationToken ct = default)
    {
        if (!File.Exists(localFilePath))
            throw new FileNotFoundException($"Tenant document not found at '{localFilePath}'.", localFilePath);

        var extension = Path.GetExtension(localFilePath).ToLowerInvariant();
        string extractedText = extension switch
        {
            ".pdf" => ExtractTextFromPdf(localFilePath),
            ".txt" or ".md" => await File.ReadAllTextAsync(localFilePath, ct),
            _ => throw new NotSupportedException($"Unsupported file format '{extension}'. Supported formats: .pdf, .txt, .md")
        };

        return await IngestTextAsync(tenant, docDetail, extractedText, ct);
    }

    /// <summary>
    /// Chunks extracted text, generates Gemini embeddings with Free-Tier rate-limit handling, and upserts into Azure AI Search.
    /// </summary>
    public async Task<int> IngestTextAsync(
        TenantRecord tenant,
        TenantDocumentDetailRecord docDetail,
        string rawText,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            logger.LogWarning("Skipping empty document {DocumentId} ({DocumentName}).", docDetail.DocumentId, docDetail.DocumentName);
            return 0;
        }

        // Creates the 'tenant-documents' index in Azure AI Search if it does not exist yet
        await collection.EnsureCollectionExistsAsync(ct);

        var textChunks = ChunkTextWithOverlap(rawText, MaxChunkChars, OverlapChars);
        if (textChunks.Count == 0)
            return 0;

        var batches = textChunks.Chunk(EmbeddingBatchSize).ToList();
        var allEmbeddings = new List<Embedding<float>>(textChunks.Count);

        for (int b = 0; b < batches.Count; b++)
        {
            var batch = batches[b];
            var batchEmbeddings = await GenerateBatchWithRetryAsync(batch, docDetail, b + 1, batches.Count, ct);
            allEmbeddings.AddRange(batchEmbeddings);

            // Pace subsequent batches (~16s per 25 chunks = ~93 chunks/min, staying under 100 RPM)
            if (b < batches.Count - 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(16), ct);
            }
        }

        var records = new List<TenantDocumentChunk>(textChunks.Count);
        for (int i = 0; i < textChunks.Count; i++)
        {
            records.Add(new TenantDocumentChunk
            {
                ChunkId = $"{SanitizeKey(docDetail.DocumentId)}_chunk_{i}",
                TenantId = tenant.TenantId,
                TenantName = tenant.TenantName,
                DocumentId = docDetail.DocumentId,
                DocumentName = docDetail.DocumentName,
                DocumentType = docDetail.DocumentType,
                Period = docDetail.Period,
                ChunkIndex = i,
                Content = textChunks[i],
                Embedding = allEmbeddings[i].Vector
            });
        }

        await collection.UpsertAsync(records, ct);

        logger.LogInformation(
            "Ingested {ChunkCount} chunks for Tenant '{TenantName}' ({TenantId}) from '{DocumentName}'.",
            records.Count, tenant.TenantName, tenant.TenantId, docDetail.DocumentName);

        return records.Count;
    }

    private async Task<GeneratedEmbeddings<Embedding<float>>> GenerateBatchWithRetryAsync(
        string[] batch,
        TenantDocumentDetailRecord docDetail,
        int batchNumber,
        int totalBatches,
        CancellationToken ct)
    {
        for (int attempt = 1; attempt <= MaxRetriesPerBatch; attempt++)
        {
            try
            {
                return await embeddingGenerator.GenerateAsync(batch, cancellationToken: ct);
            }
            catch (ClientResultException ex) when (ex.Status == 429 && attempt < MaxRetriesPerBatch)
            {
                var rawError = ex.GetRawResponse()?.Content?.ToString() ?? string.Empty;
                var delay = ParseRetryDelay(rawError);

                logger.LogWarning(
                    "Rate limit (429) hit on '{DocumentName}' batch {Batch}/{Total} (attempt {Attempt}/{Max}). Waiting {DelaySeconds}s before retrying...",
                    docDetail.DocumentName, batchNumber, totalBatches, attempt, MaxRetriesPerBatch, delay.TotalSeconds);

                await Task.Delay(delay, ct);
            }
            catch (ClientResultException ex)
            {
                var rawError = ex.GetRawResponse()?.Content?.ToString() ?? ex.Message;
                logger.LogError(ex, "Gemini embedding request failed for {DocumentId}: {RawError}", docDetail.DocumentId, rawError);
                throw new InvalidOperationException($"Embedding API error ({ex.Status}) for '{docDetail.DocumentName}': {rawError}", ex);
            }
        }

        throw new InvalidOperationException($"Exceeded max retries for '{docDetail.DocumentName}' due to rate limits.");
    }

    private static TimeSpan ParseRetryDelay(string rawError)
    {
        // Matches e.g. "retryDelay": "24s" or "Please retry in 24.26s"
        var match = RetrySecondsRegex().Match(rawError);
        if (match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
        {
            return TimeSpan.FromSeconds(Math.Ceiling(seconds) + 2); // +2s buffer
        }

        return TimeSpan.FromSeconds(35);
    }

    private static string ExtractTextFromPdf(string filePath)
    {
        var sb = new StringBuilder();
        using var pdf = PdfDocument.Open(filePath);

        foreach (var page in pdf.GetPages())
        {
            var pageText = ContentOrderTextExtractor.GetText(page);
            if (!string.IsNullOrWhiteSpace(pageText))
            {
                sb.AppendLine($"[Page {page.Number}]");
                sb.AppendLine(pageText.Trim());
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private static List<string> ChunkTextWithOverlap(string text, int maxChunkSize, int overlapSize)
    {
        var normalized = text.Replace("\r\n", "\n").Trim();
        var chunks = new List<string>();
        int start = 0;

        while (start < normalized.Length)
        {
            int length = Math.Min(maxChunkSize, normalized.Length - start);

            if (start + length < normalized.Length)
            {
                int lastParagraph = normalized.LastIndexOf("\n\n", start + length, length);
                int lastPeriod = normalized.LastIndexOf(". ", start + length, length);
                int breakPoint = Math.Max(lastParagraph, lastPeriod);

                if (breakPoint > start + (maxChunkSize / 2))
                {
                    length = (breakPoint - start) + 1;
                }
            }

            var chunk = normalized.Substring(start, length).Trim();
            if (!string.IsNullOrWhiteSpace(chunk))
            {
                chunks.Add(chunk);
            }

            if (start + length >= normalized.Length)
                break;

            start += Math.Max(1, length - overlapSize);
        }

        return chunks;
    }

    private static string SanitizeKey(string key) =>
        new string(key.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '=' ? c : '_').ToArray());

    [GeneratedRegex(@"retry(?:Delay""\s*:\s*""|\s+in\s+)(\d+(?:\.\d+)?)s", RegexOptions.IgnoreCase)]
    private static partial Regex RetrySecondsRegex();
}
