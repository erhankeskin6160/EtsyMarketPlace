namespace EtsyMarketPlace.Application.Features.Logistics.Navlungo;

using System;
using EtsyMarketPlace.Domain.Shipping;
using FluentValidation;

public sealed class NavlungoStoreAddressValidator : AbstractValidator<NavlungoStoreAddress>
{
    public NavlungoStoreAddressValidator()
    {
        RuleFor(x => x.Type)
            .NotEmpty()
            .Must(t => string.Equals(t, "Individual", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(t, "Corporate", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Adres tipi 'Individual' (Bireysel) veya 'Corporate' (Kurumsal) olmalıdır.");

        RuleFor(x => x.IdentificationNumber)
            .NotEmpty().WithMessage("TC Kimlik No veya Vergi Kimlik No zorunludur.")
            .Length(10, 11).WithMessage("TCKN 11 hane, VKN 10 hane olmalıdır.");

        RuleFor(x => x.TaxOffice)
            .NotEmpty()
            .When(x => string.Equals(x.Type, "Corporate", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Kurumsal adreslerde Vergi Dairesi zorunludur.");

        RuleFor(x => x.CompanyName)
            .NotEmpty()
            .When(x => string.Equals(x.Type, "Corporate", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Kurumsal adreslerde Şirket Ünvanı zorunludur.");

        RuleFor(x => x.ContactName).NotEmpty().WithMessage("İletişim kişi adı zorunludur.");
        RuleFor(x => x.ContactPhone).NotEmpty().WithMessage("Telefon numarası zorunludur.");
        RuleFor(x => x.ContactMail).NotEmpty().EmailAddress().WithMessage("Geçerli bir e-posta adresi giriniz.");
        RuleFor(x => x.CountryCode).NotEmpty().Length(2).WithMessage("Ülke kodu 2 harfli ISO formatında olmalıdır (ör. TR).");
        RuleFor(x => x.City).NotEmpty().WithMessage("Şehir bilgisi zorunludur.");
        RuleFor(x => x.Town).NotEmpty().WithMessage("İlçe bilgisi zorunludur.");
        RuleFor(x => x.PostalCode).NotEmpty().WithMessage("Posta kodu zorunludur.");

        RuleFor(x => x.FirstLine)
            .NotEmpty().WithMessage("Adres satırı 1 zorunludur.")
            .MinimumLength(10).WithMessage("Navlungo kuralı gereği adres satırı en az 10 karakter olmalıdır.")
            .MaximumLength(30).WithMessage("Navlungo kuralı gereği adres satırı en fazla 30 karakter olmalıdır.");

        RuleFor(x => x.SecondLine)
            .MaximumLength(30).When(x => !string.IsNullOrWhiteSpace(x.SecondLine))
            .WithMessage("Adres satırı 2 en fazla 30 karakter olmalıdır.");

        RuleFor(x => x.ThirdLine)
            .MaximumLength(30).When(x => !string.IsNullOrWhiteSpace(x.ThirdLine))
            .WithMessage("Adres satırı 3 en fazla 30 karakter olmalıdır.");
    }
}

public sealed class CreateNavlungoStoreCommandValidator : AbstractValidator<CreateNavlungoStoreCommand>
{
    public CreateNavlungoStoreCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Mağaza adı zorunludur.")
            .MaximumLength(100).WithMessage("Mağaza adı en fazla 100 karakter olabilir.");

        RuleFor(x => x.StoreAddress)
            .NotNull().WithMessage("Gönderici mağaza adresi zorunludur.")
            .SetValidator(new NavlungoStoreAddressValidator());

        When(x => !x.InvoiceSameAsStore && x.InvoiceAddress is not null, () =>
        {
            RuleFor(x => x.InvoiceAddress!)
                .SetValidator(new NavlungoStoreAddressValidator());
        });
    }
}

public sealed class SyncNavlungoStoreIossCommandValidator : AbstractValidator<SyncNavlungoStoreIossCommand>
{
    public SyncNavlungoStoreIossCommandValidator()
    {
        RuleFor(x => x.IossNumber)
            .Must(NavlungoEuPidCompliancePolicy.IsValidIossNumber)
            .When(x => !string.IsNullOrWhiteSpace(x.IossNumber))
            .WithMessage("IOSS numarası 'IM' ile başlamalı ve toplam 12 karakter olmalıdır (ör. IM3720000224).");
    }
}

public sealed class SaveNavlungoAdminAppConfigCommandValidator : AbstractValidator<SaveNavlungoAdminAppConfigCommand>
{
    public SaveNavlungoAdminAppConfigCommandValidator()
    {
        RuleFor(x => x.Config).NotNull().WithMessage("Yapılandırma bilgisi boş olamaz.");
        When(x => x.Config is not null, () =>
        {
            RuleFor(x => x.Config.Environment)
                .NotEmpty()
                .Must(e => string.Equals(e?.Trim(), "Qa", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(e?.Trim(), "Production", StringComparison.OrdinalIgnoreCase))
                .WithMessage("Ortam 'Qa' veya 'Production' olmalıdır.");

            RuleFor(x => x.Config.ClientId)
                .NotEmpty().WithMessage("Navlungo Client ID zorunludur.");
        });
    }
}
