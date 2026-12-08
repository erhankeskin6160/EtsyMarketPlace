namespace EtsyMarketPlace.Application.Tests;

using EtsyMarketPlace.Application.ListingOptimization;
using Xunit;

public sealed class ListingDraftInstructionBuilderTests
{
    [Fact]
    public void BuildSystemInstruction_ContainsEtsySellerHandbookReference()
    {
        var instruction = ListingDraftInstructionBuilder.BuildSystemInstruction();

        Assert.Contains("Etsy", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("JSON", instruction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildSystemInstruction_EnforcesJsonOnlyResponse()
    {
        var instruction = ListingDraftInstructionBuilder.BuildSystemInstruction();

        Assert.Contains("valid JSON only", instruction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsTargetKeyword()
    {
        var input = new ListingOptimizationInput(
            "Dragon wall art",
            "A fantasy decor item",
            ["dragon art", "wall decor"],
            "dragon wall decor");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("dragon wall decor", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsCurrentTitleAndTags()
    {
        var input = new ListingOptimizationInput(
            "Resin dragon bust",
            "Hand painted bust",
            ["resin bust", "dragon figure"],
            "dragon bust");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("Resin dragon bust", prompt);
        Assert.Contains("resin bust", prompt);
        Assert.Contains("dragon figure", prompt);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsJsonSchemaKeys()
    {
        var input = new ListingOptimizationInput(
            "Test title",
            "Test description",
            ["test tag"],
            "test keyword");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("title_suggestions", prompt);
        Assert.Contains("tag_suggestions", prompt);
        Assert.Contains("material_suggestions", prompt);
        Assert.Contains("description_draft", prompt);
        Assert.Contains("risk_warnings", prompt);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsTagRules()
    {
        var input = new ListingOptimizationInput(
            "Test",
            "Test",
            ["tag1"],
            "keyword");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("13", prompt);
        Assert.Contains("20 characters", prompt);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsTitleCharacterLimit()
    {
        var input = new ListingOptimizationInput(
            "Test",
            "Test",
            ["tag1"],
            "keyword");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("140 characters", prompt);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsTurkishRiskWarningInstruction()
    {
        var input = new ListingOptimizationInput(
            "Test",
            "Test",
            ["tag1"],
            "keyword");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("Turkish", prompt);
    }

    [Fact]
    public void BuildOptimizationPrompt_ContainsEtsyKnowledgeBaseRules()
    {
        var input = new ListingOptimizationInput(
            "Test",
            "Test",
            ["tag1"],
            "keyword");

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("Etsy listing knowledge", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildCreationPrompt_IncludesProductTypeForDigital()
    {
        var prompt = ListingDraftInstructionBuilder.BuildCreationPrompt(
            "SVG file dragon art",
            "Instant download vector file",
            ["svg file", "dragon svg"],
            "dragon svg",
            productType: "Dijital urun");

        Assert.Contains("digital download", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("file format", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildCreationPrompt_IncludesProductTypeForPhysical()
    {
        var prompt = ListingDraftInstructionBuilder.BuildCreationPrompt(
            "Resin dragon figure",
            "Hand painted collectible",
            ["resin figure"],
            "dragon figure",
            productType: "Fiziksel urun");

        Assert.Contains("physical product", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("dimensions", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildCreationPrompt_IncludesCategoryWhenProvided()
    {
        var prompt = ListingDraftInstructionBuilder.BuildCreationPrompt(
            "Dragon bust",
            "Fantasy sculpture",
            ["dragon bust"],
            "dragon bust",
            category: "Sculptures & Figurines");

        Assert.Contains("Sculptures & Figurines", prompt);
    }

    [Fact]
    public void BuildCreationPrompt_OmitsProductTypeWhenNull()
    {
        var prompt = ListingDraftInstructionBuilder.BuildCreationPrompt(
            "Dragon bust",
            "Fantasy sculpture",
            ["dragon bust"],
            "dragon bust");

        Assert.DoesNotContain("Product type:", prompt);
        Assert.DoesNotContain("digital download", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("physical product", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildResponseSchemaInstruction_SpecifiesAllRequiredKeys()
    {
        var schema = ListingDraftInstructionBuilder.BuildResponseSchemaInstruction();

        Assert.Contains("title_suggestions", schema);
        Assert.Contains("tag_suggestions", schema);
        Assert.Contains("material_suggestions", schema);
        Assert.Contains("description_draft", schema);
        Assert.Contains("risk_warnings", schema);
        Assert.Contains("current_seo_score", schema);
        Assert.Contains("optimized_seo_score", schema);
        Assert.Contains("seo_critique", schema);
    }

    [Fact]
    public void BuildFieldRules_ContainsMaterialAuthenticityConstraint()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("Never invent materials", rules, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildFieldRules_ForbidsGenericDescriptionPhrases()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("Etsy-ready product listing", rules);
    }

    [Fact]
    public void BuildCreationPrompt_ContainsAllJsonSchemaKeys()
    {
        var prompt = ListingDraftInstructionBuilder.BuildCreationPrompt(
            "Test",
            "Test",
            ["tag"],
            "keyword");

        Assert.Contains("title_suggestions", prompt);
        Assert.Contains("tag_suggestions", prompt);
        Assert.Contains("material_suggestions", prompt);
        Assert.Contains("description_draft", prompt);
        Assert.Contains("risk_warnings", prompt);
    }

    [Fact]
    public void BuildSystemInstruction_EnforcesMultilingualTurkishToEnglishOutput()
    {
        var instruction = ListingDraftInstructionBuilder.BuildSystemInstruction();

        Assert.Contains("TURKISH", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ENGLISH", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CRITICAL MULTILINGUAL & TRANSLATION RULES", instruction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildFieldRules_EnforcesMultilingualComprehensionAndEnglishOutputs()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("MULTILINGUAL INPUT & ENGLISH OUTPUT", rules);
        Assert.Contains("All in English", rules);
    }

    [Fact]
    public void BuildFieldRules_EnforcesMobileFrontLoadingAndFullLengthTitleRules()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("FRONT-LOADING (FIRST 40-55 CHARS)", rules);
        Assert.Contains("MAXIMUM CAPACITY & FULL LENGTH (STRICT TARGET: 130-139 CHARACTERS)", rules);
        Assert.Contains("Never produce a title shorter than 120 characters", rules);
    }

    [Fact]
    public void BuildFieldRules_ForbidsRoboticBoilerplateTemplates_AndAllowsCreativeFreedom()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("COMPLETE CREATIVE FREEDOM & UNIQUE VOICE", rules);
        Assert.Contains("NEVER force products into a rigid, robotic copy-paste template", rules);
        Assert.Contains("AS AN EXPERT COPYWRITER, DECIDE THE BEST STRUCTURE, TONE, AND FORMAT YOURSELF", rules);
    }

    [Fact]
    public void BuildFieldRules_MandatesPreservingAllRealSpecsAndDetails()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("PRESERVE ALL REAL SPECIFICATIONS & DETAILS", rules);
        Assert.Contains("Never drop or omit user-provided technical specs", rules);
    }

    [Fact]
    public void BuildFieldRules_ContainsSeoScoreAndCritiqueRules()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("current_seo_score & optimized_seo_score", rules);
        Assert.Contains("seo_critique", rules);
    }

    [Fact]
    public void BuildFieldRules_EnforcesTwoZoneArchitectureMandateForTitles()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("TWO-ZONE ARCHITECTURE MANDATE", rules);
        Assert.Contains("ZONE 1: FRONT-LOADING", rules);
        Assert.Contains("ZONE 2: MAXIMUM CAPACITY", rules);
    }

    [Fact]
    public void BuildFieldRules_EnforcesBuyerObjectionsAndFiveClarityPillars()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("BUYER OBJECTIONS & PRE-PURCHASE CLARITY MANDATE", rules);
        Assert.Contains("$30-$160+", rules);
        Assert.Contains("1. Exact Sizing & How to Measure", rules);
        Assert.Contains("flexible measuring tape", rules, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Personalization", rules);
        Assert.Contains("2. Mechanism, Electronics & Power", rules);
        Assert.Contains("NO battery, NO light, and NO sound effects", rules);
        Assert.Contains("3. What Is in the Box", rules);
        Assert.Contains("4. Material, Surface Craftsmanship & Handmade Reality", rules);
        Assert.Contains("5. Protective Packaging, Assembly & Dispatch Readiness", rules);
    }

    [Fact]
    public void BuildFieldRules_EnforcesAntiHallucinationAndMissingCustomerInfoWarnings()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("STRICT ANTI-HALLUCINATION & SELLER WARNING RULE", rules);
        Assert.Contains("Eksik Müşteri Bilgisi:", rules);
        Assert.Contains("risk_warnings", rules);
    }

    [Fact]
    public void BuildFieldRules_EnforcesEtsyPlainTextFormatAndForbidsMarkdown()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("ETSY PLAIN-TEXT FORMAT RULE", rules);
        Assert.Contains("\"**\"", rules);
        Assert.Contains("\"__\"", rules);
        Assert.Contains("\"#\"", rules);
        Assert.Contains("UPPERCASE", rules);
        Assert.Contains("• ", rules);
    }

    [Fact]
    public void BuildCreationPrompt_PhysicalProduct_DoesNotEncourageHallucinatedWeightEstimates()
    {
        var prompt = ListingDraftInstructionBuilder.BuildCreationPrompt(
            "3D printed sci-fi prop",
            "PLA hand painted prop",
            ["sci fi prop"],
            "sci fi prop",
            productType: "Fiziksel urun");

        Assert.DoesNotContain("weight estimates", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("risk_warnings", prompt);
    }

    [Fact]
    public void BuildOptimizationPrompt_WhenImagePathsProvided_IncludesMultimodalVisualInspectionMandate()
    {
        var input = new ListingOptimizationInput(
            Title: "3D Printed Dragon Statue",
            Description: "Hand painted PLA Plus",
            Tags: ["dragon statue"],
            TargetKeyword: "dragon statue",
            ImagePaths: ["photo1.jpg", "photo2.jpg"]);

        var prompt = ListingDraftInstructionBuilder.BuildOptimizationPrompt(input);

        Assert.Contains("MULTIMODAL PRODUCT PHOTOS ATTACHED (2 image(s))", prompt);
        Assert.Contains("stand/base visible", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Eksik Müşteri Bilgisi:", prompt);
    }

    [Fact]
    public void BuildSystemInstruction_IncludesGeoAndConversionMarketingPositioning()
    {
        var instruction = ListingDraftInstructionBuilder.BuildSystemInstruction();

        Assert.Contains("GEO (Generative Engine Optimization", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Etsy Gift Mode", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("NOT to literally translate", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ANTICIPATORY BUYER Q&A", instruction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildFieldRules_EnforcesGeoDiscoveryAndAnticipatoryBuyerFaq()
    {
        var rules = ListingDraftInstructionBuilder.BuildFieldRules();

        Assert.Contains("GEO (GENERATIVE ENGINE OPTIMIZATION) & AI DISCOVERY MANDATE", rules);
        Assert.Contains("ChatGPT Search", rules, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHO IT IS PERFECT FOR", rules);
        Assert.Contains("STYLING AND PLACEMENT IDEAS", rules);
        Assert.Contains("FREQUENTLY ASKED QUESTIONS", rules);
    }
}
