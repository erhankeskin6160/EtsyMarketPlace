using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using MediatR;

namespace EtsyMarketPlace.Application.Features.Commands.Financials.GenerateAiFinancialForecast;

/// <summary>
/// Canlı Etsy ödeme defteri ve seçili AI sağlayıcısı ile çok ufuklu finansal tahmin ve CRO analizi üreten MediatR komutu.
/// </summary>
public sealed record GenerateAiFinancialForecastRequest(
    AiFinancialForecastCommand Command
) : IRequest<ServiceResponse>;
