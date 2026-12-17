using System.Data;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI;

public sealed partial class PiiMaskingService(
    InMemoryOrderDatabase database,
    IHttpContextAccessor httpContextAccessor,
    IConfiguration configuration)
{
    private static readonly HashSet<string> PrivilegedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "ComplianceOfficer",
        "Admin"
    };

    // Discovered dynamically at startup from DDL comments:
    // Key = "TableName.ColumnName", Value = "email" | "words" | "partial(0,4)" | "redact(ADDRESS)" | "hash"
    private readonly IReadOnlyDictionary<string, string> _piiCatalog = database.GetPiiColumnCatalog();

    // Secret key used for deterministic HMAC pseudonymization ("hash" primitive)
    private readonly byte[] _pseudonymKey = Encoding.UTF8.GetBytes(
        configuration["Security:PiiHashKey"] ?? "dev-local-pii-pseudonym-salt-2026");

    public bool IsCurrentOperatorPrivileged()
    {
        var role = httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.Role);
        return !string.IsNullOrWhiteSpace(role) && PrivilegedRoles.Contains(role);
    }

    /// <summary>
    /// Reads rows from a SqliteDataReader and masks PII columns based on underlying
    /// BaseTableName.BaseColumnName metadata—preventing SQL 'AS' aliases from bypassing redaction.
    /// </summary>
    public async Task<List<Dictionary<string, object?>>> ReadAndMaskRowsAsync(SqliteDataReader reader)
    {
        var maskEnabled = !IsCurrentOperatorPrivileged() && _piiCatalog.Count > 0;
        var columnMaskSpecs = new string?[reader.FieldCount];

        if (maskEnabled)
        {
            var schemaTable = await reader.GetSchemaTableAsync();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                var baseTable = schemaTable?.Rows[i]["BaseTableName"]?.ToString();
                var baseColumn = schemaTable?.Rows[i]["BaseColumnName"]?.ToString();

                if (!string.IsNullOrWhiteSpace(baseTable) &&
                    !string.IsNullOrWhiteSpace(baseColumn) &&
                    _piiCatalog.TryGetValue($"{baseTable}.{baseColumn}", out var spec))
                {
                    columnMaskSpecs[i] = spec;
                }
            }
        }

        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                var outputColumnName = reader.GetName(i);
                if (reader.IsDBNull(i))
                {
                    row[outputColumnName] = null;
                    continue;
                }

                var val = reader.GetValue(i);
                if (maskEnabled && val is string strVal)
                {
                    val = columnMaskSpecs[i] is not null
                        ? ApplyMask(strVal, columnMaskSpecs[i]!)
                        : ScrubUnstructuredText(strVal);
                }

                row[outputColumnName] = val;
            }
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>
    /// Generic DTO masker: clones any C# record/class and masks string properties
    /// annotated with [PiiField("TableName.ColumnName")] using the DDL metadata rule.
    /// </summary>
    public T? MaskDto<T>(T? dto) where T : class
    {
        if (dto is null || IsCurrentOperatorPrivileged() || _piiCatalog.Count == 0)
            return dto;

        var cloneMethod = typeof(T).GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance);
        if (cloneMethod?.Invoke(dto, null) is not T clone)
            return dto;

        foreach (var prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attr = prop.GetCustomAttribute<PiiFieldAttribute>();
            if (attr is null || prop.PropertyType != typeof(string) || !prop.CanWrite)
                continue;

            if (prop.GetValue(clone) is string rawVal &&
                _piiCatalog.TryGetValue(attr.CatalogKey, out var spec))
            {
                prop.SetValue(clone, ApplyMask(rawVal, spec));
            }
        }

        return clone;
    }

    /// <summary>
    /// Fallback regex scrubber for unstructured text fields (e.g., notes, reasons, or concatenated SQL strings).
    /// </summary>
    public string ScrubUnstructuredText(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || IsCurrentOperatorPrivileged())
            return input;

        var scrubbed = EmailRegex().Replace(input, m => ApplyMask(m.Value, "email"));
        return PhoneRegex().Replace(scrubbed, m => ApplyMask(m.Value, "partial(0,4)"));
    }

    public string ApplyMask(string value, string spec)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value;

        var trimmedSpec = spec.Trim();

        // 1. Parameterized partial(prefix,suffix) -> e.g., partial(0,4) or partial(3,0)
        if (trimmedSpec.StartsWith("partial(", StringComparison.OrdinalIgnoreCase) && trimmedSpec.EndsWith(')'))
        {
            var args = trimmedSpec[8..^1].Split(',');
            if (args.Length == 2 &&
                int.TryParse(args[0].Trim(), out var prefixLen) &&
                int.TryParse(args[1].Trim(), out var suffixLen))
            {
                return MaskPartial(value, prefixLen, suffixLen);
            }
        }

        // 2. Parameterized redact(LABEL) -> e.g., redact(ADDRESS) or redact(NOTE)
        if (trimmedSpec.StartsWith("redact(", StringComparison.OrdinalIgnoreCase) && trimmedSpec.EndsWith(')'))
        {
            var label = trimmedSpec[7..^1].Trim().ToUpperInvariant();
            return $"[REDACTED {label}]";
        }

        // 3. Universal primitives
        return trimmedSpec.ToLowerInvariant() switch
        {
            "email" => MaskEmail(value),
            "words" => MaskWords(value),
            "hash" => ComputePseudonymToken(value),
            "redact" => "[REDACTED]",
            _ => "[REDACTED]"
        };
    }

    private static string MaskEmail(string email)
    {
        if (!email.Contains('@'))
            return "***@***";

        return EmailRegex().Replace(email, m =>
        {
            var addr = m.Value;
            var atIdx = addr.IndexOf('@');
            return atIdx <= 0 ? "***@***" : $"{addr[0]}***{addr[atIdx..]}";
        });
    }


    private static string MaskWords(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(w => w.Length > 1 ? $"{w[0]}***" : "*"));
    }

    private static string MaskPartial(string value, int prefixLen, int suffixLen)
    {
        if (prefixLen < 0) prefixLen = 0;
        if (suffixLen < 0) suffixLen = 0;

        if (prefixLen + suffixLen >= value.Length)
            return new string('*', value.Length);

        var prefix = prefixLen > 0 ? value[..prefixLen] : string.Empty;
        var suffix = suffixLen > 0 ? value[^suffixLen..] : string.Empty;
        var maskedLength = value.Length - prefixLen - suffixLen;

        return $"{prefix}{new string('*', maskedLength)}{suffix}";
    }

    private string ComputePseudonymToken(string value)
    {
        var normalized = Encoding.UTF8.GetBytes(value.Trim().ToLowerInvariant());
        var hashBytes = HMACSHA256.HashData(_pseudonymKey, normalized);
        return $"TOK-{Convert.ToHexString(hashBytes)[..8]}";
    }

    [GeneratedRegex(@"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}", RegexOptions.Compiled)]
    private static partial Regex EmailRegex();

    // Matches international (+45 12 34 56 78, +91-9876543210) and standard local ((555) 123-4567, 555-123-4567) phone numbers,
    // while excluding ISO dates (YYYY-MM-DD / DD-MM-YYYY) and multi-segment unit codes (5-106-11-2).
    [GeneratedRegex(
        @"(?<![\w\-])(?!\d{4}-\d{2}-\d{2}(?![\d\-]))(?!\d{2}-\d{2}-\d{4}(?![\d\-]))(?!\d{1,2}-\d{2,4}-\d{1,4}-\d{1,4}(?![\d\-]))(?:\+\d{1,3}[\s\-]?)?(?:\(\d{2,4}\)[\s\-]?|\d{2,4}[\s\-])\d{2,4}[\s\-]?\d{2,6}(?![\w\-])",
        RegexOptions.Compiled)]
    private static partial Regex PhoneRegex();
}