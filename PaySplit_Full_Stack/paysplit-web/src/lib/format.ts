import { clsx, type ClassValue } from "clsx";

export const cn = (...values: ClassValue[]) => clsx(values);

const TZ = "Africa/Lagos";

/** ₦850,000 or ₦1,500.50. Input is kobo. Decimals only when there are kobo. */
export function naira(kobo: number | null | undefined, opts: { sign?: boolean; compact?: boolean } = {}): string {
  if (kobo === null || kobo === undefined) return "—";
  const abs = Math.abs(kobo);
  const value = abs / 100;
  let text: string;
  if (opts.compact && value >= 1_000_000) text = `${trim(value / 1_000_000)}M`;
  else if (opts.compact && value >= 1_000) text = `${trim(value / 1_000)}k`;
  else text = value.toLocaleString("en-NG", { minimumFractionDigits: abs % 100 === 0 ? 0 : 2, maximumFractionDigits: 2 });
  const sign = kobo < 0 ? "-" : opts.sign && kobo > 0 ? "+" : "";
  return `${sign}₦${text}`;
}

const trim = (n: number) => (Math.round(n * 10) / 10).toString();

/**
 * Parses what the user typed ("50,000", "1500.5", "₦2,000") into kobo, without floating-point errors.
 * Returns null for empty or invalid input.
 */
export function toKobo(input: string): number | null {
  const clean = input.replace(/[₦,\s]/g, "");
  if (!/^\d+(\.\d{0,2})?$/.test(clean)) return null;
  const [whole, frac = ""] = clean.split(".");
  const kobo = Number(whole) * 100 + Number((frac + "00").slice(0, 2));
  return Number.isSafeInteger(kobo) ? kobo : null;
}

/** Kobo to an editable string, e.g. 5000050 -> "50,000.50". */
export function koboToInput(kobo: number | null | undefined): string {
  if (kobo === null || kobo === undefined) return "";
  return (kobo / 100).toLocaleString("en-NG", { minimumFractionDigits: kobo % 100 === 0 ? 0 : 2, maximumFractionDigits: 2 });
}

/** 1000 basis points -> "10%". */
export const percent = (basisPoints: number | null | undefined) =>
  basisPoints === null || basisPoints === undefined ? "—" : `${(basisPoints / 100).toLocaleString("en-NG", { maximumFractionDigits: 2 })}%`;

/** "10" or "12.5" -> basis points. */
export function toBasisPoints(input: string): number | null {
  const n = Number(input.replace("%", "").trim());
  if (!Number.isFinite(n) || n <= 0 || n > 100) return null;
  return Math.round(n * 100);
}

export function formatDate(iso: string | null | undefined, style: "date" | "datetime" | "long" = "date"): string {
  if (!iso) return "—";
  // Date-only strings ("2026-12-25") are calendar dates, not instants.
  const d = /^\d{4}-\d{2}-\d{2}$/.test(iso) ? new Date(`${iso}T12:00:00Z`) : new Date(iso);
  const opts: Intl.DateTimeFormatOptions =
    style === "long" ? { weekday: "long", day: "numeric", month: "long", year: "numeric" }
    : style === "datetime" ? { day: "numeric", month: "short", year: "numeric", hour: "numeric", minute: "2-digit" }
    : { day: "numeric", month: "short", year: "numeric" };
  return new Intl.DateTimeFormat("en-NG", { ...opts, timeZone: TZ }).format(d);
}

/** "Good Afternoon" in Lagos time. */
export function greeting(now = new Date()): string {
  const hour = Number(new Intl.DateTimeFormat("en-GB", { hour: "numeric", hour12: false, timeZone: TZ }).format(now));
  if (hour < 12) return "Good Morning";
  if (hour < 17) return "Good Afternoon";
  return "Good Evening";
}

/** Today's date in Lagos as yyyy-mm-dd. */
export function lagosToday(offsetDays = 0): string {
  const d = new Date(Date.now() + offsetDays * 86_400_000);
  return new Intl.DateTimeFormat("en-CA", { timeZone: TZ, year: "numeric", month: "2-digit", day: "2-digit" }).format(d);
}

export function timeAgo(iso: string): string {
  const secs = Math.round((Date.now() - new Date(iso).getTime()) / 1000);
  if (secs < 60) return "just now";
  const mins = Math.round(secs / 60);
  if (mins < 60) return `${mins}m ago`;
  const hours = Math.round(mins / 60);
  if (hours < 24) return `${hours}h ago`;
  const days = Math.round(hours / 24);
  return days < 7 ? `${days}d ago` : formatDate(iso);
}

/** Wallet accent colour names (from the API) to Tailwind-friendly hex values. */
export const ACCENTS: Record<string, { bg: string; soft: string; text: string }> = {
  Green: { bg: "#16a34a", soft: "#ecfdf3", text: "#067647" },
  Orange: { bg: "#f15a24", soft: "#fff4ed", text: "#c4320a" },
  Purple: { bg: "#7f56d9", soft: "#f4f3ff", text: "#5925dc" },
  Blue: { bg: "#33a1f5", soft: "#eef7ff", text: "#176abb" },
  Red: { bg: "#d92d20", soft: "#fef3f2", text: "#b42318" },
  Yellow: { bg: "#eaaa08", soft: "#fefbe8", text: "#a15c07" },
  Teal: { bg: "#0e9384", soft: "#f0fdf9", text: "#107569" },
  Pink: { bg: "#dd2590", soft: "#fdf2fa", text: "#c11574" },
  Gray: { bg: "#475467", soft: "#f2f4f7", text: "#344054" },
};
export const accent = (name: string | null | undefined) => ACCENTS[name ?? ""] ?? ACCENTS.Blue;

/** Colours for chart series and rule segments, in order. */
export const SERIES_COLORS = ["#33a1f5", "#22d3ee", "#101828", "#0b4f6c", "#1e40af", "#60a5fa", "#7f56d9", "#16a34a"];

/** "Saturday, December 25th, 2025" in Lagos time, as in the Figma greetings. */
export function longDate(d = new Date()): string {
  const f = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat("en-US", { ...o, timeZone: TZ }).format(d);
  const day = Number(f({ day: "numeric" }));
  const suffix = day % 100 >= 11 && day % 100 <= 13 ? "th" : ({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[day % 10] ?? "th";
  return `${f({ weekday: "long" })}, ${f({ month: "long" })} ${day}${suffix}, ${f({ year: "numeric" })}`;
}

/** "Nov 21, 2025" in Lagos time. */
export const shortDate = (iso: string) => new Intl.DateTimeFormat("en-US", { month: "short", day: "numeric", year: "numeric", timeZone: TZ }).format(new Date(iso));
