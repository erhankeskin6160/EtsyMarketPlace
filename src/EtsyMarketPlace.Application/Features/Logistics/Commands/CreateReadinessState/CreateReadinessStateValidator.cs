namespace EtsyMarketPlace.Application.Features.Logistics.Commands.CreateReadinessState;

using System;
using EtsyMarketPlace.Application.Common.Localization;
using FluentValidation;

public class CreateReadinessStateValidator : AbstractValidator<CreateReadinessStateRequest>
{
    public CreateReadinessStateValidator()
    {
        RuleFor(x => x.Command)
            .NotNull()
            .WithMessage(_ => ValidationMessageLocalizer.Pick(
                "Hazırlık süresi oluşturma komutu boş olamaz.",
                "Readiness state creation command cannot be empty."));

        When(x => x.Command != null, () =>
        {
            RuleFor(x => x.Command.ShopId)
                .NotEmpty()
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Mağaza kimliği (Shop ID) belirtilmelidir.",
                    "Shop ID must be specified."));

            RuleFor(x => x.Command.ReadinessState)
                .NotEmpty()
                .Must(s => string.Equals(s?.Trim(), "ready_to_ship", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(s?.Trim(), "made_to_order", StringComparison.OrdinalIgnoreCase))
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Hazırlık türü 'ready_to_ship' (Hazır Stok) veya 'made_to_order' (Siparişe Özel) olmalıdır.",
                    "Readiness state must be 'ready_to_ship' or 'made_to_order'."));

            RuleFor(x => x.Command.MinProcessingTime)
                .InclusiveBetween(1, 10)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "En az hazırlık süresi 1 ile 10 arasında olmalıdır.",
                    "Minimum processing time must be between 1 and 10."));

            RuleFor(x => x.Command.MaxProcessingTime)
                .InclusiveBetween(1, 10)
                .GreaterThanOrEqualTo(x => x.Command.MinProcessingTime)
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "En fazla hazırlık süresi en az süreden küçük olamaz ve 10'u geçemez.",
                    "Maximum processing time must be >= minimum processing time and at most 10."));

            RuleFor(x => x.Command.ProcessingTimeUnit)
                .Must(u => string.IsNullOrWhiteSpace(u) ||
                           string.Equals(u.Trim(), "days", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(u.Trim(), "business_days", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(u.Trim(), "weeks", StringComparison.OrdinalIgnoreCase))
                .WithMessage(_ => ValidationMessageLocalizer.Pick(
                    "Süre birimi 'days' (iş günü) veya 'weeks' (hafta) olmalıdır.",
                    "Processing time unit must be 'days' or 'weeks'."));
        });
    }
}
