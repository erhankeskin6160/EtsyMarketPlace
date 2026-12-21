namespace EtsyMarketPlace.Application.Features.Logistics.Commands.CreateShippingProfile;

using System;
using EtsyMarketPlace.Application.Common.Localization;
using FluentValidation;

public class CreateShippingProfileValidator : AbstractValidator<CreateShippingProfileRequest>
{
    public CreateShippingProfileValidator()
    {
        RuleFor(x => x.Command)
            .NotNull()
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                "Kargo profili oluşturma komutu boş olamaz.",
                "Shipping profile creation command cannot be empty."));

        When(x => x.Command != null, () =>
        {
            RuleFor(x => x.Command.ShopId)
                .NotEmpty()
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Mağaza kimliği (Shop ID) belirtilmelidir.",
                    "Shop ID must be specified."));

            RuleFor(x => x.Command.Title)
                .NotEmpty()
                .MaximumLength(120)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Kargo profili adı boş olamaz ve en fazla 120 karakter olabilir.",
                    "Shipping profile title is required and cannot exceed 120 characters."));

            RuleFor(x => x.Command.OriginCountryIso)
                .NotEmpty()
                .Length(2)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Çıkış ülkesi 2 harfli ISO kodu olmalıdır (ör. TR, US).",
                    "Origin country must be a 2-letter ISO code (e.g. TR, US)."));

            When(x => string.Equals(x.Command.OriginCountryIso?.Trim(), "US", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(x.Command.OriginCountryIso?.Trim(), "CA", StringComparison.OrdinalIgnoreCase), () =>
            {
                RuleFor(x => x.Command.OriginPostalCode)
                    .NotEmpty()
                    .WithMessage(_ => ValidationMessageLocalizer.Pick(
                        "ABD (US) ve Kanada (CA) çıkışlı profillerde posta kodu zorunludur.",
                        "Origin postal code is required for US and CA origin countries."));
            });

            RuleFor(x => x.Command.PrimaryCost)
                .GreaterThanOrEqualTo(0m)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "İlk ürün kargo ücreti negatif olamaz.",
                    "Primary shipping cost cannot be negative."));

            RuleFor(x => x.Command.SecondaryCost)
                .GreaterThanOrEqualTo(0m)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Ek ürün kargo ücreti negatif olamaz.",
                    "Secondary shipping cost cannot be negative."));

            RuleFor(x => x.Command.MinDeliveryDays)
                .InclusiveBetween(1, 45)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "En az teslimat süresi 1 ile 45 iş günü arasında olmalıdır.",
                    "Minimum delivery days must be between 1 and 45."));

            RuleFor(x => x.Command.MaxDeliveryDays)
                .InclusiveBetween(1, 45)
                .GreaterThanOrEqualTo(x => x.Command.MinDeliveryDays)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "En fazla teslimat süresi en az teslimat süresinden küçük olamaz ve 45 günü geçemez.",
                    "Maximum delivery days must be >= minimum delivery days and at most 45."));

            RuleFor(x => x.Command)
                .Must(c => string.IsNullOrWhiteSpace(c.DestinationCountryIso) || string.IsNullOrWhiteSpace(c.DestinationRegion))
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Hedef ülke ve hedef bölge aynı anda seçilemez.",
                    "Destination country and destination region cannot both be set."));
        });
    }
}
