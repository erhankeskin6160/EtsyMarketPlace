using System;
using System.Collections.Generic;
using System.Linq;

namespace EtsyMarketPlace.Application.Shipping;

/// <summary>
/// Küratörlü Etsy/3D baskı GTİP kataloğu ve gömülü ABD HTS (23.457 kod) arama servisi.
/// </summary>
public static class HsCodeCatalogSearchService
{
    private static readonly (string Code, string Category, string Description, string Keywords)[] CuratedHsCatalog =
    [
        ("3926400000", "3D Baskı & Figür", "Plastikten / PLA / Reçineden 3D Baskı Heykelcik, Biblolar ve Süs Eşyası", "3d print pla resin figure figurine statue decor miniature dragon"),
        ("3926909990", "3D Baskı & Aparat", "Plastikten Diğer Eşyalar (Stand, Tutucu, Organizer, Yedek Parça)", "plastic holder stand mount organizer clip bracket custom 3d"),
        ("9503007000", "Oyuncak & Hobi", "Plastik Oyuncaklar, Eklemli 3D Figürler (Articulated Fidget / Toy)", "toy fidget articulated flexi game puzzle"),
        ("9405210000", "Aydınlatma & Lamba", "LED Masa Lambası, Gece Lambası, Lithophane / 3D Baskı Aydınlatma", "lamp led light nightlight lithophane lampshade"),
        ("6912002510", "Seramik & Kupa", "Seramik / Porselen Kahve Kupası, Bardak ve Sofra Eşyası (Mug)", "mug cup ceramic coffee tea tableware"),
        ("4420190000", "Ahşap & Dekor", "Ahşap Dekoratif Süs Eşyası, Lazer Kesim Duvar Dekoru ve Heykelcik", "wood wooden laser cut sign wall art plaque"),
        ("7117199000", "Takı & Aksesuar", "Bijuteri, Kolye, Küpe, Bileklik ve Metal/Plastik Takılar", "jewelry necklace earring bracelet ring pendant charm"),
        ("7113110000", "Gümüş Takı", "925 Ayar Gümüş Takı ve Mücevherat (Kolye, Yüzük, Küpe)", "silver 925 sterling ring necklace jewelry"),
        ("6109100012", "Tekstil & Giyim", "Pamuklu Baskılı Tişört, Sweatshirt ve Örme Giyim Eşyası", "t-shirt shirt tee hoodie sweatshirt apparel cotton"),
        ("4202229000", "Çanta & Cüzdan", "Bez Çanta (Tote Bag), Deri/Tekstil Cüzdan ve Kılıf", "bag tote wallet pouch purse leather case"),
        ("4911910040", "Tablo & Poster", "Basılı Sanat Posteri, Kanvas Tablo, Fotoğraf ve Sticker", "poster print canvas art sticker decal paper"),
        ("8306290000", "Metal Dekor", "Adi Metalden Duvar Sanatı, Dekoratif Metal Tablo ve Heykelcik", "metal wall art iron steel decor sculpture"),
        ("3406000000", "Mum & Kokulu Ürün", "El Yapımı Soya Mumu, Dekoratif Kokulu Mum", "candle soy wax scented aroma"),
        ("6307909891", "Ev Tekstili", "Dekoratif Yastık Kılıfı, Makrome ve Dokuma Ev Tekstili", "pillow cushion macrame tapestry textile woven"),
        ("3924104000", "Mutfak & Sunum", "Plastik Mutfak Gereçleri, Kurabiye Kalıbı (Cookie Cutter)", "cookie cutter kitchen coaster tray")
    ];

    public static IReadOnlyList<HsCodeSearchItemDto> Search(string? query, int limit = 25)
    {
        int take = Math.Clamp(limit, 1, 50);
        string q = (query ?? string.Empty).Trim();
        string digitsOnly = new string(q.Where(char.IsDigit).ToArray());
        string lower = q.ToLowerInvariant();

        var results = new List<HsCodeSearchItemDto>();

        foreach (var item in CuratedHsCatalog)
        {
            if (string.IsNullOrWhiteSpace(q) ||
                (digitsOnly.Length > 0 && item.Code.Contains(digitsOnly, StringComparison.OrdinalIgnoreCase)) ||
                item.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Keywords.Contains(lower, StringComparison.OrdinalIgnoreCase) ||
                lower.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(tok =>
                    tok.Length >= 2 && (
                        item.Description.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                        item.Keywords.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                        item.Category.Contains(tok, StringComparison.OrdinalIgnoreCase))))
            {
                results.Add(new HsCodeSearchItemDto
                {
                    Code = item.Code,
                    FormattedCode = ShipEntegraHsCodeCatalog.Format(item.Code),
                    Category = item.Category,
                    Description = item.Description,
                    IsUsValidated = ShipEntegraHsCodeCatalog.IsUsCode(item.Code)
                });
            }
        }

        // Eğer kullanıcı rakam girdiyse gömülü 23.457 ABD HTS kataloğundan da eşleşmeleri ekle
        if (digitsOnly.Length >= 4 && results.Count < take)
        {
            string formattedPrefix = ShipEntegraHsCodeCatalog.Format(digitsOnly);
            try
            {
                var usMatches = ShipEntegraHsCodeCatalog.AllUsCodes
                    .Where(c => c.StartsWith(formattedPrefix, StringComparison.Ordinal))
                    .Take(take - results.Count);

                foreach (string formatted in usMatches)
                {
                    string rawDigits = new string(formatted.Where(char.IsDigit).ToArray());
                    if (results.Any(r => r.Code == rawDigits)) continue;

                    results.Add(new HsCodeSearchItemDto
                    {
                        Code = rawDigits,
                        FormattedCode = formatted,
                        Category = "ABD HTS Gümrük Kataloğu",
                        Description = $"ABD Gümrük Tarife Kodu ({formatted}) — Doğrulanmış HTS",
                        IsUsValidated = true
                    });
                }
            }
            catch
            {
                // HTS kataloğu okunamazsa küratörlü sonuçlarla devam edilir.
            }
        }

        return results.Take(take).ToList();
    }
}
