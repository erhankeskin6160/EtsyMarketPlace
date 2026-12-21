using EtsyMarketPlace.Application.Common.Localization;
using FluentValidation;
using System;

namespace EtsyMarketPlace.Application.ListingOptimization.Validation;

public sealed class FastListingPublishCommandValidator : AbstractValidator<FastListingPublishCommand>
{
    private const int MaxTitleLength = 140;
    private const int MaxTagCount = 13;
    private const int MaxTagLength = 20;
    private const int MaxVariationCombinations = 70;

    public FastListingPublishCommandValidator()
    {
        RuleFor(x => x.ShopId)
            .NotEmpty()
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                "Mağaza kimliği (Shop ID) belirtilmedi.",
                "Shop ID was not specified."));

        RuleFor(x => x.Title)
            .NotEmpty()
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                "Ürün başlığı zorunludur.",
                "Product title is required."))
            .MaximumLength(MaxTitleLength)
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                $"Ürün başlığı en fazla {MaxTitleLength} karakter olabilir.",
                $"Product title can be at most {MaxTitleLength} characters."));

        RuleFor(x => x.Price)
            .GreaterThan(0)
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                "Fiyat 0'dan büyük bir değer olmalıdır.",
                "Price must be greater than 0."));

        RuleFor(x => x.Quantity)
            .GreaterThan(0)
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                "Stok adedi en az 1 olmalıdır.",
                "Stock quantity must be at least 1."));

        When(x => x.Tags != null && x.Tags.Count > 0, () =>
        {
            RuleFor(x => x.Tags!.Count)
                .LessThanOrEqualTo(MaxTagCount)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    $"Etsy kurallarına göre en fazla {MaxTagCount} etiket girilebilir.",
                    $"Per Etsy rules, at most {MaxTagCount} tags can be entered."));

            RuleForEach(x => x.Tags)
                .MaximumLength(MaxTagLength)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    $"Her bir etiket en fazla {MaxTagLength} karakter olabilir.",
                    $"Each tag can be at most {MaxTagLength} characters."));
        });

        When(x => x.VariationGroups != null && x.VariationGroups.Count > 0, () =>
        {
            RuleFor(x => x.VariationGroups)
                .Must(groups =>
                {
                    if (groups == null || groups.Count == 0) return true;
                    var total = groups.Aggregate(1, (acc, g) => acc * Math.Max(1, g.Values.Count));
                    return total <= MaxVariationCombinations;
                })
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    $"Varyasyon kombinasyon sayısı Etsy üst limiti olan {MaxVariationCombinations}'i aşamaz.",
                    $"Number of variation combinations cannot exceed the Etsy maximum limit of {MaxVariationCombinations}."));
        });

        When(x => x.PersonalizationQuestions != null, () =>
        {
            RuleFor(x => x.PersonalizationQuestions!.Count)
                .LessThanOrEqualTo(5)
                .WithMessage("Etsy allows a maximum of 5 personalization questions.");

            RuleForEach(x => x.PersonalizationQuestions).ChildRules(question =>
            {
                question.RuleFor(q => q.QuestionText)
                    .NotEmpty()
                    .MaximumLength(45);

                question.RuleFor(q => q.QuestionType)
                    .Must(type => type is "text_input" or "dropdown")
                    .WithMessage("Question type must be text_input or dropdown.");

                question.RuleFor(q => q.Instructions)
                    .MaximumLength(120)
                    .When(q => q.Instructions != null);

                question.RuleFor(q => q)
                    .Must(q => q.QuestionType != "dropdown" || q.Instructions == null)
                    .WithMessage("Dropdown personalization questions must not include instructions.");

                question.RuleFor(q => q.MaxAllowedCharacters)
                    .Must((q, count) => q.QuestionType != "text_input" || count is >= 1 and <= 1024)
                    .WithMessage("Text input questions require max_allowed_characters between 1 and 1024.");

                question.RuleFor(q => q.MaxAllowedCharacters)
                    .Must((q, count) => q.QuestionType != "dropdown" || count == null)
                    .WithMessage("Dropdown questions must not include max_allowed_characters.");

                question.RuleFor(q => q.Options)
                    .Must((q, options) => q.QuestionType != "dropdown" || (options != null && options.Count >= 2 && options.All(option => !string.IsNullOrWhiteSpace(option))))
                    .WithMessage("Dropdown questions require at least two non-empty options.");

                question.RuleFor(q => q.Options)
                    .Must((q, options) => q.QuestionType != "dropdown" || options == null || options.All(option => option.Trim().Length <= 20))
                    .WithMessage("Dropdown options can be at most 20 characters each (Etsy limit).");

                question.RuleFor(q => q.Options)
                    .Must((q, options) => q.QuestionType != "dropdown" || options == null ||
                        options.Select(option => option.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == options.Count)
                    .WithMessage("Dropdown options must be unique.");

                question.RuleFor(q => q.Options)
                    .Must((q, options) => q.QuestionType != "text_input" || options == null || options.Count == 0)
                    .WithMessage("Text input questions must not include dropdown options.");

                question.RuleFor(q => q.AddOnPrice)
                    .Must((q, price) => price == null || (q.QuestionType == "text_input" && !q.Required && price >= 0.20m && price <= 500.00m && decimal.Round(price.Value, 2) == price.Value))
                    .WithMessage("add_on_price is allowed only for optional text_input questions and must be between 0.20 and 500.00 USD with at most two decimal places.");
            });
        });
    }
}
