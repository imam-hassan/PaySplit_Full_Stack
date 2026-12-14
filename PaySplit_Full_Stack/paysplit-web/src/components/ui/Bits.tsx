import { createContext, useCallback, useContext, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { CheckCircle2, ChevronLeft, ChevronRight, XCircle } from "lucide-react";
import { cn } from "../../lib/format";

// ---------- Card ----------

export function Card({ className, children }: { className?: string; children: ReactNode }) {
  return <section className={cn("rounded-[var(--radius-card)] border border-line bg-white", className)}>{children}</section>;
}

/** Grey outer shell with a white inner table, as on the Figma's "Recent Activity" and "All Salary Rules" panels. */
export function Panel({ title, actions, children, footer, className }: {
  title: ReactNode; actions?: ReactNode; children: ReactNode; footer?: ReactNode; className?: string;
}) {
  return (
    <section className={cn("rounded-[20px] border border-line bg-gray-50/80 p-2", className)}>
      <div className="flex flex-wrap items-center justify-between gap-3 px-3 py-2.5">
        <h2 className="text-[17px] font-medium text-ink">{title}</h2>
        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </div>
      <div className="overflow-hidden rounded-2xl border border-line bg-white">{children}</div>
      {footer && <div className="px-3 pt-3 pb-1 text-sm text-muted">{footer}</div>}
    </section>
  );
}

// ---------- Badge ----------

const badgeTones: Record<string, string> = {
  success: "bg-success-50 text-success-600",
  pending: "bg-warning-50 text-warning-600",
  failed: "bg-danger-50 text-danger-600",
  neutral: "bg-gray-100 text-gray-700",
  info: "bg-brand-50 text-brand-700",
};

export function Badge({ tone = "neutral", children, className }: { tone?: keyof typeof badgeTones; children: ReactNode; className?: string }) {
  return <span className={cn("inline-flex items-center rounded-full px-2.5 py-0.5 text-xs font-medium", badgeTones[tone], className)}>{children}</span>;
}

/** Maps any status word from the API to a coloured badge. */
export function StatusBadge({ status }: { status: string }) {
  const s = status.toLowerCase();
  const tone = /success|succeeded|completed|verified|active|received|available/.test(s) ? "success"
    : /fail|reversed|unavailable|frozen/.test(s) ? "failed"
    : /pending|processing|review|awaiting|paused|skipped|withfailures/.test(s) ? "pending"
    : "neutral";
  const label = status === "CompletedWithFailures" ? "Partly failed" : status.replace(/([a-z])([A-Z])/g, "$1 $2");
  return <Badge tone={tone}>{label}</Badge>;
}

export function Tag({ children }: { children: ReactNode }) {
  return <span className="inline-flex items-center rounded-lg border border-line bg-gray-50 px-2.5 py-1 text-xs font-medium text-gray-700">{children}</span>;
}

// ---------- Segmented control (All / Active / Paused) ----------

export function Segmented<T extends string>({ value, onChange, options, label }: {
  value: T; onChange: (v: T) => void; options: { value: T; label: string }[]; label: string;
}) {
  return (
    <div role="tablist" aria-label={label} className="inline-flex rounded-xl border border-line bg-gray-100 p-1">
      {options.map((o) => (
        <button
          key={o.value}
          type="button"
          role="tab"
          aria-selected={value === o.value}
          onClick={() => onChange(o.value)}
          className={cn(
            "rounded-lg px-3 py-1.5 text-sm font-medium transition-colors",
            value === o.value ? "bg-white text-ink shadow-sm" : "text-gray-600 hover:text-ink",
          )}
        >
          {o.label}
        </button>
      ))}
    </div>
  );
}

// ---------- Pagination ----------

export function Pagination({ page, totalPages, onChange }: { page: number; totalPages: number; onChange: (p: number) => void }) {
  if (totalPages <= 1) return null;
  const pages = pageList(page, totalPages);
  return (
    <nav aria-label="Pagination" className="flex items-center gap-1">
      <button type="button" aria-label="Previous page" disabled={page <= 1} onClick={() => onChange(page - 1)}
        className="rounded-full p-1.5 text-muted hover:bg-gray-100 disabled:opacity-30"><ChevronLeft className="size-5" /></button>
      {pages.map((p, i) => p === "…" ? <span key={`e${i}`} className="px-1 text-muted">…</span> : (
        <button key={p} type="button" onClick={() => onChange(p)} aria-current={p === page ? "page" : undefined}
          className={cn("size-8 rounded-full text-sm", p === page ? "bg-ink text-white" : "text-gray-700 hover:bg-gray-100")}>{p}</button>
      ))}
      <button type="button" aria-label="Next page" disabled={page >= totalPages} onClick={() => onChange(page + 1)}
        className="rounded-full p-1.5 text-muted hover:bg-gray-100 disabled:opacity-30"><ChevronRight className="size-5" /></button>
    </nav>
  );
}

/** Like the Figma: 1 2 3 4 5 … 10 near the start, 1 … 6 7 8 9 10 near the end, 1 … 4 5 6 … 10 in between. */
function pageList(page: number, total: number): (number | "…")[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1);
  if (page <= 4) return [1, 2, 3, 4, 5, "…", total];
  if (page >= total - 3) return [1, "…", total - 4, total - 3, total - 2, total - 1, total];
  return [1, "…", page - 1, page, page + 1, "…", total];
}

// ---------- Page header with breadcrumb ----------

export function PageHeader({ title, crumbs, actions }: { title: string; crumbs?: { label: string; to?: string }[]; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="text-2xl font-semibold text-ink">{title}</h1>
        {crumbs && (
          <nav aria-label="Breadcrumb" className="mt-1.5 text-sm">
            <ol className="flex items-center gap-1.5 text-muted">
              {crumbs.map((c, i) => (
                <li key={c.label} className="flex items-center gap-1.5">
                  {i > 0 && <span aria-hidden>/</span>}
                  {c.to ? <Link to={c.to} className="text-brand-600 hover:underline">{c.label}</Link> : <span aria-current="page">{c.label}</span>}
                </li>
              ))}
            </ol>
          </nav>
        )}
      </div>
      {actions && <div className="flex flex-wrap gap-3">{actions}</div>}
    </div>
  );
}

// ---------- Toasts ----------

interface Toast { id: number; tone: "success" | "error"; message: string }
const ToastContext = createContext<(tone: Toast["tone"], message: string) => void>(() => {});

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const push = useCallback((tone: Toast["tone"], message: string) => {
    const id = Date.now() + Math.random();
    setToasts((t) => [...t, { id, tone, message }]);
    setTimeout(() => setToasts((t) => t.filter((x) => x.id !== id)), 4500);
  }, []);
  return (
    <ToastContext.Provider value={push}>
      {children}
      <div aria-live="polite" className="pointer-events-none fixed bottom-4 right-4 z-[60] flex w-[min(92vw,380px)] flex-col gap-2">
        {toasts.map((t) => (
          <div key={t.id} role="status"
            className="pointer-events-auto flex items-start gap-3 rounded-xl border border-line bg-white px-4 py-3 text-sm shadow-lg">
            {t.tone === "success" ? <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-success-600" /> : <XCircle className="mt-0.5 size-5 shrink-0 text-danger-600" />}
            <span className="text-ink">{t.message}</span>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

export function useToast() {
  const push = useContext(ToastContext);
  return { success: (m: string) => push("success", m), error: (m: string) => push("error", m) };
}

// ---------- Money text ----------

export function Amount({ kobo, signed, className }: { kobo: number; signed?: boolean; className?: string }) {
  const text = (signed && kobo > 0 ? "+" : kobo < 0 ? "-" : "") + "₦" + (Math.abs(kobo) / 100).toLocaleString("en-NG", {
    minimumFractionDigits: Math.abs(kobo) % 100 === 0 ? 0 : 2, maximumFractionDigits: 2,
  });
  return <span className={cn("tabular-nums", signed && kobo > 0 && "text-success-600", signed && kobo < 0 && "text-brand-600", className)}>{text}</span>;
}
