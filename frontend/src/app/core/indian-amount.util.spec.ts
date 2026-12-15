import { formatInr, inrInWords } from './indian-amount.util';

describe('indian-amount.util', () => {
  it('formats with lakh and crore grouping', () => {
    expect(formatInr(9971368.29)).toBe('₹99,71,368.29');
    expect(formatInr(-1144646.84)).toBe('-₹11,44,646.84');
    expect(formatInr(0)).toBe('₹0.00');
  });

  it('spells amounts in Indian words', () => {
    expect(inrInWords(9971368.29)).toBe(
      'Ninety-nine lakh seventy-one thousand three hundred sixty-eight rupees and twenty-nine paise',
    );
    expect(inrInWords(-1144646.84)).toBe(
      'Minus eleven lakh forty-four thousand six hundred forty-six rupees and eighty-four paise',
    );
    expect(inrInWords(125000000)).toBe('Twelve crore fifty lakh rupees');
    expect(inrInWords(1)).toBe('One rupee');
    expect(inrInWords(0)).toBe('Zero rupees');
    expect(inrInWords(225.6)).toBe('Two hundred twenty-five rupees and sixty paise');
  });
});
