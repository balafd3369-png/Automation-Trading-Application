const ONES = [
  '', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten',
  'eleven', 'twelve', 'thirteen', 'fourteen', 'fifteen', 'sixteen', 'seventeen', 'eighteen', 'nineteen',
];
const TENS = ['', '', 'twenty', 'thirty', 'forty', 'fifty', 'sixty', 'seventy', 'eighty', 'ninety'];

const inrNumber = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** ₹99,71,368.29 style (lakh/crore grouping). Negative values keep the minus after ₹. */
export function formatInr(amount: number): string {
  const value = Number.isFinite(amount) ? amount : 0;
  return `${value < 0 ? '-' : ''}₹${inrNumber.format(Math.abs(value))}`;
}

function belowHundred(n: number): string {
  if (n < 20) return ONES[n];
  const ones = n % 10;
  return ones ? `${TENS[Math.floor(n / 10)]}-${ONES[ones]}` : TENS[Math.floor(n / 10)];
}

function belowThousand(n: number): string {
  const hundreds = Math.floor(n / 100);
  const rest = n % 100;
  const parts: string[] = [];
  if (hundreds) parts.push(`${ONES[hundreds]} hundred`);
  if (rest) parts.push(belowHundred(rest));
  return parts.join(' ');
}

function integerInIndianWords(n: number): string {
  if (n === 0) return 'zero';
  const parts: string[] = [];
  const crore = Math.floor(n / 10_000_000);
  n %= 10_000_000;
  const lakh = Math.floor(n / 100_000);
  n %= 100_000;
  const thousand = Math.floor(n / 1000);
  n %= 1000;
  if (crore) parts.push(`${integerInIndianWords(crore)} crore`);
  if (lakh) parts.push(`${belowHundred(lakh)} lakh`);
  if (thousand) parts.push(`${belowHundred(thousand)} thousand`);
  if (n) parts.push(belowThousand(n));
  return parts.join(' ');
}

/** "Ninety-nine lakh seventy-one thousand three hundred sixty-eight rupees and twenty-nine paise". */
export function inrInWords(amount: number): string {
  const value = Number.isFinite(amount) ? Math.abs(amount) : 0;
  const totalPaise = Math.round(value * 100);
  const rupees = Math.floor(totalPaise / 100);
  const paise = totalPaise % 100;
  let words = `${integerInIndianWords(rupees)} ${rupees === 1 ? 'rupee' : 'rupees'}`;
  if (paise) {
    words += ` and ${belowHundred(paise)} paise`;
  }
  if (amount < 0 && totalPaise > 0) {
    words = `minus ${words}`;
  }
  return words.charAt(0).toUpperCase() + words.slice(1);
}
