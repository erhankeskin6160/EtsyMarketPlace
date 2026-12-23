namespace EtsyMarketPlace.Application.Features.Admin.Validators;

using System;
using System.Linq;
using EtsyMarketPlace.Application.Features.Admin.Commands.ResetUserPassword;
using EtsyMarketPlace.Application.Features.Admin.Commands.UpdateUser;
using FluentValidation;

public sealed class UpdateUserCommandValidator : AbstractValidator<UpdateUserCommandRequest>
{
    private static readonly string[] AllowedRoles = ["Admin", "SuperAdmin", "StoreOwner", "Demo", "Operator"];

    public UpdateUserCommandValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty()
            .WithMessage("Kullanıcı ID zorunludur.");

        RuleFor(x => x.Request)
            .NotNull()
            .WithMessage("Güncelleme verisi boş olamaz.");

        When(x => x.Request is not null, () =>
        {
            RuleFor(x => x.Request.Email)
                .NotEmpty()
                .EmailAddress()
                .WithMessage("Geçerli bir e-posta adresi girilmelidir.");

            RuleFor(x => x.Request.Role)
                .NotEmpty()
                .Must(role => AllowedRoles.Contains(role.Trim(), StringComparer.OrdinalIgnoreCase))
                .WithMessage("Geçersiz kullanıcı rolü.");

            RuleFor(x => x.Request.MonthlyAiTokenQuota)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Aylık AI token kotası negatif olamaz.");
        });
    }
}

public sealed class ResetUserPasswordCommandValidator : AbstractValidator<ResetUserPasswordCommandRequest>
{
    public ResetUserPasswordCommandValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty()
            .WithMessage("Kullanıcı ID zorunludur.");

        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .MinimumLength(6)
            .MaximumLength(128)
            .WithMessage("Yeni şifre 6 ile 128 karakter arasında olmalıdır.");
    }
}
