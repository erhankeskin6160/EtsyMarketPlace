export interface WorldCountry {
  code: string;
  nameEn: string;
  nameTr: string;
  aliases: string[];
  flagUrl: string;
}

const ISO_ALPHA2_CODES: readonly string[] = (
  'AF AX AL DZ AS AD AO AI AQ AG AR AM AW AU AT AZ BS BH BD BB BY BE BZ BJ BM BT BO BQ BA BW BV BR IO BN BG BF BI ' +
  'CV KH CM CA KY CF TD CL CN CX CC CO KM CG CD CK CR CI HR CU CW CY CZ DK DJ DM DO EC EG SV GQ ER EE SZ ET FK FO ' +
  'FJ FI FR GF PF TF GA GM GE DE GH GI GR GL GD GP GU GT GG GN GW GY HT HM VA HN HK HU IS IN ID IR IQ IE IM IL IT ' +
  'JM JP JE JO KZ KE KI KP KR KW KG LA LV LB LS LR LY LI LT LU MO MG MW MY MV ML MT MH MQ MR MU YT MX FM MD MC MN ' +
  'ME MS MA MZ MM NA NR NP NL NC NZ NI NE NG NU NF MK MP NO OM PK PW PS PA PG PY PE PH PN PL PT PR QA RE RO RU RW ' +
  'BL SH KN LC MF PM VC WS SM ST SA SN RS SC SL SG SX SK SI SB SO ZA GS SS ES LK SD SR SJ SE CH SY TW TJ TZ TH TL ' +
  'TG TK TO TT TN TR TM TC TV UG UA AE GB US UM UY UZ VU VE VN VG VI WF EH YE ZM ZW'
).split(' ');

const COMMON_ALIASES: Record<string, string[]> = {
  US: ['USA', 'United States of America', 'America', 'Amerika', 'ABD', 'Amerika Birlesik Devletleri'],
  GB: ['UK', 'Britain', 'Great Britain', 'England', 'Ingiltere', 'Birlesik Krallik'],
  TR: ['Turkey', 'Turkiye', 'Türkiye'],
  DE: ['Deutschland', 'Almanya'],
  IT: ['Italia', 'Italya'],
  FR: ['Fransa'],
  ES: ['Espana', 'Ispanya'],
  NL: ['Holland', 'Hollanda', 'Nederland'],
  BE: ['Belcika', 'Belgie'],
  CH: ['Isvicre', 'Schweiz', 'Suisse'],
  AT: ['Avusturya', 'Osterreich'],
  SE: ['Isvec', 'Sverige'],
  NO: ['Norvec', 'Norge'],
  DK: ['Danimarka', 'Danmark'],
  FI: ['Finlandiya', 'Suomi'],
  PL: ['Polonya', 'Polska'],
  CZ: ['Cekya', 'Czech Republic', 'Cek Cumhuriyeti'],
  GR: ['Yunanistan', 'Hellas'],
  PT: ['Portekiz'],
  IE: ['Irlanda', 'Eire'],
  CA: ['Kanada'],
  AU: ['Avustralya'],
  NZ: ['Yeni Zelanda'],
  JP: ['Japonya', 'Nippon'],
  KR: ['Guney Kore', 'South Korea', 'Kore'],
  CN: ['Cin', 'China'],
  AE: ['UAE', 'BAE', 'Dubai', 'Birlesik Arap Emirlikleri'],
  SA: ['Suudi Arabistan'],
  RU: ['Rusya'],
  UA: ['Ukrayna'],
  BR: ['Brezilya'],
  MX: ['Meksika'],
  IN: ['Hindistan'],
  IL: ['Israil'],
  SG: ['Singapur'],
  CY: ['Kibris'],
  RO: ['Romanya'],
  BG: ['Bulgaristan'],
  HU: ['Macaristan'],
  HR: ['Hirvatistan'],
  SK: ['Slovakya'],
  SI: ['Slovenya'],
  RS: ['Sirbistan'],
  BA: ['Bosna Hersek'],
  AL: ['Arnavutluk'],
  MK: ['Kuzey Makedonya', 'Makedonya'],
  GE: ['Gurcistan'],
  AZ: ['Azerbaycan'],
  KZ: ['Kazakistan'],
  EG: ['Misir'],
  ZA: ['Guney Afrika'],
  AR: ['Arjantin'],
  CL: ['Sili'],
  CO: ['Kolombiya'],
  PE: ['Peru'],
  TH: ['Tayland'],
  MY: ['Malezya'],
  ID: ['Endonezya'],
  PH: ['Filipinler'],
  VN: ['Vietnam'],
  TW: ['Tayvan'],
  HK: ['Hong Kong'],
  LU: ['Luksemburg'],
  IS: ['Izlanda'],
  MT: ['Malta'],
  EE: ['Estonya'],
  LV: ['Letonya'],
  LT: ['Litvanya']
};

const PRIORITY_CODES = new Set(['US', 'GB', 'DE', 'CA', 'FR', 'IT', 'AU', 'NL', 'ES', 'TR']);

function createDisplayNames(locale: string): Intl.DisplayNames | null {
  try {
    if (typeof Intl !== 'undefined' && typeof Intl.DisplayNames === 'function') {
      return new Intl.DisplayNames([locale], { type: 'region' });
    }
  } catch {
    // Fallback below
  }
  return null;
}

export function normalizeCountrySearchText(value: string | null | undefined): string {
  if (!value) return '';
  return value
    .replace(/İ/g, 'i')
    .replace(/I/g, 'i')
    .replace(/ı/g, 'i')
    .replace(/Ş/g, 's')
    .replace(/ş/g, 's')
    .replace(/Ğ/g, 'g')
    .replace(/ğ/g, 'g')
    .replace(/Ü/g, 'u')
    .replace(/ü/g, 'u')
    .replace(/Ö/g, 'o')
    .replace(/ö/g, 'o')
    .replace(/Ç/g, 'c')
    .replace(/ç/g, 'c')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .trim();
}

function buildWorldCountries(): WorldCountry[] {
  const enNames = createDisplayNames('en');
  const trNames = createDisplayNames('tr');

  const countries: WorldCountry[] = ISO_ALPHA2_CODES.map(code => {
    const rawEn = enNames?.of(code) || code;
    const rawTr = trNames?.of(code) || rawEn;
    // Normalize US/GB display names for clean carrier compatibility
    const nameEn =
      code === 'US' ? 'United States' :
      code === 'GB' ? 'United Kingdom' :
      rawEn;

    return {
      code,
      nameEn,
      nameTr: rawTr,
      aliases: COMMON_ALIASES[code] || [],
      flagUrl: `assets/flags/${code.toLowerCase()}.svg`
    };
  });

  return countries.sort((a, b) => a.nameEn.localeCompare(b.nameEn, 'en'));
}

export const WORLD_COUNTRIES: readonly WorldCountry[] = buildWorldCountries();

const COUNTRY_BY_CODE = new Map<string, WorldCountry>(
  WORLD_COUNTRIES.map(c => [c.code.toUpperCase(), c])
);

export function findCountryByCode(code: string | null | undefined): WorldCountry | undefined {
  if (!code) return undefined;
  return COUNTRY_BY_CODE.get(code.trim().toUpperCase());
}

export function findCountryByNameOrCode(
  name: string | null | undefined,
  code?: string | null | undefined
): WorldCountry | undefined {
  const normName = normalizeCountrySearchText(name);
  if (normName) {
    const exact = WORLD_COUNTRIES.find(c =>
      normalizeCountrySearchText(c.nameEn) === normName ||
      normalizeCountrySearchText(c.nameTr) === normName ||
      c.code.toLowerCase() === normName ||
      c.aliases.some(a => normalizeCountrySearchText(a) === normName)
    );
    if (exact) return exact;
  }

  if (code) {
    return findCountryByCode(code);
  }

  return undefined;
}

export function filterWorldCountries(query: string | null | undefined): WorldCountry[] {
  const q = normalizeCountrySearchText(query);
  if (!q) {
    const popular = WORLD_COUNTRIES.filter(c => PRIORITY_CODES.has(c.code));
    const rest = WORLD_COUNTRIES.filter(c => !PRIORITY_CODES.has(c.code));
    return [...popular, ...rest];
  }

  const scored: Array<{ country: WorldCountry; score: number }> = [];

  for (const country of WORLD_COUNTRIES) {
    const codeNorm = country.code.toLowerCase();
    const enNorm = normalizeCountrySearchText(country.nameEn);
    const trNorm = normalizeCountrySearchText(country.nameTr);
    const aliasNorms = country.aliases.map(normalizeCountrySearchText);

    let score = -1;
    if (codeNorm === q) score = 0;
    else if (enNorm === q || trNorm === q || aliasNorms.includes(q)) score = 1;
    else if (enNorm.startsWith(q) || trNorm.startsWith(q) || aliasNorms.some(a => a.startsWith(q))) score = 2;
    else if (codeNorm.startsWith(q)) score = 3;
    else if (enNorm.includes(q) || trNorm.includes(q) || aliasNorms.some(a => a.includes(q))) score = 4;

    if (score >= 0) {
      scored.push({ country, score });
    }
  }

  scored.sort((a, b) => a.score - b.score || a.country.nameEn.localeCompare(b.country.nameEn, 'en'));
  return scored.map(s => s.country);
}
