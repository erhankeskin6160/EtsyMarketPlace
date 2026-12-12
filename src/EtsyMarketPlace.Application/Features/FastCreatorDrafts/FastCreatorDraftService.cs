using System.Text.Json;
using EtsyMarketPlace.Application.Auth;

namespace EtsyMarketPlace.Application.Features.FastCreatorDrafts;

public sealed class FastCreatorDraftService(
    IFastCreatorDraftRepository repository,
    ICurrentUserAccessor currentUser)
{
    public const int MaxDraftIdLength = 80;
    public const int MaxDraftNameLength = 256;
    public const int MaxDraftJsonLength = 2 * 1024 * 1024;
    public const int MaxImagesPerDraft = 10;
    public const int MaxImageBytes = 15 * 1024 * 1024;
    public const int MaxTotalImageBytes = 40 * 1024 * 1024;

    private static readonly HashSet<string> SupportedImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/gif",
        "image/webp"
    };

    public Task<IReadOnlyList<FastCreatorDraftSummary>> GetSummariesAsync(CancellationToken cancellationToken = default) =>
        repository.GetSummariesAsync(GetUserId(), cancellationToken);

    public Task<FastCreatorDraftDetail?> GetAsync(string draftId, CancellationToken cancellationToken = default)
    {
        ValidateDraftId(draftId);
        return repository.GetAsync(GetUserId(), draftId, cancellationToken);
    }

    public async Task<FastCreatorDraftSummary> SaveAsync(
        string draftId,
        SaveFastCreatorDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateDraftId(draftId);
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxDraftNameLength)
            throw new FastCreatorDraftValidationException($"Taslak adı 1-{MaxDraftNameLength} karakter arasında olmalıdır.");

        if (string.IsNullOrWhiteSpace(request.DraftJson) || request.DraftJson.Length > MaxDraftJsonLength)
            throw new FastCreatorDraftValidationException("Taslak içeriği boş veya izin verilen boyutu aşıyor.");

        var referencedImageIds = GetReferencedImageIds(request.DraftJson);
        if (referencedImageIds.Count > MaxImagesPerDraft)
            throw new FastCreatorDraftValidationException($"Bir taslak en fazla {MaxImagesPerDraft} görsel içerebilir.");

        var uploads = request.Images ?? [];
        if (uploads.Count > MaxImagesPerDraft)
            throw new FastCreatorDraftValidationException($"Bir istekte en fazla {MaxImagesPerDraft} görsel yüklenebilir.");

        var uploadedIds = new HashSet<string>(StringComparer.Ordinal);
        var imageWrites = new List<FastCreatorDraftImageWrite>(uploads.Count);
        var totalBytes = 0;
        foreach (var upload in uploads)
        {
            if (upload is null)
                throw new FastCreatorDraftValidationException("Görsel kaydı geçersiz.");
            if (string.IsNullOrWhiteSpace(upload.ImageId) || upload.ImageId.Length > MaxDraftIdLength)
                throw new FastCreatorDraftValidationException("Görsel kimliği geçersiz.");
            if (!referencedImageIds.Contains(upload.ImageId))
                throw new FastCreatorDraftValidationException("Yüklenen görsel taslak içeriğinde bulunmuyor.");
            if (!uploadedIds.Add(upload.ImageId))
                throw new FastCreatorDraftValidationException("Aynı görsel birden fazla kez gönderildi.");
            if (!SupportedImageTypes.Contains(upload.ContentType))
                throw new FastCreatorDraftValidationException("Yalnızca JPEG, PNG, GIF ve WebP görselleri desteklenir.");
            if (string.IsNullOrWhiteSpace(upload.Base64Data))
                throw new FastCreatorDraftValidationException("Görsel verisi boş.");

            byte[] data;
            try
            {
                data = Convert.FromBase64String(upload.Base64Data);
            }
            catch (FormatException)
            {
                throw new FastCreatorDraftValidationException("Görsel verisi geçerli Base64 biçiminde değil.");
            }

            if (data.Length == 0 || data.Length > MaxImageBytes)
                throw new FastCreatorDraftValidationException($"Her görsel en fazla {MaxImageBytes / (1024 * 1024)} MB olabilir.");
            totalBytes += data.Length;
            if (totalBytes > MaxTotalImageBytes)
                throw new FastCreatorDraftValidationException($"Görsellerin toplam boyutu {MaxTotalImageBytes / (1024 * 1024)} MB sınırını aşıyor.");
            if (!HasExpectedSignature(upload.ContentType, data))
                throw new FastCreatorDraftValidationException("Görsel içeriği, bildirilen dosya türüyle eşleşmiyor.");

            var fileName = Path.GetFileName((upload.FileName ?? string.Empty).Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(fileName))
                fileName = $"{upload.ImageId}.{GetExtension(upload.ContentType)}";

            imageWrites.Add(new FastCreatorDraftImageWrite(
                upload.ImageId,
                fileName.Length <= 255 ? fileName : fileName[..255],
                upload.ContentType.ToLowerInvariant(),
                data));
        }

        var saved = await repository.SaveAsync(
            GetUserId(),
            draftId,
            name,
            request.DraftJson,
            referencedImageIds.ToArray(),
            imageWrites,
            cancellationToken);

        if (saved is null)
            throw new FastCreatorDraftValidationException("Taslakta referans verilen görsellerden biri sunucuda bulunamadı; taslak korunarak kaydedilmedi.");

        return saved;
    }

    public Task<bool> DeleteAsync(string draftId, CancellationToken cancellationToken = default)
    {
        ValidateDraftId(draftId);
        return repository.DeleteAsync(GetUserId(), draftId, cancellationToken);
    }

    private string GetUserId()
    {
        if (!currentUser.IsAuthenticated || currentUser.IsApiClient || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new UnauthorizedAccessException("Oturum açmış kullanıcı bulunamadı.");

        return currentUser.UserId;
    }

    private static void ValidateDraftId(string draftId)
    {
        if (string.IsNullOrWhiteSpace(draftId) || draftId.Length > MaxDraftIdLength ||
            draftId.Any(character => !char.IsLetterOrDigit(character) && character != '-' && character != '_'))
            throw new FastCreatorDraftValidationException("Taslak kimliği geçersiz.");
    }

    private static HashSet<string> GetReferencedImageIds(string draftJson)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(draftJson);
        }
        catch (JsonException)
        {
            throw new FastCreatorDraftValidationException("Taslak içeriği geçerli JSON değil.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new FastCreatorDraftValidationException("Taslak içeriği JSON nesnesi olmalıdır.");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (!document.RootElement.TryGetProperty("galleryImages", out var galleryImages))
                return ids;
            if (galleryImages.ValueKind != JsonValueKind.Array)
                throw new FastCreatorDraftValidationException("Taslak görsel listesi geçersiz.");

            foreach (var image in galleryImages.EnumerateArray())
            {
                if (image.ValueKind != JsonValueKind.Object)
                    throw new FastCreatorDraftValidationException("Taslak görsel kaydı geçersiz.");

                if (image.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String &&
                    url.GetString()?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true)
                    throw new FastCreatorDraftValidationException("Görseller ayrı dosya olarak gönderilmelidir.");

                if (!image.TryGetProperty("serverImageId", out var imageIdElement) || imageIdElement.ValueKind != JsonValueKind.String)
                    continue;

                var imageId = imageIdElement.GetString();
                if (string.IsNullOrWhiteSpace(imageId) || imageId.Length > MaxDraftIdLength || !ids.Add(imageId))
                    throw new FastCreatorDraftValidationException("Taslakta yinelenen veya geçersiz görsel kimliği var.");
            }

            return ids;
        }
    }

    private static bool HasExpectedSignature(string contentType, ReadOnlySpan<byte> data) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
        "image/png" => data.Length >= 8 && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        "image/gif" => data.Length >= 6 && (data[..6].SequenceEqual("GIF87a"u8) || data[..6].SequenceEqual("GIF89a"u8)),
        "image/webp" => data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8),
        _ => false
    };

    private static string GetExtension(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => "jpg",
        "image/png" => "png",
        "image/gif" => "gif",
        "image/webp" => "webp",
        _ => "img"
    };
}

public sealed class FastCreatorDraftValidationException(string message) : Exception(message);
