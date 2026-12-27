namespace EtsyMarketPlace.Application.Mcp.Media;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

public sealed class McpMediaOptions
{
    public const string SectionName = "McpMedia";

    public string StorageDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "EtsyMarketPlace",
        "mcp-media");

    public string? PublicBaseUrl { get; set; }

    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024; // 10 MB

    public int MaxFilesPerRequest { get; set; } = 10;

    public int RetentionHours { get; set; } = 24;
}

public sealed record McpStagedImageInput(
    string FileName,
    string ContentType,
    byte[] Data,
    int Rank);

public sealed record McpStagedImageDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("rank")] int Rank,
    [property: JsonPropertyName("contentType")] string ContentType,
    [property: JsonPropertyName("sizeBytes")] long SizeBytes,
    [property: JsonPropertyName("exifStripped")] bool ExifStripped,
    [property: JsonPropertyName("expiresAtUtc")] DateTimeOffset ExpiresAtUtc);

public sealed record McpMediaBatchResult(
    bool Succeeded,
    IReadOnlyList<McpStagedImageDto> Items,
    IReadOnlyList<string> Warnings,
    string? ErrorMessage = null);

public sealed record McpStoredMediaFile(
    Stream Content,
    string ContentType,
    string FileName);

public interface IMcpMediaStorage
{
    Task SaveAsync(string fileName, byte[] data, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string fileName, CancellationToken cancellationToken = default);
    Task<int> PruneExpiredAsync(TimeSpan maxAge, CancellationToken cancellationToken = default);
}

public interface IMcpMediaStagingService
{
    Task<McpMediaBatchResult> StageImagesAsync(
        IReadOnlyList<McpStagedImageInput> inputs,
        string publicBaseUrl,
        CancellationToken cancellationToken = default);

    Task<McpStoredMediaFile?> GetImageAsync(
        string fileName,
        CancellationToken cancellationToken = default);
}
