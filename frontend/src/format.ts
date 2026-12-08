// Reuse Intl formatters instead of rebuilding locale rules for every row in a report or ledger.
const moneyFormatter = new Intl.NumberFormat('en-BD', {
  maximumFractionDigits: 0,
})

const dhakaDateTimeFormatter = new Intl.DateTimeFormat('en-GB', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: 'Asia/Dhaka',
})

export function formatMoney(amount: number): string {
  // Keep the currency explicit while formatting grouped whole-taka amounts.
  return `BDT ${moneyFormatter.format(amount)}`
}

export function formatDateTime(value: string): string {
  // API timestamps are UTC; display them in the institute's Bangladesh time zone.
  return dhakaDateTimeFormatter.format(new Date(value))
}

export function currentDhakaDate(): string {
  const parts = new Intl.DateTimeFormat('en-CA', {
    day: '2-digit',
    month: '2-digit',
    timeZone: 'Asia/Dhaka',
    year: 'numeric',
  }).formatToParts(new Date())
  // Build YYYY-MM-DD from timezone-adjusted parts rather than the browser's local calendar date.
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((value) => value.type === type)?.value ?? ''

  return `${part('year')}-${part('month')}-${part('day')}`
}
