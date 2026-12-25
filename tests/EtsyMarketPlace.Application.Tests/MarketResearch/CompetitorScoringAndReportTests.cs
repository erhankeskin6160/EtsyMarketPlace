using System.Collections.Generic;
using System.Linq;
using EtsyMarketPlace.Application.MarketResearch;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.MarketResearch;

public sealed class CompetitorScoringAndReportTests
{
    [Theory]
    [InlineData("https://www.etsy.com/shop/ArtisanLampStudio?ref=simple-shop-header", "ArtisanLampStudio")]
    [InlineData("https://www.etsy.com/tr/shop/NordicWoodCraft/", "NordicWoodCraft")]
    [InlineData("  MyCustomShop/ ", "MyCustomShop")]
    public void ExtractCompetitorShopIdentifier_ExtractsCleanShopName(string raw, string expected)
    {
        Assert.Equal(expected, CompetitorScoringEngine.ExtractCompetitorShopIdentifier(raw));
    }

    [Fact]
    public void CalculateCompetitorLqs_DistinguishesHighAndLowSeoQuality()
    {
        var strong = new MarketListingItemDto
        {
            Title = new string('A', 128),
            Tags = Enumerable.Range(1, 13).Select(i => $"custom gift {i}").ToList(),
            Favorites = 120,
            Views = 800
        };
        var weak = new MarketListingItemDto
        {
            Title = "Lamp",
            Tags = ["lamp"],
            Favorites = 0,
            Views = 0
        };

        var (strongGrade, strongScore, _) = CompetitorScoringEngine.CalculateCompetitorLqs(strong);
        var (weakGrade, weakScore, _) = CompetitorScoringEngine.CalculateCompetitorLqs(weak);

        Assert.Equal("A+", strongGrade);
        Assert.True(strongScore >= 90);
        Assert.Equal("D", weakGrade);
        Assert.True(weakScore < 50);
    }

    [Fact]
    public void GenerateDeterministicLqsImprovement_Enforces140CharTitleAnd13TagLimits()
    {
        var cmd = new AiLqsImprovementCommand(
            ListingId: 123456,
            Title: "Handmade Wooden Desk Lamp",
            Tags: ["wooden lamp", "this tag is way longer than twenty characters limit", "wooden lamp"],
            Description: null,
            Materials: null,
            PriceUsd: 35m,
            Category: "Home & Living > Lighting",
            CurrentLqsScore: 45,
            Provider: "Offline",
            ApiKey: null,
            Model: null);

        var result = DeterministicMarketReportBuilder.GenerateDeterministicLqsImprovement(cmd);

        Assert.InRange(result.OptimizedTitle.Length, 50, 140);
        Assert.Equal(13, result.OptimizedTags.Count);
        Assert.All(result.OptimizedTags, tag => Assert.True(tag.Length <= 20, $"Tag too long: {tag}"));
        Assert.Equal(13, result.OptimizedTags.Distinct(System.StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void BuildDeterministicReport_HtmlEncodesUserControlledFields()
    {
        var cmd = new MarketAiReportCommand(
            Keyword: "<script>alert(1)</script> lamp",
            AveragePrice: 34.50m,
            OpportunityScore: 78,
            UniqueShopCount: 20,
            TotalListings: 25,
            TopShopName: "<b>Leader</b>",
            TopShopSales: 500);

        var report = DeterministicMarketReportBuilder.BuildDeterministicReport(
            cmd, cmd.Keyword, new List<string>(), new List<string>());

        Assert.DoesNotContain("<script>", report.ReportHtml);
        Assert.Contains("&lt;script&gt;", report.ReportHtml);
    }
}
