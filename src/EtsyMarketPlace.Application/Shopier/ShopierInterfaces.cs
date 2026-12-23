namespace EtsyMarketPlace.Application.Shopier;

using System.Threading;
using System.Threading.Tasks;

public interface IShopierApiClient
{
    Task<ShopierConnectionTestResultDto> TestConnectionAsync(
        string personalAccessToken,
        CancellationToken cancellationToken = default);

    Task<ShopierCreateProductResult> CreateProductAsync(
        string personalAccessToken,
        ShopierCreateProductRequest request,
        CancellationToken cancellationToken = default);
}

public interface IShopierSettingsStore
{
    Task<ShopierSettingsDto> GetSettingsAsync(string shopId, CancellationToken cancellationToken = default);
    Task<ShopierRawSettings> GetRawSettingsAsync(string shopId, CancellationToken cancellationToken = default);
    Task<ShopierSettingsDto> SaveSettingsAsync(SaveShopierSettingsCommand command, CancellationToken cancellationToken = default);
    Task MarkConnectionStatusAsync(string shopId, bool isConnected, CancellationToken cancellationToken = default);
}

public interface IShopierListingTranslator
{
    Task<ShopierTranslationResult> TranslateToTurkishAsync(
        string shopId,
        string englishTitle,
        string englishDescription,
        IReadOnlyList<string> tags,
        string? modelOverride = null,
        string? apiKeyOverride = null,
        CancellationToken cancellationToken = default);
}

public interface IShopierExportService
{
    Task<ShopierExportPreviewDto> PreviewAsync(
        ShopierExportPreviewRequest request,
        CancellationToken cancellationToken = default);

    Task<ShopierExportResultDto> ExportListingAsync(
        ShopierExportListingRequest request,
        CancellationToken cancellationToken = default);

    Task<ShopierBatchExportResultDto> ExportBatchAsync(
        ShopierBatchExportRequest request,
        CancellationToken cancellationToken = default);
}
