namespace EtsyMarketPlace.Application.Tests.Features.Logistics;

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Features.Logistics.Commands.ConnectCarrier;
using EtsyMarketPlace.Application.Features.Logistics.Commands.CreateCarrierShipment;
using EtsyMarketPlace.Application.Features.Logistics.Commands.CreateReadinessState;
using EtsyMarketPlace.Application.Features.Logistics.Commands.CreateReturnPolicy;
using EtsyMarketPlace.Application.Features.Logistics.Commands.CreateShippingProfile;
using EtsyMarketPlace.Application.Features.Logistics.Queries.GetReturnPolicies;
using EtsyMarketPlace.Application.Features.Logistics.Queries.GetShippingProfiles;
using EtsyMarketPlace.Application.Shipping;
using Xunit;

public sealed class LogisticsHandlerTests
{
    [Fact]
    public void CreateCarrierShipmentValidator_RejectsEmptyCarrierKey()
    {
        var validator = new CreateCarrierShipmentValidator();
        var request = new CreateCarrierShipmentRequest
        {
            Command = new CreateCarrierShipmentCommand
            {
                ReceiptId = 12345,
                CarrierKey = ""
            }
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Command.CarrierKey");
    }

    [Fact]
    public void ConnectCarrierValidator_RejectsMissingCarrierKey()
    {
        var validator = new ConnectCarrierValidator();
        var request = new ConnectCarrierRequest
        {
            Command = new ConnectCarrierCommand
            {
                CarrierKey = ""
            }
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Command.CarrierKey");
    }

    [Fact]
    public async Task GetShippingProfilesHandler_ReturnsProfilesInServiceResponse()
    {
        var fakeLogistics = new FakeLogisticsService
        {
            Profiles =
            [
                new EtsyShippingProfileDto(1, "Standart Profil", 1, 3, "1-3 iş günü")
            ]
        };

        var handler = new GetShippingProfilesHandler(fakeLogistics);
        var request = new GetShippingProfilesRequest { ShopId = "53236321" };

        var response = await handler.Handle(request, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Data);
    }

    [Fact]
    public async Task GetReturnPoliciesHandler_ReturnsPoliciesInServiceResponse()
    {
        var fakeLogistics = new FakeLogisticsService
        {
            ReturnPolicies =
            [
                new EtsyReturnPolicyDto(901, true, true, 30, "İade ve Değişim Kabul Edilir (30 Gün)")
            ]
        };

        var handler = new GetReturnPoliciesHandler(fakeLogistics);
        var request = new GetReturnPoliciesRequest { ShopId = "53236321" };

        var response = await handler.Handle(request, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Data);
    }

    [Fact]
    public void CreateReturnPolicyValidator_RejectsUnsupportedDeadlineWhenReturnsAccepted()
    {
        var validator = new CreateReturnPolicyValidator();
        var request = new CreateReturnPolicyRequest
        {
            Command = new CreateEtsyReturnPolicyCommand("53236321", true, false, 10)
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Command.ReturnDeadline");
    }

    [Fact]
    public async Task CreateReturnPolicyHandler_ReturnsCreatedPolicy()
    {
        var fakeLogistics = new FakeLogisticsService();
        var handler = new CreateReturnPolicyHandler(fakeLogistics);
        var request = new CreateReturnPolicyRequest
        {
            Command = new CreateEtsyReturnPolicyCommand("53236321", true, true, 30)
        };

        var response = await handler.Handle(request, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
        var typed = Assert.IsType<ServiceResponse<EtsyReturnPolicyDto>>(response);
        Assert.Equal(902, typed.Data!.ReturnPolicyId);
    }

    [Fact]
    public void CreateShippingProfileValidator_RejectsInvalidRangeAndMissingPostalForUs()
    {
        var validator = new CreateShippingProfileValidator();
        var request = new CreateShippingProfileRequest
        {
            Command = new CreateEtsyShippingProfileCommand("53236321", "US Fast", "US", null, 0m, 0m, "US", null, 8, 3)
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Command.OriginPostalCode");
        Assert.Contains(result.Errors, e => e.PropertyName == "Command.MaxDeliveryDays");
    }

    [Fact]
    public async Task CreateShippingProfileHandler_ReturnsCreatedProfile()
    {
        var fakeLogistics = new FakeLogisticsService();
        var handler = new CreateShippingProfileHandler(fakeLogistics);
        var request = new CreateShippingProfileRequest
        {
            Command = new CreateEtsyShippingProfileCommand("53236321", "TR-Global 3-7d", "TR", null, 0m, 0m, null, "none", 3, 7)
        };

        var response = await handler.Handle(request, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
        var typed = Assert.IsType<ServiceResponse<EtsyShippingProfileDto>>(response);
        Assert.Equal(903, typed.Data!.ShippingProfileId);
    }

    [Fact]
    public void CreateReadinessStateValidator_RejectsOutOfRangeProcessingTime()
    {
        var validator = new CreateReadinessStateValidator();
        var request = new CreateReadinessStateRequest
        {
            Command = new CreateEtsyReadinessStateCommand("53236321", "made_to_order", 1, 15, "days")
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Command.MaxProcessingTime");
    }

    [Fact]
    public async Task CreateReadinessStateHandler_ReturnsCreatedReadinessState()
    {
        var fakeLogistics = new FakeLogisticsService();
        var handler = new CreateReadinessStateHandler(fakeLogistics);
        var request = new CreateReadinessStateRequest
        {
            Command = new CreateEtsyReadinessStateCommand("53236321", "ready_to_ship", 1, 2, "days")
        };

        var response = await handler.Handle(request, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
        var typed = Assert.IsType<ServiceResponse<EtsyReadinessStateDto>>(response);
        Assert.Equal(904, typed.Data!.ReadinessStateId);
    }

    private sealed class FakeLogisticsService : IEtsyLogisticsService
    {
        public List<EtsyShippingProfileDto> Profiles { get; set; } = [];
        public List<EtsyReturnPolicyDto> ReturnPolicies { get; set; } = [];

        public Task<IReadOnlyList<EtsyShippingProfileDto>> GetShippingProfilesAsync(string shopId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<EtsyShippingProfileDto>>(Profiles);
        }

        public Task<IReadOnlyList<EtsyReadinessStateDto>> GetReadinessStatesAsync(string shopId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<EtsyReadinessStateDto>>([]);
        }

        public Task<IReadOnlyList<EtsyReturnPolicyDto>> GetReturnPoliciesAsync(string shopId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<EtsyReturnPolicyDto>>(ReturnPolicies);
        }

        public Task<(bool Success, EtsyReturnPolicyDto? Policy, string? ErrorMessage)> CreateReturnPolicyAsync(
            CreateEtsyReturnPolicyCommand command,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<(bool, EtsyReturnPolicyDto?, string?)>((
                true,
                new EtsyReturnPolicyDto(902, command.AcceptsReturns, command.AcceptsExchanges, command.ReturnDeadline, "İade ve Değişim Kabul Edilir (30 Gün)"),
                null
            ));
        }

        public Task<(bool Success, EtsyShippingProfileDto? Profile, string? ErrorMessage)> CreateShippingProfileAsync(
            CreateEtsyShippingProfileCommand command,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<(bool, EtsyShippingProfileDto?, string?)>((
                true,
                new EtsyShippingProfileDto(903, command.Title, null, null, null, command.MinDeliveryDays, command.MaxDeliveryDays, $"{command.MinDeliveryDays}-{command.MaxDeliveryDays} iş günü teslimat", command.PrimaryCost == 0m, command.OriginCountryIso, null, null, command.PrimaryCost == 0m ? "Ücretsiz" : $"${command.PrimaryCost:0.##}"),
                null
            ));
        }

        public Task<(bool Success, EtsyReadinessStateDto? ReadinessState, string? ErrorMessage, bool AlreadyExisted)> CreateReadinessStateAsync(
            CreateEtsyReadinessStateCommand command,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<(bool, EtsyReadinessStateDto?, string?, bool)>((
                true,
                new EtsyReadinessStateDto(904, EtsyLogisticsService.FormatReadinessStateTitle(command.ReadinessState, command.MinProcessingTime, command.MaxProcessingTime, command.ProcessingTimeUnit), command.ReadinessState, command.MinProcessingTime, command.MaxProcessingTime, command.ProcessingTimeUnit),
                null,
                false
            ));
        }

        public Task<IReadOnlyList<EtsyTaxonomyNodeItemDto>> GetSellerTaxonomyNodesAsync(string shopId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<EtsyTaxonomyNodeItemDto>>([]);
        }

        public Task<IReadOnlyList<EtsyTaxonomyNodeItemDto>> SearchSellerTaxonomyNodesAsync(string shopId, string query, int limit = 100, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<EtsyTaxonomyNodeItemDto>>([]);
        }
    }
}
