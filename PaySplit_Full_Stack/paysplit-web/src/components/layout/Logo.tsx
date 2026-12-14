import { cn } from "../../lib/format";

export function Logo({ light, className }: { light?: boolean; className?: string }) {
  return (
    <span className={cn("flex items-center gap-2", className)}>
      <svg viewBox="0 0 32 32" className="size-7" aria-hidden>
        <circle cx="16" cy="16" r="15" fill="#33a1f5" />
        <path d="M9 23 23 9" stroke="#fff" strokeWidth="3" strokeLinecap="round" />
      </svg>
      <span className={cn("text-lg font-semibold tracking-tight", light ? "text-white" : "text-ink")}>Paysplit</span>
    </span>
  );
}
