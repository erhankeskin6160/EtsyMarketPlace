import { formatEtsyDescriptionForReadability } from './etsy-description-template.util';

describe('formatEtsyDescriptionForReadability', () => {
  it('groups sentences into paragraphs without changing the original details', () => {
    const description = 'Handmade from cedar. Measures 18 cm. Includes a 2.5 cm stand. Ships in 2–3 days.';

    expect(formatEtsyDescriptionForReadability(description)).toBe(
      'Handmade from cedar. Measures 18 cm.\n\nIncludes a 2.5 cm stand. Ships in 2–3 days.'
    );
  });

  it('preserves every word and punctuation mark in a long description', () => {
    const description = 'Ignite your child’s imagination with a 360-degree excavator toy. Crafted for hands-on play. FAQ: Q: What are the dimensions? A: [Seller to provide dimensions in cm and inches] Q: Is it battery-operated? A: No, it is purely mechanical. It measures 2.5 cm and ships in 3-7 business days.';
    const formatted = formatEtsyDescriptionForReadability(description);
    const normalizeWhitespace = (value: string): string => value.replace(/\s+/g, ' ').trim();

    expect(normalizeWhitespace(formatted)).toBe(normalizeWhitespace(description));
    expect(formatted).toContain('\n\n');
  });

  it('keeps headings and list items readable and intact', () => {
    const description = 'DETAILS:\nHandmade from cedar. Finished with natural oil.\n\n- 18 cm wide\n- USB cable included';

    expect(formatEtsyDescriptionForReadability(description)).toBe(
      'DETAILS:\n\nHandmade from cedar.\n\nFinished with natural oil.\n\n- 18 cm wide\n- USB cable included'
    );
  });

  it('normalizes line endings and is stable when applied more than once', () => {
    const formatted = formatEtsyDescriptionForReadability('First sentence. Second sentence.\r\n\r\nThird sentence.');

    expect(formatted).toBe('First sentence.\n\nSecond sentence.\n\nThird sentence.');
    expect(formatEtsyDescriptionForReadability(formatted)).toBe(formatted);
  });

  it('returns an empty string for an empty description', () => {
    expect(formatEtsyDescriptionForReadability('  \r\n  ')).toBe('');
  });

  it('puts inline bullets and inline ALL-CAPS section titles on their own lines', () => {
    const description = 'Hard-shell dart case. WHO IT IS PERFECT FOR • League players • Gift buyers WHAT IS IN THE BOX • 1 case • Spare parts CUSTOMIZATION • Colors available';

    expect(formatEtsyDescriptionForReadability(description)).toBe(
      'Hard-shell dart case.\n\nWHO IT IS PERFECT FOR\n\n• League players\n• Gift buyers\n\nWHAT IS IN THE BOX\n\n• 1 case\n• Spare parts\n\nCUSTOMIZATION\n\n• Colors available'
    );
  });

  it('keeps every word when splitting a long one-line description with inline bullets', () => {
    const description = 'Protect your darts. Fits 3 full darts (165mm). Rugged design. MATERIAL AND CARE • Made from PLA (3D printed) • Do not leave in direct sunlight or heat above 115°F • IMPORTANT: Message me BEFORE purchasing. Thank you.';
    const formatted = formatEtsyDescriptionForReadability(description);
    const words = (value: string): string => value.replace(/[•\s]+/g, ' ').trim();

    expect(words(formatted)).toBe(words(description));
    expect(formatted).toContain('\n• Made from PLA (3D printed)\n• Do not leave');
  });

  it('does not mistake short acronyms at the end of a bullet for section titles', () => {
    expect(formatEtsyDescriptionForReadability('• Made from PLA • Fits USB LED strips • Weighs 250g')).toBe(
      '• Made from PLA\n• Fits USB LED strips\n• Weighs 250g'
    );
  });

  it('leaves existing one-per-line bullets untouched', () => {
    expect(formatEtsyDescriptionForReadability('✔ Handmade\n✔ Durable')).toBe('✔ Handmade\n✔ Durable');
  });
});
