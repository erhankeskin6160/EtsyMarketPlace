namespace EtsyMarketPlace.Application.Features.Orders.Commands.SaveFulfillmentMeta;

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Orders;
using MediatR;

public class SaveFulfillmentMetaHandler(
    IEtsyOrderFulfillmentService fulfillmentService,
    IEtsyIntegrationRepository? integrationRepository = null
) : IRequestHandler<SaveFulfillmentMetaRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveFulfillmentMetaRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        await fulfillmentService.SaveOrderAddressAsync(request.ReceiptId, request.UpdatedMeta!, cancellationToken);

        // Finansal raporlama (order_costs) tablosuyla çift yönlü maliyet senkronizasyonu
        if (integrationRepository != null && !string.IsNullOrWhiteSpace(request.ShopId) && request.UpdatedMeta != null)
        {
            var meta = request.UpdatedMeta;
            if (meta.ProductCostUsd > 0m || meta.ShippingCostUsd > 0m || meta.PackagingCostUsd > 0m)
            {
                try
                {
                    await integrationRepository.UpsertOrderCostAsync(
                        request.ShopId.Trim(),
                        request.ReceiptId.ToString(),
                        meta.ProductCostUsd > 0m ? meta.ProductCostUsd : null,
                        meta.ShippingCostUsd > 0m ? meta.ShippingCostUsd : null,
                        meta.PackagingCostUsd > 0m ? meta.PackagingCostUsd : null,
                        null,
                        cancellationToken);
                }
                catch
                {
                    // order_costs senkronizasyonu ana kaydetme işlemini engellememeli
                }
            }
        }

        return ServiceResponse.CreateSuccess("Sipariş maliyetleri, paket ölçüleri ve GTİP kodu başarıyla PostgreSQL veritabanına kaydedildi.", new
        {
            success = true,
            receiptId = request.ReceiptId,
            message = "Sipariş maliyetleri, paket ölçüleri ve GTİP kodu başarıyla PostgreSQL veritabanına kaydedildi."
        });
    }
}
