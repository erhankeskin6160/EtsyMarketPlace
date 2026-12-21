namespace EtsyMarketPlace.Application.Features.Logistics.Commands.CreateShippingProfile;

using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shipping;
using MediatR;

public class CreateShippingProfileRequest : IRequest<ServiceResponse>
{
    public CreateEtsyShippingProfileCommand Command { get; set; } = new(
        ShopId: null,
        Title: string.Empty,
        OriginCountryIso: "TR",
        OriginPostalCode: null,
        PrimaryCost: 0m,
        SecondaryCost: 0m,
        DestinationCountryIso: null,
        DestinationRegion: "none",
        MinDeliveryDays: 3,
        MaxDeliveryDays: 7);
}
