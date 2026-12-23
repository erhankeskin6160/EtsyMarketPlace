namespace EtsyMarketPlace.Application.Features.Shopier;

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shopier;
using FluentValidation;
using MediatR;

// --- Queries & Commands ---

public sealed record GetShopierSettingsQuery(string ShopId) : IRequest<ServiceResponse>;

public sealed record SaveShopierSettingsRequest(SaveShopierSettingsCommand Command) : IRequest<ServiceResponse>;

public sealed record TestShopierConnectionCommand(string ShopId, string? PersonalAccessTokenOverride = null) : IRequest<ServiceResponse>;

public sealed record PreviewShopierExportCommand(ShopierExportPreviewRequest Request) : IRequest<ServiceResponse>;

public sealed record ExportListingToShopierCommand(ShopierExportListingRequest Request) : IRequest<ServiceResponse>;

public sealed record BatchExportToShopierCommand(ShopierBatchExportRequest Request) : IRequest<ServiceResponse>;

// --- Validators ---

public sealed class SaveShopierSettingsRequestValidator : AbstractValidator<SaveShopierSettingsRequest>
{
    public SaveShopierSettingsRequestValidator()
    {
        RuleFor(x => x.Command.ShopId).NotEmpty().WithMessage("Mağaza ID zorunludur.");
        RuleFor(x => x.Command.DefaultMarginPercent).InclusiveBetween(-50m, 500m).WithMessage("Kâr marjı % -50 ile % 500 arasında olmalıdır.");
        RuleFor(x => x.Command.FixedShippingFeeTry).GreaterThanOrEqualTo(0m).WithMessage("Sabit kargo tutarı negatif olamaz.");
        RuleFor(x => x.Command.CustomExchangeRate)
            .GreaterThan(0m)
            .When(x => x.Command.CustomExchangeRate.HasValue)
            .WithMessage("Özel döviz kuru sıfırdan büyük olmalıdır.");
        RuleFor(x => x.Command.DefaultShippingPayer)
            .Must(v => v == ShopierShippingPayers.SellerPays || v == ShopierShippingPayers.BuyerPays)
            .WithMessage("Kargo ödeyen 'sellerPays' veya 'buyerPays' olmalıdır.");
    }
}

public sealed class ExportListingToShopierCommandValidator : AbstractValidator<ExportListingToShopierCommand>
{
    public ExportListingToShopierCommandValidator()
    {
        RuleFor(x => x.Request.ShopId).NotEmpty().WithMessage("Mağaza ID zorunludur.");
        RuleFor(x => x.Request.ListingId).NotEmpty().WithMessage("Etsy ilan ID zorunludur.");
        RuleFor(x => x.Request.PriceTryOverride)
            .GreaterThan(0m)
            .When(x => x.Request.PriceTryOverride.HasValue)
            .WithMessage("TL fiyat sıfırdan büyük olmalıdır.");
        RuleFor(x => x.Request.StockQuantityOverride)
            .GreaterThanOrEqualTo(0)
            .When(x => x.Request.StockQuantityOverride.HasValue)
            .WithMessage("Stok adedi negatif olamaz.");
    }
}

public sealed class BatchExportToShopierCommandValidator : AbstractValidator<BatchExportToShopierCommand>
{
    public BatchExportToShopierCommandValidator()
    {
        RuleFor(x => x.Request.ShopId).NotEmpty().WithMessage("Mağaza ID zorunludur.");
        RuleFor(x => x.Request.ListingIds)
            .NotEmpty()
            .WithMessage("En az bir Etsy ilanı seçilmelidir.")
            .Must(ids => ids.Count <= 25)
            .WithMessage("Tek seferde en fazla 25 ilan toplu olarak aktarılabilir.");
    }
}

// --- Handlers ---

public sealed class GetShopierSettingsHandler(IShopierSettingsStore settingsStore)
    : IRequestHandler<GetShopierSettingsQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetShopierSettingsQuery request, CancellationToken cancellationToken)
    {
        var dto = await settingsStore.GetSettingsAsync(request.ShopId, cancellationToken);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, dto);
    }
}

public sealed class SaveShopierSettingsHandler(IShopierSettingsStore settingsStore)
    : IRequestHandler<SaveShopierSettingsRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveShopierSettingsRequest request, CancellationToken cancellationToken)
    {
        var dto = await settingsStore.SaveSettingsAsync(request.Command, cancellationToken);
        return ServiceResponse.CreateSuccess("Shopier ayarları kaydedildi.", dto);
    }
}

public sealed class TestShopierConnectionHandler(
    IShopierSettingsStore settingsStore,
    IShopierApiClient apiClient)
    : IRequestHandler<TestShopierConnectionCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(TestShopierConnectionCommand request, CancellationToken cancellationToken)
    {
        var raw = await settingsStore.GetRawSettingsAsync(request.ShopId, cancellationToken);
        var token = !string.IsNullOrWhiteSpace(request.PersonalAccessTokenOverride)
            ? request.PersonalAccessTokenOverride.Trim()
            : raw.PersonalAccessToken;

        if (string.IsNullOrWhiteSpace(token))
        {
            return ServiceResponse.CreateError(
                "Test edilecek Shopier Personal Access Token bulunamadı. Lütfen önce token girin.",
                HttpStatusCode.BadRequest);
        }

        var result = await apiClient.TestConnectionAsync(token, cancellationToken);
        if (string.IsNullOrWhiteSpace(request.PersonalAccessTokenOverride))
        {
            await settingsStore.MarkConnectionStatusAsync(request.ShopId, result.Success, cancellationToken);
        }

        return result.Success
            ? ServiceResponse.CreateSuccess(result.Message, result)
            : ServiceResponse.CreateError(result.Message, HttpStatusCode.BadGateway);
    }
}

public sealed class PreviewShopierExportHandler(IShopierExportService exportService)
    : IRequestHandler<PreviewShopierExportCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(PreviewShopierExportCommand request, CancellationToken cancellationToken)
    {
        try
        {
            var preview = await exportService.PreviewAsync(request.Request, cancellationToken);
            return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, preview);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.BadRequest);
        }
    }
}

public sealed class ExportListingToShopierHandler(IShopierExportService exportService)
    : IRequestHandler<ExportListingToShopierCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ExportListingToShopierCommand request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await exportService.ExportListingAsync(request.Request, cancellationToken);
            return result.Success
                ? ServiceResponse.CreateSuccess(result.Message, result)
                : ServiceResponse.CreateError(result.ErrorMessage ?? result.Message, HttpStatusCode.BadGateway);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.BadRequest);
        }
    }
}

public sealed class BatchExportToShopierHandler(IShopierExportService exportService)
    : IRequestHandler<BatchExportToShopierCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(BatchExportToShopierCommand request, CancellationToken cancellationToken)
    {
        var result = await exportService.ExportBatchAsync(request.Request, cancellationToken);
        return ServiceResponse.CreateSuccess(
            $"{result.SucceededCount}/{result.TotalRequested} ilan Shopier'e aktarıldı.",
            result);
    }
}
