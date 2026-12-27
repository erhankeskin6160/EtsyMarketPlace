namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.Validation;
using Xunit;

public sealed class FastListingPublishServiceTests
{
    private sealed class FakeEtsyListingApiClient : IEtsyListingApiClient
    {
        public long CreatedListingId { get; set; } = 99887766;
        public string CreatedUrl { get; set; } = "https://www.etsy.com/listing/99887766";
        public bool UpdateInventorySuccess { get; set; } = true;
        public string? UpdateInventoryError { get; set; } = null;
        public EtsyInventoryPayload? LastInventoryPayload { get; private set; }
        public CreateDraftListingRawRequest? LastDraftRequest { get; private set; }
        public IReadOnlyList<ListingPersonalizationQuestionInput>? LastPersonalizationQuestions { get; private set; }
        public List<string> Calls { get; } = [];
        public bool PersonalizationSuccess { get; set; } = true;
        public string? PersonalizationError { get; set; }

        public Task<(long ListingId, string Url)> CreateDraftListingAsync(string shopId, CreateDraftListingRawRequest raw, CancellationToken ct)
        {
            Calls.Add("create");
            LastDraftRequest = raw;
            return Task.FromResult((CreatedListingId, CreatedUrl));
        }

        public List<EtsyVariationImageItem> LastVariationImages { get; private set; } = new();
        public ConcurrentBag<int> UploadedImageRanks { get; } = [];

        public Task<(bool Success, long ImageId)> UploadListingImageAsync(string shopId, long listingId, byte[] imageBytes, string fileName, int rank, CancellationToken ct)
        {
            UploadedImageRanks.Add(rank);
            return Task.FromResult((true, 500000L + rank));
        }

        public Task<(bool Success, long ImageId)> UploadListingImageWithAltTextAsync(string shopId, long listingId, byte[] imageBytes, string fileName, int rank, string? altText, CancellationToken ct)
        {
            UploadedImageRanks.Add(rank);
            return Task.FromResult((true, 500000L + rank));
        }

        public Task<bool> DeleteListingImageAsync(string shopId, long listingId, long listingImageId, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<bool> UpdateListingImageRankAsync(string shopId, long listingId, long listingImageId, int rank, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<bool> UpdateListingImageMetadataAsync(string shopId, long listingId, long listingImageId, int rank, string? altText, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken ct)
        {
            LastInventoryPayload = payload;
            var fakeInventoryResponse = "{\"products\":[{\"property_values\":[{\"property_id\":513,\"values\":[\"Small\",\"Medium\",\"Red\",\"Blue\"],\"value_ids\":[101,102,201,202]}]}]}";
            return Task.FromResult((UpdateInventorySuccess, UpdateInventoryError, (string?)fakeInventoryResponse));
        }

        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(string shopId, long listingId, IReadOnlyList<EtsyVariationImageItem> variationImages, CancellationToken ct)
        {
            LastVariationImages = variationImages.ToList();
            return Task.FromResult((true, (string?)null, variationImages.Count));
        }

        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateListingPersonalizationQuestionsAsync(
            string shopId,
            long listingId,
            IReadOnlyList<ListingPersonalizationQuestionInput> questions,
            CancellationToken ct)
        {
            Calls.Add("personalization");
            LastPersonalizationQuestions = questions;
            return Task.FromResult((PersonalizationSuccess, PersonalizationError, PersonalizationSuccess ? questions.Count : 0));
        }

        public Task<bool> SetListingStateAsync(string shopId, long listingId, string state, CancellationToken ct)
        {
            Calls.Add($"state:{state}");
            return Task.FromResult(true);
        }

        public Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken ct) =>
            Task.FromResult<long?>(123456);

        public long? DefaultReturnPolicyId { get; set; } = 654321;

        public Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken ct) =>
            Task.FromResult<long?>(789);

        public Task<long?> GetDefaultReturnPolicyIdAsync(string shopId, CancellationToken ct) =>
            Task.FromResult(DefaultReturnPolicyId);

        public Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken ct) =>
            Task.FromResult("{\"results\":[]}");

        public Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken ct) =>
            Task.FromResult<string?>(null);

        public Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(string shopId, string listingId, IEnumerable<KeyValuePair<string, string>> formFields, CancellationToken ct) =>
            Task.FromResult((true, "{}", (string?)null));
    }

    [Fact]
    public async Task PublishListingAsync_SendsApprovedPersonalizationBeforeActivating()
    {
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);
        var questions = new List<ListingPersonalizationQuestionInput>
        {
            new("Add an engraved name?", "text_input", false, "Enter the name", 32, [], 4.50m),
            new("Choose a color", "dropdown", true, null, null, ["Blue", "Green"])
        };
        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Custom Engraved Desk Lamp",
            Description: "Personalized lamp.",
            Price: 49.90m,
            Quantity: 5,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["desk lamp"],
            Materials: ["Wood"],
            State: "active",
            PersonalizationQuestions: questions);

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.Equal(2, result.PersonalizationQuestionsCount);
        Assert.Null(result.PersonalizationWarning);
        Assert.Equal("draft", fakeClient.LastDraftRequest?.State);
        Assert.True(fakeClient.LastDraftRequest?.IsPersonalizable);
        Assert.True(fakeClient.LastDraftRequest?.UseMultiplePersonalizationQuestions);
        Assert.Equal(questions, fakeClient.LastPersonalizationQuestions);
        Assert.Equal(new[] { "create", "personalization", "state:active" }, fakeClient.Calls);
    }

    [Fact]
    public async Task PublishListingAsync_WhenPersonalizationFails_LeavesRequestedLiveListingAsDraft()
    {
        var fakeClient = new FakeEtsyListingApiClient
        {
            PersonalizationSuccess = false,
            PersonalizationError = "HTTP 400: invalid personalization question"
        };
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);
        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Custom Engraved Desk Lamp",
            Description: "Personalized lamp.",
            Price: 49.90m,
            Quantity: 5,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["desk lamp"],
            Materials: ["Wood"],
            State: "active",
            PersonalizationQuestions: [new("Add a custom name?", "text_input", false, null, 64, [], 5m)]);

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.Equal("draft", result.State);
        Assert.Equal(0, result.PersonalizationQuestionsCount);
        Assert.Contains("invalid personalization question", result.PersonalizationWarning);
        Assert.False(string.IsNullOrWhiteSpace(result.ActivationWarning));
        Assert.Equal(new[] { "create", "personalization" }, fakeClient.Calls);
    }

    [Fact]
    public void FastListingPublishCommandValidator_AcceptsValidMultiQuestionPersonalization()
    {
        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Custom Engraved Desk Lamp",
            Description: "Personalized lamp.",
            Price: 49.90m,
            Quantity: 5,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["desk lamp"],
            Materials: ["Wood"],
            State: "draft",
            PersonalizationQuestions:
            [
                new("Add an engraved name?", "text_input", false, "Enter the name", 32, [], 0.29m),
                new("Choose a color", "dropdown", true, null, null, ["Blue", "Green"])
            ]);

        var result = new FastListingPublishCommandValidator().Validate(command);

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(error => error.ErrorMessage)));
    }

    [Fact]
    public void FastListingPublishCommandValidator_RejectsTooLongOrDuplicateDropdownOptions()
    {
        FastListingPublishCommand Build(params string[] options) => new(
            ShopId: "53236321",
            Title: "Custom Engraved Desk Lamp",
            Description: "Personalized lamp.",
            Price: 49.90m,
            Quantity: 5,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["desk lamp"],
            Materials: ["Wood"],
            State: "draft",
            PersonalizationQuestions: [new("Choose a color", "dropdown", true, null, null, options)]);

        var tooLong = new FastListingPublishCommandValidator().Validate(Build("Blue", "A colour label that is far too long"));
        Assert.Contains(tooLong.Errors, e => e.ErrorMessage.Contains("at most 20 characters"));

        var duplicate = new FastListingPublishCommandValidator().Validate(Build("Blue", "blue"));
        Assert.Contains(duplicate.Errors, e => e.ErrorMessage.Contains("must be unique"));
    }

    [Fact]
    public void FastListingPublishCommandValidator_RejectsInvalidPersonalizationAndMoreThanFiveQuestions()
    {
        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Custom Engraved Desk Lamp",
            Description: "Personalized lamp.",
            Price: 49.90m,
            Quantity: 5,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["desk lamp"],
            Materials: ["Wood"],
            State: "draft",
            PersonalizationQuestions:
            [
                new(new string('x', 46), "text_input", true, new string('i', 121), 0, [], 5m),
                new("Choose a color", "dropdown", false, "Not allowed", 10, ["Blue"], 1m),
                new("Question 3", "text_input", false, null, 64, [], 1.001m),
                new("Question 4", "text_input", false, null, 64, [], null),
                new("Question 5", "text_input", false, null, 64, [], null),
                new("Question 6", "text_input", false, null, 64, [], null)
            ]);

        var result = new FastListingPublishCommandValidator().Validate(command);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage.Contains("maximum of 5", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, error => error.PropertyName.Contains("QuestionText", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.PropertyName.Contains("Instructions", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.PropertyName.Contains("AddOnPrice", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.PropertyName.Contains("Options", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishListingAsync_WhenVariationsProvided_BuildsStrictEtsyFloatOfferings()
    {
        // Arrange
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Dragon Lamp Artisan 3D Night Light Fantasy",
            Description: "Realistic glowing dragon lamp handcrafted with care.",
            Price: 49.90m,
            Quantity: 20,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["dragon lamp", "fire lamp"],
            Materials: ["PLA", "Resin"],
            State: "draft",
            VariationGroups:
            [
                new ListingVariationGroupInput("Materyal / Material", ["Red", "Green"]),
                new ListingVariationGroupInput("Renk / Color", ["Red", "Green"])
            ],
            Variations:
            [
                new ListingVariationInput("Red / Red", 49.90m, 5, true),
                new ListingVariationInput("Red / Green", 49.90m, 5, true),
                new ListingVariationInput("Green / Red", 59.90m, 5, true),
                new ListingVariationInput("Green / Green", 59.90m, 5, true)
            ]
        );

        // Act
        var result = await service.PublishListingAsync(command);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(99887766, result.ListingId);
        Assert.Equal(4, result.VariationsCount);
        Assert.Null(result.VariationError);

        var payload = fakeClient.LastInventoryPayload;
        Assert.NotNull(payload);
        Assert.Equal(4, payload.Products.Count);

        // Verify that when SkuOnProperty is empty, all products share the exact same consistent SKU
        Assert.NotNull(payload.SkuOnProperty);
        Assert.Empty(payload.SkuOnProperty);

        // Verify that price is numeric float (double), not string, and SKU is consistent
        foreach (var prod in payload.Products)
        {
            Assert.Equal($"AUTO-{result.ListingId}", prod.Sku);
            Assert.Single(prod.Offerings);
            var offering = prod.Offerings[0];
            Assert.True(offering.Price > 0);
            Assert.IsType<double>(offering.Price);

            // Verify property_values contains value_ids: []
            Assert.Equal(2, prod.PropertyValues.Count);
            foreach (var pv in prod.PropertyValues)
            {
                Assert.NotNull(pv.ValueIds);
                Assert.Empty(pv.ValueIds);
                Assert.NotEmpty(pv.Values);
            }
        }
    }

    [Fact]
    public async Task PublishListingAsync_WhenVariationInventoryFails_ReturnsTransparentError()
    {
        // Arrange
        var fakeClient = new FakeEtsyListingApiClient
        {
            UpdateInventorySuccess = false,
            UpdateInventoryError = "HTTP 400: price must be a valid float value"
        };
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Dragon Lamp Artisan",
            Description: "A cool lamp.",
            Price: 39.90m,
            Quantity: 10,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["dragon"],
            Materials: ["PLA"],
            State: "draft",
            Variations:
            [
                new ListingVariationInput("Small", 39.90m, 10, true)
            ]
        );

        // Act
        var result = await service.PublishListingAsync(command);

        // Assert
        Assert.True(result.Success); // Listing itself was created
        Assert.Equal(0, result.VariationsCount); // Variations failed
        Assert.NotNull(result.VariationError);
        Assert.Contains("price must be a valid float value", result.VariationError);
    }

    [Fact]
    public async Task PublishListingAsync_WhenTitleIsInvalid_ReturnsFailureWithoutCallingApi()
    {
        // Arrange
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "", // Empty title
            Description: "Desc",
            Price: 39.90m,
            Quantity: 10,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: [],
            Materials: [],
            State: "draft"
        );

        // Act
        var result = await service.PublishListingAsync(command);

        // Assert
        Assert.False(result.Success);
        Assert.Contains("Başlık", result.Message);
        Assert.Null(fakeClient.LastInventoryPayload);
    }

    [Fact]
    public async Task PublishListingAsync_WhenVariationImagesProvided_CallsUpdateVariationImages()
    {
        // Arrange
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "test-shop",
            Title: "Handmade Product With Variation Images",
            Description: "Quality item",
            Price: 20m,
            Quantity: 10,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: new[] { "handmade" },
            Materials: new[] { "Cotton" },
            State: "draft",
            Images: new[]
            {
                new ListingImageInput("data:image/jpeg;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==", null, 1),
                new ListingImageInput("data:image/jpeg;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==", null, 2)
            },
            Variations: new[]
            {
                new ListingVariationInput("Small", 15m, 5, true, ImageRank: 1),
                new ListingVariationInput("Medium", 25m, 5, true, ImageRank: 2)
            }
        );

        // Act
        var result = await service.PublishListingAsync(command);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(2, result.VariationImagesCount);
        Assert.Equal(2, fakeClient.LastVariationImages.Count);
        Assert.Equal(500001L, fakeClient.LastVariationImages[0].ImageId);
        Assert.Equal(101L, fakeClient.LastVariationImages[0].ValueId);
        Assert.Equal(500002L, fakeClient.LastVariationImages[1].ImageId);
        Assert.Equal(102L, fakeClient.LastVariationImages[1].ValueId);
    }

    [Fact]
    public async Task PublishListingAsync_WhenReturnPolicyProvided_ForwardsToRawRequest()
    {
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Custom Wooden Lamp",
            Description: "Artisan handcrafted lamp.",
            Price: 45m,
            Quantity: 10,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["wood lamp"],
            Materials: ["Wood"],
            State: "draft",
            ReturnPolicyId: 445566
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.NotNull(fakeClient.LastDraftRequest);
        Assert.Equal(445566L, fakeClient.LastDraftRequest!.ReturnPolicyId);
    }

    [Fact]
    public async Task PublishListingAsync_WhenReturnPolicyOmittedForPhysical_ResolvesDefaultFromShop()
    {
        var fakeClient = new FakeEtsyListingApiClient { DefaultReturnPolicyId = 778899 };
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Ceramic Vase Handmade",
            Description: "Artisan ceramic vase.",
            Price: 55m,
            Quantity: 5,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["vase"],
            Materials: ["Ceramic"],
            State: "draft"
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.NotNull(fakeClient.LastDraftRequest);
        Assert.Equal(778899L, fakeClient.LastDraftRequest!.ReturnPolicyId);
    }

    [Fact]
    public async Task PublishListingAsync_WhenDigital_ClearsReturnPolicyId()
    {
        var fakeClient = new FakeEtsyListingApiClient { DefaultReturnPolicyId = 778899 };
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Digital Printable Poster",
            Description: "High resolution PNG file.",
            Price: 9.90m,
            Quantity: 99,
            TaxonomyId: 1042,
            ShippingProfileId: null,
            ReadinessStateId: null,
            IsDigital: true,
            Tags: ["printable art"],
            Materials: [],
            State: "draft",
            ReturnPolicyId: 445566
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.NotNull(fakeClient.LastDraftRequest);
        Assert.Null(fakeClient.LastDraftRequest!.ReturnPolicyId);
    }

    [Fact]
    public async Task PublishListingAsync_WhenVariationsContainDuplicateKeys_DoesNotThrowAndUsesFirstMatch()
    {
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Handmade Ceramic Planter",
            Description: "Minimalist speckled planter.",
            Price: 25m,
            Quantity: 10,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["ceramic planter"],
            Materials: ["Ceramic"],
            State: "draft",
            VariationGroups:
            [
                new ListingVariationGroupInput("Boyut / Size", ["Small", "Medium"])
            ],
            Variations:
            [
                new ListingVariationInput("Small", 25m, 5, true),
                new ListingVariationInput(" small ", 99m, 5, true),
                new ListingVariationInput("Medium", 35m, 5, true)
            ]
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        var payload = fakeClient.LastInventoryPayload;
        Assert.NotNull(payload);
        Assert.Equal(2, payload!.Products.Count);
        Assert.Equal(25.0, payload.Products[0].Offerings[0].Price);
        Assert.Equal(35.0, payload.Products[1].Offerings[0].Price);
    }

    [Fact]
    public async Task PublishListingAsync_WhenQuantitiesVaryOrExcludedRowIsInactive_SetsIsEnabledFalseAndQuantityOnProperty()
    {
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Handcrafted Oak Table Lamp",
            Description: "Warm glowing wooden table lamp.",
            Price: 45m,
            Quantity: 16,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["wood lamp"],
            Materials: ["Wood"],
            State: "draft",
            VariationGroups:
            [
                new ListingVariationGroupInput("Boyut / Size", ["Small", "Large"]),
                new ListingVariationGroupInput("Renk / Color", ["Black", "White"])
            ],
            Variations:
            [
                new ListingVariationInput("Small / Black", 45m, 1, false),
                new ListingVariationInput("Small / White", 45m, 5, true),
                new ListingVariationInput("Large / Black", 55m, 5, true),
                new ListingVariationInput("Large / White", 55m, 5, true)
            ]
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        var payload = fakeClient.LastInventoryPayload;
        Assert.NotNull(payload);
        Assert.Equal(4, payload!.Products.Count);

        var smallBlack = payload.Products[0];
        Assert.False(smallBlack.Offerings[0].IsEnabled);
        Assert.True(payload.Products[1].Offerings[0].IsEnabled);
        Assert.True(payload.Products[2].Offerings[0].IsEnabled);
        Assert.True(payload.Products[3].Offerings[0].IsEnabled);

        Assert.Contains(513L, payload.QuantityOnProperty);
        Assert.Contains(514L, payload.QuantityOnProperty);
        Assert.Contains(513L, payload.PriceOnProperty);
    }

    [Fact]
    public async Task PublishListingAsync_UploadsUpTo20ImagesAndCapsAt20()
    {
        var fakeClient = new FakeEtsyListingApiClient();
        using var httpClient = new HttpClient();
        var service = new FastListingPublishService(fakeClient, httpClient);

        var tinyPngDataUrl = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var images = Enumerable.Range(1, 22)
            .Select(rank => new ListingImageInput(tinyPngDataUrl, null, rank, $"Alt text {rank}"))
            .ToList();

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "3D Printed Modular Wall Organizer",
            Description: "Modular pegboard wall storage display.",
            Price: 42m,
            Quantity: 10,
            TaxonomyId: 1042,
            ShippingProfileId: 123456,
            ReadinessStateId: 789,
            IsDigital: false,
            Tags: ["wall organizer"],
            Materials: ["PLA"],
            State: "draft",
            Images: images);

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.Equal(20, result.UploadedImages);
        Assert.Equal(20, fakeClient.UploadedImageRanks.Count);
        Assert.Equal(Enumerable.Range(1, 20), fakeClient.UploadedImageRanks.OrderBy(r => r));
    }
}
