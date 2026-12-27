namespace EtsyMarketPlace.Application.Mcp.Media;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.ShopVault.Interfaces;

public sealed class McpMediaStagingService : IMcpMediaStagingService
{
    private static readonly Regex ValidStoredFileNameRegex = new(
        @"^[a-f0-9]{32}\.(jpg|jpeg|png|webp)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, (string Ext, string Mime)> AllowedByExtension =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = ("jpg", "image/jpeg"),
            [".jpeg"] = ("jpg", "image/jpeg"),
            [".png"] = ("png", "image/png"),
            [".webp"] = ("webp", "image/webp")
        };

    private static readonly Dictionary<string, (string Ext, string Mime)> AllowedByMime =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = ("jpg", "image/jpeg"),
            ["image/jpg"] = ("jpg", "image/jpeg"),
            ["image/png"] = ("png", "image/png"),
            ["image/webp"] = ("webp", "image/webp")
        };

    private readonly IMcpMediaStorage _storage;
    private readonly IExifStripper? _exifStripper;
    private readonly McpMediaOptions _options;

    public McpMediaStagingService(
        IMcpMediaStorage storage,
        McpMediaOptions options,
        IExifStripper? exifStripper = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _options = options ?? new McpMediaOptions();
        _exifStripper = exifStripper;
    }

    public async Task<McpMediaBatchResult> StageImagesAsync(
        IReadOnlyList<McpStagedImageInput> inputs,
        string publicBaseUrl,
        CancellationToken cancellationToken = default)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return new McpMediaBatchResult(false, Array.Empty<McpStagedImageDto>(), Array.Empty<string>(), "En az bir görsel gönderilmelidir.");
        }

        var maxFiles = Math.Clamp(_options.MaxFilesPerRequest, 1, 20);
        if (inputs.Count > maxFiles)
        {
            return new McpMediaBatchResult(false, Array.Empty<McpStagedImageDto>(), Array.Empty<string>(), $"Tek seferde en fazla {maxFiles} görsel yüklenebilir.");
        }

        var maxBytes = _options.MaxFileSizeBytes > 0 ? _options.MaxFileSizeBytes : 10 * 1024 * 1024;
        var retention = TimeSpan.FromHours(Math.Clamp(_options.RetentionHours, 1, 168));
        await _storage.PruneExpiredAsync(retention, cancellationToken);

        var resolvedBase = ResolveBaseUrl(publicBaseUrl);
        var items = new List<McpStagedImageDto>(inputs.Count);
        var warnings = new List<string>();
        var expiresAtUtc = DateTimeOffset.UtcNow.Add(retention);

        for (int i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            if (input.Data is null || input.Data.Length == 0)
            {
                return new McpMediaBatchResult(false, Array.Empty<McpStagedImageDto>(), warnings, $"Görsel boş: {input.FileName}");
            }

            if (input.Data.Length > maxBytes)
            {
                return new McpMediaBatchResult(
                    false,
                    Array.Empty<McpStagedImageDto>(),
                    warnings,
                    $"Görsel boyutu limiti aştı ({input.FileName}). Maksimum: {maxBytes / (1024 * 1024)} MB.");
            }

            var resolvedFormat = ResolveAllowedFormat(input.FileName, input.ContentType);
            if (resolvedFormat is null)
            {
                return new McpMediaBatchResult(
                    false,
                    Array.Empty<McpStagedImageDto>(),
                    warnings,
                    $"Desteklenmeyen dosya türü: {input.FileName}. Yalnızca JPG, PNG veya WEBP kabul edilir.");
            }

            var (ext, mime) = resolvedFormat.Value;
            var processedBytes = input.Data;
            var exifStripped = false;

            if (_exifStripper is not null)
            {
                try
                {
                    var sanitized = _exifStripper.ProcessImage(input.Data, stripExif: true, permutateHash: true);
                    if (sanitized is { Length: > 0 })
                    {
                        processedBytes = sanitized;
                        exifStripped = true;
                    }
                }
                catch
                {
                    warnings.Add($"{input.FileName}: EXIF/pHash temizliği atlandı (orijinal dosya yüklendi).");
                }
            }

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            var storedFileName = $"{token}.{ext}";

            await _storage.SaveAsync(storedFileName, processedBytes, cancellationToken);

            var rank = input.Rank > 0 ? input.Rank : i + 1;
            var url = $"{resolvedBase}/api/v1/etsy/mcp/media/{storedFileName}";

            items.Add(new McpStagedImageDto(
                Id: token,
                FileName: storedFileName,
                Url: url,
                Rank: rank,
                ContentType: mime,
                SizeBytes: processedBytes.Length,
                ExifStripped: exifStripped,
                ExpiresAtUtc: expiresAtUtc));
        }

        return new McpMediaBatchResult(true, items, warnings);
    }

    public async Task<McpStoredMediaFile?> GetImageAsync(
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        var normalized = fileName.Trim().ToLowerInvariant();
        if (!ValidStoredFileNameRegex.IsMatch(normalized))
            return null;

        var stream = await _storage.OpenReadAsync(normalized, cancellationToken);
        if (stream is null)
            return null;

        var ext = Path.GetExtension(normalized);
        var contentType = AllowedByExtension.TryGetValue(ext, out var format)
            ? format.Mime
            : "application/octet-stream";

        return new McpStoredMediaFile(stream, contentType, normalized);
    }

    public static bool IsValidStoredFileName(string? fileName)
    {
        return !string.IsNullOrWhiteSpace(fileName)
               && ValidStoredFileNameRegex.IsMatch(fileName.Trim().ToLowerInvariant());
    }

    private string ResolveBaseUrl(string requestBaseUrl)
    {
        var configured = _options.PublicBaseUrl?.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        return (requestBaseUrl ?? string.Empty).Trim().TrimEnd('/');
    }

    private static (string Ext, string Mime)? ResolveAllowedFormat(string? fileName, string? contentType)
    {
        if (!string.IsNullOrWhiteSpace(contentType) &&
            AllowedByMime.TryGetValue(contentType.Trim(), out var byMime))
        {
            return byMime;
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName.Trim());
            if (!string.IsNullOrWhiteSpace(ext) && AllowedByExtension.TryGetValue(ext, out var byExt))
            {
                return byExt;
            }
        }

        return null;
    }
}
