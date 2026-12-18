namespace EtsyMarketPlace.Application.ListingOptimization;

using System.Text.RegularExpressions;

public sealed class ListingOptimizationService
{
    private static readonly Regex WordRegex = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "the", "for", "with", "from", "your", "you", "this", "that", "of", "to", "in", "on", "or", "a", "an",
        "ve", "ile", "icin", "bir", "bu", "da", "de", "veya", "pdf", "svg", "png",
    };

    private static readonly string[] RiskTerms =
    [
        "disney", "marvel", "dc", "pokemon", "nintendo", "harry potter", "star wars", "lotr", "lord of the rings",
        "ben 10", "omnitrix", "minecraft", "valorant", "spiderman", "spider-man", "batman", "superman",
        "captain america", "iron man", "hulk", "naruto", "demon slayer", "god of war",
    ];

    public ListingOptimizationResult Optimize(ListingOptimizationInput input)
    {
        var sanitizedTitle = SanitizeSourceTitle(input.Title);
        var sanitizedDescription = SanitizeSourceDescription(input.Description);
        input = input with { Title = sanitizedTitle, Description = sanitizedDescription };

        var targetTerms = Tokenize(input.TargetKeyword).ToList();
        var titleTerms = Tokenize(input.Title).ToList();
        var descriptionTerms = Tokenize(input.Description).ToList();
        var tagTerms = input.Tags.SelectMany(Tokenize).ToList();
        var allTerms = titleTerms.Concat(descriptionTerms).Concat(tagTerms).ToList();
        var strongTerms = BuildStrongTerms(targetTerms, titleTerms, tagTerms);
        var missingTerms = strongTerms
            .Where(term => !ContainsTerm(allTerms, term))
            .Take(8)
            .ToList();
        var suggestedTags = BuildTagSuggestions(input, strongTerms);
        var suggestedTitles = BuildTitleSuggestions(input, strongTerms, suggestedTags);
        var suggestedMaterials = BuildMaterialSuggestions(input);
        var descriptionDraft = BuildDescriptionDraft(input, strongTerms, suggestedTags);
        var currentScore = Score(input.Title, input.Description, input.Tags, targetTerms);
        var optimizedScore = Score(
            suggestedTitles.FirstOrDefault() ?? input.Title,
            descriptionDraft,
            suggestedTags,
            targetTerms);
        var risks = BuildRiskWarnings(input);
        var critique = BuildSeoCritique(input, currentScore, optimizedScore, missingTerms, suggestedTags, risks);

        return new ListingOptimizationResult(
            currentScore,
            Math.Max(currentScore, Math.Max(85, optimizedScore)),
            suggestedTitles,
            suggestedTags,
            suggestedMaterials,
            descriptionDraft,
            missingTerms,
            risks,
            BuildChecklist(input, currentScore, optimizedScore, suggestedTags, missingTerms),
            ExecutedProvider: "Offline",
            ExecutedModel: "RuleBased",
            IsFallback: false,
            FallbackReason: null,
            SeoCritique: critique);
    }

    private static int Score(string title, string description, IReadOnlyList<string> tags, IReadOnlyList<string> targetTerms)
    {
        var score = 0m;
        var titleTerms = Tokenize(title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tagText = string.Join(' ', tags);
        var tagTerms = Tokenize(tagText).ToHashSet(StringComparer.OrdinalIgnoreCase);

        score += title.Length is >= 55 and <= 135 ? 22 : title.Length is >= 35 and <= 140 ? 15 : 7;
        score += targetTerms.Count > 0 && targetTerms.All(titleTerms.Contains) ? 18 : targetTerms.Count(term => titleTerms.Contains(term)) * 6;
        score += tags.Count >= 13 ? 18 : tags.Count * 18m / 13m;
        score += tags.Count(tag => tag.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2) >= 5 ? 12 : 6;
        score += targetTerms.Count > 0 && targetTerms.Any(tagTerms.Contains) ? 12 : 0;
        score += description.Length >= 500 ? 12 : description.Length >= 250 ? 8 : 3;
        score += tags.All(tag => tag.Length <= 20) ? 6 : 0;
        return (int)Math.Round(Math.Clamp(score, 0m, 100m));
    }

    private static IReadOnlyList<string> BuildStrongTerms(
        IReadOnlyList<string> targetTerms,
        IReadOnlyList<string> titleTerms,
        IReadOnlyList<string> tagTerms)
    {
        return targetTerms
            .Concat(titleTerms)
            .Concat(tagTerms)
            .Where(term => term.Length > 2 && !StopWords.Contains(term))
            .GroupBy(term => term, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => targetTerms.Contains(group.Key, StringComparer.OrdinalIgnoreCase) ? 100 + group.Count() : group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Key)
            .Take(18)
            .ToList();
    }

    private static IReadOnlyList<string> BuildTagSuggestions(ListingOptimizationInput input, IReadOnlyList<string> strongTerms)
    {
        // CRITICAL: Use ONLY title+keyword for theme detection — NOT the full blob including old tags/description.
        // Old tags from Etsy may contain completely unrelated product keywords (e.g. "space", "astronaut", "gaming")
        // from a previous mis-categorized listing, which would incorrectly trigger wrong theme buckets.
        var fullBlob = $"{input.Title} {input.TargetKeyword} {string.Join(' ', input.Tags)} {input.Description}".ToLowerInvariant();
        var themeBlob = $"{input.Title} {input.TargetKeyword}".ToLowerInvariant(); // Theme matching: title+keyword only
        var titleTerms = Tokenize(input.Title).ToList();
        var candidateList = new List<string>();

        // 1. Hedef anahtar kelime
        var targetNorm = NormalizeTag(input.TargetKeyword);
        if (targetNorm.Length is >= 4 and <= 20 && targetNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
        {
            candidateList.Add(targetNorm);
        }

        // 2. Mevcut etiketlerden sadece en güçlü/alakalı en fazla 2 tanesini tohum (seed) olarak koru.
        // Asla 13 etiketin tamamını kopyalama! Kalan boşlukları taze, yüksek aranma potansiyelli varyasyonlarla doldur.
        var seedTags = input.Tags
            .Select(NormalizeTag)
            .Where(norm => norm.Length is >= 4 and <= 20 && norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
            .Where(norm => !norm.Equals(targetNorm, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        candidateList.AddRange(seedTags);

        // 3. Başlıktan 2'li ve 3'lü ardışık kelime öbekleri (N-gram)
        for (int i = 0; i < titleTerms.Count; i++)
        {
            if (i + 1 < titleTerms.Count)
            {
                var twoWord = $"{titleTerms[i]} {titleTerms[i + 1]}";
                if (twoWord.Length is >= 5 and <= 20) candidateList.Add(twoWord);
            }
            if (i + 2 < titleTerms.Count)
            {
                var threeWord = $"{titleTerms[i]} {titleTerms[i + 1]} {titleTerms[i + 2]}";
                if (threeWord.Length is >= 8 and <= 20) candidateList.Add(threeWord);
            }
        }

        // 4. Ürün Temasına Özel Zengin Facet Tagleri (Uzay, Lamba, Çocuk Odası, Müzik, Mutfak, Takı, Dekor vb.)
        // IMPORTANT: Uses themeBlob (title+keyword only) — not fullBlob — to avoid false positive theme matches
        // from irrelevant words in old Etsy tags/description of unrelated products.
        var themeTags = GetThemeSpecificTags(themeBlob);
        candidateList.AddRange(themeTags);

        // 5. Malzeme & İşçilik Facet Tagleri
        var materials = BuildMaterialSuggestions(input);
        foreach (var mat in materials)
        {
            candidateList.Add($"handmade {mat}");
            candidateList.Add($"{mat} art piece");
            candidateList.Add($"custom {mat} craft");
        }

        // 6. Ürünün kendi güçlü kelimelerinden 2'li kombinasyonlar (Ürüne %100 özgün SEO tagleri)
        for (int i = 0; i < strongTerms.Count; i++)
        {
            for (int j = i + 1; j < strongTerms.Count; j++)
            {
                var pair = $"{strongTerms[i]} {strongTerms[j]}";
                if (pair.Length is >= 5 and <= 20) candidateList.Add(pair);
            }
        }

        // 7. Ürüne Özel Alıcı, Hediye ve Sergileme Facet Tagleri
        var primaryKey = strongTerms.FirstOrDefault() ?? "artisan";
        candidateList.Add($"{primaryKey} gift idea");
        candidateList.Add($"{primaryKey} collector");
        candidateList.Add($"{primaryKey} display");
        candidateList.Add($"unique {primaryKey}");

        // 9. Kalan mevcut etiketleri en sona yedek olarak ekle (eğer başka alternatif bulunamazsa devreye girer)
        foreach (var tag in input.Tags.Skip(2))
        {
            var norm = NormalizeTag(tag);
            if (norm.Length is >= 4 and <= 20 && norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
            {
                candidateList.Add(norm);
            }
        }

        // Frequency Cap & Diversity Algoritması (Tekrarları önleme)
        return FilterByFrequencyCap(candidateList, 13);
    }

    private static IReadOnlyList<string> FilterByFrequencyCap(IEnumerable<string> candidates, int targetCount = 13)
    {
        var accepted = new List<string>();
        var wordCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var cleanedCandidates = candidates
            .Select(c => c.Trim().ToLowerInvariant())
            .Where(c => c.Length is >= 4 and <= 20 && c.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 1. Geçiş: Her anlamlı kelimenin en fazla 2 kez geçmesine izin ver
        foreach (var cand in cleanedCandidates)
        {
            var words = Tokenize(cand).ToList();
            if (words.Any(w => wordCounts.TryGetValue(w, out var count) && count >= 2))
            {
                continue; // Kök kelime zaten 2 kez kullanılmış, çeşitlilik için atla!
            }

            accepted.Add(cand);
            foreach (var w in words)
            {
                wordCounts[w] = wordCounts.GetValueOrDefault(w) + 1;
            }

            if (accepted.Count >= targetCount) break;
        }

        // 2. Geçiş: Eğer 13 tag dolmadıysa, sınırı 3'e esnet
        if (accepted.Count < targetCount)
        {
            foreach (var cand in cleanedCandidates)
            {
                if (accepted.Contains(cand, StringComparer.OrdinalIgnoreCase)) continue;

                var words = Tokenize(cand).ToList();
                if (words.Any(w => wordCounts.TryGetValue(w, out var count) && count >= 3))
                {
                    continue;
                }

                accepted.Add(cand);
                foreach (var w in words)
                {
                    wordCounts[w] = wordCounts.GetValueOrDefault(w) + 1;
                }

                if (accepted.Count >= targetCount) break;
            }
        }

        // 3. Geçiş: Kalan boşlukları doldur
        if (accepted.Count < targetCount)
        {
            foreach (var cand in cleanedCandidates)
            {
                if (!accepted.Contains(cand, StringComparer.OrdinalIgnoreCase))
                {
                    accepted.Add(cand);
                    if (accepted.Count >= targetCount) break;
                }
            }
        }

        return accepted.Take(targetCount).ToList();
    }

    private static List<string> GetThemeSpecificTags(string themeBlob)
    {
        var list = new List<string>();

        if (themeBlob.Contains("astronaut") || themeBlob.Contains("space") || themeBlob.Contains("galaxy") ||
            themeBlob.Contains("nasa") || themeBlob.Contains("planet") || themeBlob.Contains("cosmic") ||
            themeBlob.Contains("moon") || themeBlob.Contains("stargazer") || themeBlob.Contains("astronomy"))
        {
            list.AddRange([
                "astronaut night lamp",
                "space nursery lamp",
                "spaceman night light",
                "galaxy desk decor",
                "outer space gift",
                "cosmic room accent",
                "astronomy fan gift",
                "sci fi night light",
                "stargazer room art",
                "lunar bedside glow",
                "spaceman desk lamp",
                "kids space decor",
                "space bedtime lamp"
            ]);
        }
        else if (themeBlob.Contains("michael jackson") || themeBlob.Contains("singer") || themeBlob.Contains("musician") ||
            themeBlob.Contains("king of pop") || themeBlob.Contains("music legend") || themeBlob.Contains("guitar") ||
            themeBlob.Contains("vinyl") || themeBlob.Contains("pop star") || themeBlob.Contains("concert"))
        {
            list.AddRange([
                "80s music icon",
                "pop legend tribute",
                "retro music art",
                "vinyl lover gift",
                "studio desk display",
                "music room decor",
                "vintage pop star",
                "rock memorabilia",
                "pop culture bust",
                "iconic singer art"
            ]);
        }
        else if (themeBlob.Contains("nursery") || themeBlob.Contains("baby") || themeBlob.Contains("toddler") || themeBlob.Contains("kids"))
        {
            list.AddRange([
                "nursery room decor",
                "baby shower gift",
                "kids bedroom accent",
                "comforting night lamp",
                "toddler bedtime light",
                "playroom shelf decor",
                "newborn nursery gift"
            ]);
        }
        else if (themeBlob.Contains("lamp") || themeBlob.Contains("light") || themeBlob.Contains("lantern") || themeBlob.Contains("glow"))
        {
            list.AddRange([
                "ambient night light",
                "aesthetic room lamp",
                "cozy bedside light",
                "modern table lamp",
                "nursery night light",
                "mood lighting lamp",
                "warm ambient glow",
                "housewarming lamp"
            ]);
        }
        else if (themeBlob.Contains("mug") || themeBlob.Contains("cup") || themeBlob.Contains("kitchen") || themeBlob.Contains("coaster") || themeBlob.Contains("coffee") || themeBlob.Contains("tea"))
        {
            list.AddRange([
                "artisan coffee mug",
                "ceramic tea cup",
                "kitchen counter art",
                "coffee lover present",
                "housewarming mug",
                "handmade drinkware",
                "cozy morning mug"
            ]);
        }
        else if (themeBlob.Contains("cosplay") || themeBlob.Contains("prop") || themeBlob.Contains("helmet") || themeBlob.Contains("sword"))
        {
            list.AddRange([
                "cosplay display prop",
                "wearable prop replica",
                "convention costume",
                "theatrical prop art",
                "detailed scale model",
                "collector display prop"
            ]);
        }
        else if (themeBlob.Contains("necklace") || themeBlob.Contains("jewelry") || themeBlob.Contains("ring") || themeBlob.Contains("pendant"))
        {
            list.AddRange([
                "artisan jewelry",
                "statement necklace",
                "handcrafted pendant",
                "delicate charm gift",
                "everyday accessory",
                "custom jewelry gift"
            ]);
        }
        else if (themeBlob.Contains("gaming") || themeBlob.Contains("gamer") || themeBlob.Contains("anime") || themeBlob.Contains("manga"))
        {
            list.AddRange([
                "battlestation decor",
                "gamer room accessory",
                "anime fan gift",
                "geeky desk display",
                "video game art prop",
                "collector figure prop"
            ]);
        }
        else if (themeBlob.Contains("dog collar") || themeBlob.Contains("cat collar") || themeBlob.Contains("pet collar") || themeBlob.Contains("tasma") || themeBlob.Contains("leash") || themeBlob.Contains("pet harness"))
        {
            list.AddRange([
                "custom dog collar",
                "leather dog collar",
                "personalized collar",
                "engraved pet collar",
                "handmade dog leash",
                "puppy adoption gift",
                "durable pet collar"
            ]);
        }
        else if (themeBlob.Contains("wallet") || themeBlob.Contains("cardholder") || themeBlob.Contains("card holder") || themeBlob.Contains("bifold") || themeBlob.Contains("cuzdan") || themeBlob.Contains("kartlik") || themeBlob.Contains("leather wallet") || themeBlob.Contains("leather card"))
        {
            list.AddRange([
                "leather card wallet",
                "slim bifold wallet",
                "edc leather gear",
                "minimalist card case",
                "full grain accessory",
                "mens pocket wallet",
                "personalized wallet",
                "artisan leather gift",
                "classic leather gift"
            ]);
        }
        else if (themeBlob.Contains("headphone") || themeBlob.Contains("headset") || themeBlob.Contains("kulaklik"))
        {
            list.AddRange([
                "headphone desk stand",
                "gaming headset stand",
                "audio gear display",
                "battlestation stand",
                "headphone desk rest",
                "desktop audio stand",
                "streamer desk accent"
            ]);
        }
        else if (themeBlob.Contains("candle") || themeBlob.Contains("mumluk") || themeBlob.Contains("tealight") || themeBlob.Contains("candlestick"))
        {
            list.AddRange([
                "nordic candle holder",
                "tealight candle base",
                "ambient candle decor",
                "concrete candle base",
                "cozy candle stand",
                "tabletop candle rest"
            ]);
        }
        else if (themeBlob.Contains("chess") || themeBlob.Contains("board game") || themeBlob.Contains("puzzle") || themeBlob.Contains("satranc"))
        {
            list.AddRange([
                "handcrafted chess",
                "wooden chess set",
                "artisan board game",
                "tabletop game set",
                "strategy board game",
                "heirloom chess set",
                "carved chess set",
                "custom board game"
            ]);
        }
        else if (themeBlob.Contains("wall art") || themeBlob.Contains("wall decor") || themeBlob.Contains("wall sign") || themeBlob.Contains("hanging") || themeBlob.Contains("duvar"))
        {
            list.AddRange([
                "modern wall decor",
                "wooden wall sign",
                "geometric wall art",
                "statement wall piece",
                "living room wall art",
                "minimalist wall piece"
            ]);
        }
        else
        {
            list.AddRange([
                "handcrafted sculpture",
                "artisan shelf accent",
                "living room art",
                "modern home decor",
                "unique desk display",
                "aesthetic showpiece"
            ]);
        }

        return list;
    }

    private static IReadOnlyList<string> BuildTitleSuggestions(
        ListingOptimizationInput input,
        IReadOnlyList<string> strongTerms,
        IReadOnlyList<string> suggestedTags)
    {
        var rawBaseTitle = SanitizeSourceTitle(input.Title);
        var primaryPart = rawBaseTitle.Split(['|', '-', ',', '–', '—', '/'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim() ?? CleanPhrase(input.TargetKeyword);

        if (primaryPart.Length < 10 && rawBaseTitle.Length > primaryPart.Length)
        {
            primaryPart = rawBaseTitle;
        }

        var basePrimary = ToTitleCase(primaryPart);
        var targetTitle = ToTitleCase(input.TargetKeyword);

        var nonPrimaryTags = suggestedTags
            .Select(ToTitleCase)
            .Where(t => !basePrimary.Contains(t, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var tagCraft = nonPrimaryTags.FirstOrDefault(t => t.Contains("Resin", StringComparison.OrdinalIgnoreCase) || t.Contains("Wood", StringComparison.OrdinalIgnoreCase) || t.Contains("Print", StringComparison.OrdinalIgnoreCase) || t.Contains("Craft", StringComparison.OrdinalIgnoreCase) || t.Contains("Hand", StringComparison.OrdinalIgnoreCase))
            ?? nonPrimaryTags.ElementAtOrDefault(0) ?? "Handcrafted Design";

        var tagDisplay = nonPrimaryTags.FirstOrDefault(t => t != tagCraft && (t.Contains("Decor", StringComparison.OrdinalIgnoreCase) || t.Contains("Desk", StringComparison.OrdinalIgnoreCase) || t.Contains("Display", StringComparison.OrdinalIgnoreCase) || t.Contains("Art", StringComparison.OrdinalIgnoreCase) || t.Contains("Room", StringComparison.OrdinalIgnoreCase) || t.Contains("Lamp", StringComparison.OrdinalIgnoreCase)))
            ?? nonPrimaryTags.ElementAtOrDefault(1) ?? "Display Art and Decor";

        var tagGift = nonPrimaryTags.FirstOrDefault(t => t != tagCraft && t != tagDisplay && (t.Contains("Gift", StringComparison.OrdinalIgnoreCase) || t.Contains("Fan", StringComparison.OrdinalIgnoreCase) || t.Contains("Collector", StringComparison.OrdinalIgnoreCase) || t.Contains("Present", StringComparison.OrdinalIgnoreCase) || t.Contains("Tribute", StringComparison.OrdinalIgnoreCase)))
            ?? nonPrimaryTags.ElementAtOrDefault(2) ?? "Unique Collector Gift";

        var tagStyle = nonPrimaryTags.FirstOrDefault(t => t != tagCraft && t != tagDisplay && t != tagGift)
            ?? nonPrimaryTags.ElementAtOrDefault(3) ?? "Premium Finish";

        var title1Words = Tokenize(basePrimary).Where(w => w.Length > 3).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tagCraftWords = Tokenize(tagCraft).Where(w => w.Length > 3).ToList();
        bool craftOverlaps = tagCraftWords.Any(w => title1Words.Contains(w));

        // BAŞLIK 1: Arama & Yüksek Dönüşüm Odaklı (Mobil Öncelikli Hook + Zengin Niteleyiciler)
        var title1Hook = basePrimary.Length <= 45 && !craftOverlaps
            ? $"{basePrimary} - {tagCraft}"
            : basePrimary;
        var title1Candidates = new List<string> { tagDisplay, tagGift, tagStyle, "Unique Fan Present", "Artisan Collectible" };
        foreach (var t in nonPrimaryTags) if (!title1Candidates.Contains(t)) title1Candidates.Add(t);
        var title1 = AssembleFluidTitle(title1Hook, title1Candidates, 138);

        // BAŞLIK 2: Estetik, Tasarım & Sergileme Odaklı Akıcı Başlık
        var title2Hook = basePrimary.StartsWith("Handcrafted", StringComparison.OrdinalIgnoreCase) || basePrimary.StartsWith("Custom", StringComparison.OrdinalIgnoreCase)
            ? basePrimary
            : $"Handcrafted {basePrimary}";
        var title2Candidates = new List<string> { tagStyle, $"{tagDisplay} Accent", tagGift, "Detailed Craft Art", "Aesthetic Showpiece" };
        foreach (var t in nonPrimaryTags) if (!title2Candidates.Contains(t)) title2Candidates.Add(t);
        var title2 = AssembleFluidTitle(title2Hook, title2Candidates, 138);

        // BAŞLIK 3: Hediye & Hayran/Koleksiyoncu Odaklı Başlık
        var tagGiftWords = Tokenize(tagGift).Where(w => w.Length > 3).ToList();
        bool giftOverlaps = tagGiftWords.Any(w => title1Words.Contains(w));
        var title3Hook = !giftOverlaps && basePrimary.Length <= 60
            ? $"{basePrimary} - {tagGift}"
            : basePrimary;
        var title3Candidates = new List<string> { tagCraft, tagDisplay, "Limited Collector Edition", "Memorable Keepsake Gift" };
        foreach (var t in nonPrimaryTags) if (!title3Candidates.Contains(t)) title3Candidates.Add(t);
        var title3 = AssembleFluidTitle(title3Hook, title3Candidates, 138);

        return new[] { title1, title2, title3 }
            .Select(EtsyTitleFormatter.NormalizeForEtsy)
            .Where(title => !string.IsNullOrWhiteSpace(title))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
    }

    private static string AssembleFluidTitle(string hook, IReadOnlyList<string> segments, int maxLen = 138)
    {
        var result = hook.Trim();
        var wordCounts = Tokenize(result)
            .Where(w => w.Length > 3)
            .GroupBy(w => w, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        bool firstSeparator = true;
        foreach (var seg in segments)
        {
            if (string.IsNullOrWhiteSpace(seg)) continue;
            var trimmed = seg.Trim();
            if (result.Contains(trimmed, StringComparison.OrdinalIgnoreCase)) continue;

            var segWords = Tokenize(trimmed).Where(w => w.Length > 3).ToList();
            if (segWords.Any(w => wordCounts.TryGetValue(w, out var c) && c >= 2))
            {
                continue;
            }

            var sep = firstSeparator && !result.Contains(" - ") ? " - " : ", ";
            var test = $"{result}{sep}{trimmed}";
            if (test.Length <= maxLen)
            {
                result = test;
                firstSeparator = false;
                foreach (var w in segWords)
                {
                    wordCounts[w] = wordCounts.GetValueOrDefault(w) + 1;
                }
            }
        }
        return LimitTitle(result);
    }

    private static string SanitizeSourceTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Etsy Handmade Product";
        var clean = raw.Trim();
        var junkPatterns = new[]
        {
            "OUTPUT LANGUAGE: English only. Do not write Turkish.",
            "OUTPUT LANGUAGE: English only.",
            "OUTPUT LANGUAGE:",
            "English only.",
            "English only",
            "Do not write Turkish.",
            "Do not write Turkish",
            "Selected marketplace listing:",
            "Competitor description:",
            "Etsy search keyword:",
            "Target keyword:",
            "Use the selected listing as the product reference",
            "Infer the best Etsy product category",
        };

        foreach (var junk in junkPatterns)
        {
            if (clean.Contains(junk, StringComparison.OrdinalIgnoreCase))
            {
                clean = clean.Replace(junk, "", StringComparison.OrdinalIgnoreCase);
            }
        }

        clean = clean.Trim().TrimStart('|', '-', ':', ' ', '.').TrimEnd('|', '-', ':', ' ', '.');
        return clean.Length > 0 ? clean : "Etsy Handmade Product";
    }

    private static IReadOnlyList<string> BuildMaterialSuggestions(ListingOptimizationInput input)
    {
        var blob = $"{input.Title} {input.Description} {string.Join(' ', input.Tags)}";
        var candidates = new List<string>();
        AddIfMentioned(blob, candidates, "resin", "resin");
        AddIfMentioned(blob, candidates, "pla", "pla plastic");
        AddIfMentioned(blob, candidates, "plastic", "plastic");
        AddIfMentioned(blob, candidates, "wood", "wood");
        AddIfMentioned(blob, candidates, "ahsap", "wood");
        AddIfMentioned(blob, candidates, "metal", "metal");
        AddIfMentioned(blob, candidates, "acrylic", "acrylic");
        AddIfMentioned(blob, candidates, "filament", "filament");
        AddIfMentioned(blob, candidates, "paint", "paint");
        AddIfMentioned(blob, candidates, "ceramic", "ceramic");
        AddIfMentioned(blob, candidates, "seramik", "ceramic");
        AddIfMentioned(blob, candidates, "clay", "clay");
        AddIfMentioned(blob, candidates, "leather", "leather");
        AddIfMentioned(blob, candidates, "deri", "leather");
        AddIfMentioned(blob, candidates, "concrete", "concrete");
        AddIfMentioned(blob, candidates, "beton", "concrete");
        AddIfMentioned(blob, candidates, "glass", "glass");
        AddIfMentioned(blob, candidates, "cam", "glass");
        AddIfMentioned(blob, candidates, "cotton", "cotton");
        AddIfMentioned(blob, candidates, "pamuk", "cotton");
        AddIfMentioned(blob, candidates, "linen", "linen");
        AddIfMentioned(blob, candidates, "keten", "linen");
        AddIfMentioned(blob, candidates, "silver", "sterling silver");
        AddIfMentioned(blob, candidates, "gumus", "sterling silver");
        AddIfMentioned(blob, candidates, "gold", "gold");
        AddIfMentioned(blob, candidates, "altin", "gold");
        AddIfMentioned(blob, candidates, "brass", "brass");
        AddIfMentioned(blob, candidates, "pirinc", "brass");
        AddIfMentioned(blob, candidates, "stl", "digital file");
        AddIfMentioned(blob, candidates, "svg", "digital file");
        AddIfMentioned(blob, candidates, "pdf", "digital file");

        return candidates
            .Where(material => material.Length is >= 2 and <= 45)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(13)
            .ToList();
    }

    private static void AddIfMentioned(string blob, List<string> candidates, string needle, string material)
    {
        if (blob.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(material);
        }
    }

    private static string BuildDescriptionDraft(
        ListingOptimizationInput input,
        IReadOnlyList<string> strongTerms,
        IReadOnlyList<string> suggestedTags)
    {
        var materials = BuildMaterialSuggestions(input);
        var formatted = EtsyDescriptionFormatter.FormatToStandardTemplate(
            input.Description,
            input.Title,
            suggestedTags,
            materials,
            input.TargetKeyword);

        return $"{formatted}\r\n\r\nPublishing review: check dimensions, materials, and copyright policies before publishing.";
    }

    private static string SanitizeSourceDescription(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var clean = new List<string>();

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Selected listing title:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Etsy search keyword:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Target keyword:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Current competitor category:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Publishing review:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cleanedLine = trimmed
                .Replace("Selected marketplace listing:", "", StringComparison.OrdinalIgnoreCase)
                .Replace("Competitor description:", "", StringComparison.OrdinalIgnoreCase)
                .Replace("OUTPUT LANGUAGE: English only. Do not write Turkish.", "", StringComparison.OrdinalIgnoreCase)
                .Replace("OUTPUT LANGUAGE:", "", StringComparison.OrdinalIgnoreCase)
                .Replace("English only", "", StringComparison.OrdinalIgnoreCase)
                .Replace("Do not write Turkish", "", StringComparison.OrdinalIgnoreCase)
                .Trim();

            if (!string.IsNullOrWhiteSpace(cleanedLine))
            {
                clean.Add(cleanedLine);
            }
        }

        return string.Join(Environment.NewLine, clean).Trim();
    }

    private static IReadOnlyList<string> BuildRiskWarnings(ListingOptimizationInput input)
    {
        var blob = $"{input.Title} {input.Description} {string.Join(' ', input.Tags)} {input.TargetKeyword}".ToLowerInvariant();
        var warnings = new List<string>();

        var trademarkMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ben 10"] = "🚨 Telif/Marka Riski: 'Ben 10' Cartoon Network tescilli ticari markasıdır. Etsy algoritması veya hak sahipleri tarafından telif ihlali (DMCA) bildirimi alma ve mağaza yaptırımı riski taşır.",
            ["omnitrix"] = "🚨 Telif/Marka Riski: 'Omnitrix' tescilli kurgusal cihaz adıdır. Başlık ve etiketlerde ticari marka kullanımı risklidir.",
            ["thor"] = "🚨 Telif/Marka Riski: 'Thor / Marvel' Disney/Marvel tescilli fikri mülkiyetidir.",
            ["mjolnir"] = "🚨 Telif/Marka Riski: 'Mjolnir' Marvel film uyarlaması tasarımı lisans koruması altında olabilir.",
            ["marvel"] = "🚨 Telif/Marka Riski: 'Marvel' tescilli markadır. Lisanssız ticari kullanım yasaktır.",
            ["disney"] = "🚨 Telif/Marka Riski: 'Disney' küresel korunan tescilli markadır.",
            ["valorant"] = "🚨 Telif/Marka Riski: 'Valorant' Riot Games tescilli video oyunu markasıdır.",
            ["kratos"] = "🚨 Telif/Marka Riski: 'Kratos / God of War' Sony Interactive Entertainment tescilli markasıdır.",
            ["god of war"] = "🚨 Telif/Marka Riski: 'God of War' Sony PlayStation tescilli markasıdır.",
            ["demon slayer"] = "🚨 Telif/Marka Riski: 'Demon Slayer' anime serisi Shueisha/Aniplex lisanslı markasıdır.",
            ["naruto"] = "🚨 Telif/Marka Riski: 'Naruto' TV Tokyo/Shueisha lisanslı anime markasıdır.",
            ["pokemon"] = "🚨 Telif/Marka Riski: 'Pokemon' Nintendo / The Pokemon Company tescilli markasıdır.",
            ["minecraft"] = "🚨 Telif/Marka Riski: 'Minecraft' Microsoft / Mojang tescilli markasıdır.",
            ["star wars"] = "🚨 Telif/Marka Riski: 'Star Wars' Lucasfilm / Disney tescilli markasıdır.",
            ["harry potter"] = "🚨 Telif/Marka Riski: 'Harry Potter' Warner Bros tescilli markasıdır.",
            ["batman"] = "🚨 Telif/Marka Riski: 'Batman / DC Comics' Warner Bros Discovery tescilli markasıdır.",
            ["spiderman"] = "🚨 Telif/Marka Riski: 'Spider-Man' Marvel / Sony tescilli markasıdır.",
            ["spider-man"] = "🚨 Telif/Marka Riski: 'Spider-Man' Marvel / Sony tescilli markasıdır."
        };

        foreach (var kvp in trademarkMap)
        {
            if (blob.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(kvp.Value);
            }
        }

        foreach (var term in RiskTerms)
        {
            if (blob.Contains(term, StringComparison.OrdinalIgnoreCase) && !trademarkMap.ContainsKey(term))
            {
                warnings.Add($"Marka/telif riski kontrol edilmeli: {term}");
            }
        }

        AppendMissingCustomerInfoWarnings(input, blob, warnings);

        return warnings.Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
    }

    private static void AppendMissingCustomerInfoWarnings(
        ListingOptimizationInput input,
        string blob,
        List<string> warnings)
    {
        // Dijital indirme ürünlerinde fiziksel ölçü/LED/stand uyarısı üretme
        if (Regex.IsMatch(blob, @"\b(digital\s*download|instant\s*download|dijital\s*urun|dijital\s*ürün|printable)\b", RegexOptions.IgnoreCase))
        {
            return;
        }

        // 1. Net Ölçü Kontrolü
        var hasMeasurement = Regex.IsMatch(
            blob,
            @"(\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|ft|oz|ml|lt|gram|gr|kg)\b|\d+\s*""|\b(boyut|olcu|ölçü|ebat|height|width|length|depth|diameter|yukseklik|yükseklik|genislik|genişlik|derinlik|cap|çap|capacity|kapasite|hacim)\b)",
            RegexOptions.IgnoreCase);

        if (!hasMeasurement)
        {
            warnings.Add("Eksik Müşteri Bilgisi: Net ürün ölçüleri (cm/inch) ve ölçünün tam olarak neyi ifade ettiği açıklanmamış, yayınlamadan önce ekleyin.");
        }

        // 2. LED / Aydınlatma Güç ve Çalışma Şekli Kontrolü
        var mentionsLighting = Regex.IsMatch(
            blob,
            @"\b(led|lamp|lamba|lambasi|lambası|night\s*light|isikli|ışıklı|light-up|light\s*up|aydinlatma|aydınlatma|neon)\b",
            RegexOptions.IgnoreCase);

        if (mentionsLighting)
        {
            var hasPowerInfo = Regex.IsMatch(
                blob,
                @"\b(usb|type-c|type\s*c|pil|pilli|battery|batteries|rechargeable|sarj|şarj|sarjli|şarjlı|adapter|adaptör|adaptor|plug|fis|fiş|fisli|fişli|aa|aaa|cr2032|solar)\b",
                RegexOptions.IgnoreCase);

            if (!hasPowerInfo)
            {
                warnings.Add("Eksik Müşteri Bilgisi: LED seçeneğinin pil/USB çalışma şekli açıklanmamış, yayınlamadan önce ekleyin.");
            }
        }

        // 3. Giyilebilir / Takılabilir Ürünlerde Ölçü Alma ve Beden Kontrolü
        var isWearable = Regex.IsMatch(
            blob,
            @"\b(bracelet|bileklik|watch|kol\s*saati|crown|tac|taç|tiara|mask|maske|helmet|kask|ring|yuzuk|yüzük|bangle|choker)\b",
            RegexOptions.IgnoreCase);

        if (isWearable)
        {
            var hasWearableSizingGuidance = Regex.IsMatch(
                blob,
                @"\b(circumference|cevre|çevre|mezura|measuring\s*tape|adjustable|ayarlanabilir|one\s*size\s*fits|ring\s*size|us\s*size|wrist\s*size|head\s*size|size\s*chart|beden\s*tablosu|personalization|kisisellestirme|kişiselleştirme)\b",
                RegexOptions.IgnoreCase);

            if (!hasWearableSizingGuidance)
            {
                warnings.Add("Eksik Müşteri Bilgisi: Giyilebilir/takılabilir ürün için müşterinin ölçüyü nasıl alacağı (esnek mezura ile çevre ölçümü) veya beden/kişiselleştirme kullanımı açıklanmamış, yayınlamadan önce ekleyin.");
            }
        }
    }

    private static string BuildSeoCritique(
        ListingOptimizationInput input,
        int currentScore,
        int optimizedScore,
        IReadOnlyList<string> missingTerms,
        IReadOnlyList<string> suggestedTags,
        IReadOnlyList<string> riskWarnings)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Mevcut ilanın algoritmik SEO puanı {currentScore}/100 olarak hesaplanmıştır (Hedeflenen AI Skoru: {optimizedScore}/100).");
        if (input.Tags.Count < 13)
        {
            sb.AppendLine($"• İlanda {input.Tags.Count}/13 etiket kullanılmış, {13 - input.Tags.Count} etiketlik arama hacmi israf edilmiştir. Yeni taslakta tam 13 adet 20 karakter altı long-tail etiket üretilmiştir.");
        }
        else
        {
            sb.AppendLine("• 13 etiket hakkı kullanılmış ancak kelime öbeklerinin arama hacmi ve alıcı arama niyetine göre çeşitlendirilmesi gerekmektedir.");
        }

        if (input.Title.Length < 60)
        {
            sb.AppendLine($"• İlan başlığı çok kısa ({input.Title.Length}/140 karakter). Etsy arama motorunun indeksleyebileceği 140 karakterlik alanın büyük kısmı boş bırakılmıştır.");
        }
        else if (input.Title.Length > 140)
        {
            sb.AppendLine($"• İlan başlığı Etsy'nin 140 karakter sınırını aşmaktadır ({input.Title.Length} karakter). Yayınlanabilmesi için kısaltılması zorunludur.");
        }
        else
        {
            sb.AppendLine("• Başlık uzunluğu makul olmakla birlikte, mobil görünürlük için en önemli anahtar kelimelerin ilk 45 karaktere taşınması sağlanmıştır.");
        }

        if (input.Description.Length < 500)
        {
            sb.AppendLine("• Ürün açıklaması kısa kalmış ve profesyonel mağaza bölümlerinden (Ölçüler, Kargo, Kişiselleştirme, Bakım) yoksundur. Satış odaklı hikaye anlatımı ve standart şablonla genişletilmiştir.");
        }

        if (riskWarnings.Count > 0)
        {
            sb.AppendLine("• DİKKAT: Ürün başlığı, açıklaması veya etiketlerinde telif/marka korumalı ifadeler tespit edilmiştir. Hak sahipleri tarafından şikayet edilme riskine karşı dikkatli olunmalıdır.");
        }

        return sb.ToString().Trim();
    }

    private static IReadOnlyList<string> BuildChecklist(
        ListingOptimizationInput input,
        int currentScore,
        int optimizedScore,
        IReadOnlyList<string> suggestedTags,
        IReadOnlyList<string> missingTerms)
    {
        var items = new List<string>
        {
            optimizedScore > currentScore
                ? $"SEO puani {currentScore}/100 -> {optimizedScore}/100 seviyesine cikarilabilir."
                : $"Mevcut SEO puani {currentScore}/100; buyuk revizyon yerine ince ayar onerilir.",
            suggestedTags.Count >= 13 ? "13 Etsy tag alanini dolu kullan." : "Eksik tag alanlarini tamamla.",
            input.Title.Length > 140 ? "Basligi Etsy limitine uygun kisalt." : "Basligi 55-135 karakter araliginda tut.",
        };
        if (missingTerms.Count > 0) items.Add($"Eksik niyet kelimelerini ekle: {string.Join(", ", missingTerms.Take(5))}");
        items.Add("Yayinlamadan once marka/telif ve yasakli ifade kontrolu yap.");
        return items;
    }

    private static IEnumerable<string> BuildPhrases(IReadOnlyList<string> terms)
    {
        for (var index = 0; index < terms.Count - 1; index++)
        {
            yield return $"{terms[index]} {terms[index + 1]}";
        }
    }

    private static bool ContainsTerm(IEnumerable<string> terms, string candidate) =>
        terms.Any(term => term.Equals(candidate, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Tokenize(string value) =>
        WordRegex.Matches(value.ToLowerInvariant())
            .Select(match => match.Value)
            .Where(word => word.Length > 2 && !StopWords.Contains(word));

    private static string NormalizeTag(string value)
    {
        var words = Tokenize(value).Take(4).ToList();
        while (words.Count > 1)
        {
            var candidate = string.Join(' ', words);
            if (candidate.Length <= 20) return candidate;
            words.RemoveAt(words.Count - 1);
        }
        if (words.Count == 1 && words[0].Length <= 20) return words[0];
        var text = string.Join(' ', Tokenize(value));
        return text.Length <= 20 ? text : (text.Length > 20 ? text[..20].TrimEnd() : text);
    }

    private static string CleanPhrase(string value)
    {
        var cleaned = Regex.Replace(value.Trim(), @"\s+", " ");
        return cleaned.Length > 0 ? cleaned : "etsy product";
    }

    private static string LimitTitle(string value)
    {
        var title = CleanPhrase(value);
        return title.Length <= 140 ? title : title[..140].TrimEnd();
    }

    private static string ToTitleCase(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var minorWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "an", "the", "and", "but", "or", "for", "nor", "on", "at", "to", "from", "by", "with", "in", "of" };
        
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (i > 0 && minorWords.Contains(word))
            {
                words[i] = word.ToLowerInvariant();
            }
            else if (word.Length > 0)
            {
                words[i] = char.ToUpperInvariant(word[0]) + (word.Length > 1 ? word[1..] : "");
            }
        }
        return string.Join(' ', words);
    }
}
