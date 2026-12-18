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
});
