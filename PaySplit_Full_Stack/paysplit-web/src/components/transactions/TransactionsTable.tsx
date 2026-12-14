import { useState } from "react";
import { Link } from "react-router-dom";
import { ArrowDownLeft, ArrowUpRight, ChevronRight, Download, PiggyBank } from "lucide-react";
import { errorMessage } from "../../api/client";
import { downloadReceipt, useTransaction } from "../../api/hooks";
import type { Transaction } from "../../api/types";
import { cn, formatDate, naira } from "../../lib/format";
import { StatusBadge, Tag, useToast } from "../ui/Bits";
import { Button } from "../ui/Button";
import { Modal } from "../ui/Modal";
import { EmptyState, ErrorState, SkeletonRows } from "../ui/States";

const icon = (t: Transaction) =>
  t.direction === "in" ? <ArrowDownLeft className="size-4 text-success-600" />
  : t.direction === "savings" ? <PiggyBank className="size-4 text-brand-500" />
  : <ArrowUpRight className="size-4 text-danger-600" />;

/** "Dec Trip Fund Wallet", "Transfer to Funke Adebayo", "Transfer from Talent Nation". */
export function destinationLabel(t: Transaction): string {
  if (t.destinationType === "Wallet") return `${t.destinationName ?? "Savings"} Wallet`;
  if (t.destinationType === "Beneficiary") return `Transfer to ${t.destinationName ?? "beneficiary"}`;
  if (t.direction === "in") return t.destinationName ? `Transfer from ${t.destinationName}` : t.description || t.typeLabel;
  return t.destinationName ?? t.typeLabel;
}

/** "Nov 21, 2025 | 12:00PM" in Lagos time. */
export function figmaDateTime(iso: string): string {
  const d = new Date(iso);
  const date = new Intl.DateTimeFormat("en-US", { month: "short", day: "numeric", year: "numeric", timeZone: "Africa/Lagos" }).format(d);
  const time = new Intl.DateTimeFormat("en-US", { hour: "numeric", minute: "2-digit", hour12: true, timeZone: "Africa/Lagos" }).format(d).replace(" ", "");
  return `${date} | ${time}`;
}

/** Money in is green, to wallets blue, to beneficiaries red. */
function AmountCell({ t }: { t: Transaction }) {
  const abs = "₦" + (Math.abs(t.amount) / 100).toLocaleString("en-NG", { minimumFractionDigits: Math.abs(t.amount) % 100 === 0 ? 0 : 2, maximumFractionDigits: 2 });
  const tone = t.amount > 0 ? "text-success-600" : t.direction === "savings" || t.destinationType === "Wallet" ? "text-brand-500" : "text-danger-600";
  return <span className={cn("tabular-nums", tone)}>{t.amount < 0 ? "-" : ""}{abs}</span>;
}

/** Ticked rows download as a CSV straight from the page. */
function exportSelected(rows: Transaction[]) {
  const esc = (v: string) => `"${v.replace(/"/g, '""')}"`;
  const lines = [["Reference", "Destination", "Category", "Date", "Status", "Amount (NGN)"].join(",")]
    .concat(rows.map((t) => [t.reference, destinationLabel(t), t.category, figmaDateTime(t.createdAt), t.status, (t.amount / 100).toFixed(2)].map(esc).join(",")));
  const url = URL.createObjectURL(new Blob([lines.join("\n")], { type: "text/csv" }));
  const a = document.createElement("a");
  a.href = url; a.download = "paysplit-selected-transactions.csv"; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** The Figma's activity table: Destination/Rule, Category, Date, Status, Amount. Rows open the receipt view. */
export function TransactionsTable({ items, loading, error, onRetry, showReference, emptyMessage, onOpen }: {
  items: Transaction[] | undefined;
  loading?: boolean;
  error?: unknown;
  onRetry?: () => void;
  showReference?: boolean;
  emptyMessage?: string;
  /** Admin pages pass their own action; otherwise a row opens the user's receipt view. */
  onOpen?: (t: Transaction) => void;
}) {
  const [openId, setOpenId] = useState<string | null>(null);
  const open = (t: Transaction) => (onOpen ? onOpen(t) : setOpenId(t.id));
  const [selected, setSelected] = useState<Set<string>>(new Set());

  if (loading && !items) return <SkeletonRows rows={5} />;
  if (error) return <ErrorState error={error} onRetry={onRetry} />;
  if (!items?.length) return <EmptyState title="No activity yet" message={emptyMessage ?? "Money in and out of your account will show here."} />;

  const visible = new Set(items.map((t) => t.id));
  const picked = items.filter((t) => selected.has(t.id));
  const allPicked = picked.length === items.length;
  const toggle = (id: string) => setSelected((prev) => {
    const next = new Set([...prev].filter((x) => visible.has(x)));
    if (next.has(id)) next.delete(id); else next.add(id);
    return next;
  });

  return (
    <>
      {picked.length > 0 && (
        <div className="flex flex-wrap items-center gap-3 border-b border-line bg-brand-50/60 px-4 py-2 text-sm">
          <span className="font-medium">{picked.length} selected</span>
          <button type="button" onClick={() => exportSelected(picked)} className="font-medium text-brand-600 hover:underline">Export selected</button>
          <button type="button" onClick={() => setSelected(new Set())} className="text-muted hover:text-ink">Clear</button>
        </div>
      )}
      <div className="overflow-x-auto">
        <table className="w-full min-w-[820px] text-left text-sm">
          <thead className="border-b border-line text-xs text-muted">
            <tr>
              <th scope="col" className="w-10 pl-4">
                <input type="checkbox" aria-label="Select all rows on this page" checked={allPicked}
                  onChange={() => setSelected(allPicked ? new Set() : new Set(items.map((t) => t.id)))}
                  className="size-4 rounded border-gray-300 accent-brand-500" />
              </th>
              {showReference && <th scope="col" className="px-4 py-3 font-medium">Reference</th>}
              <th scope="col" className="px-4 py-3 font-medium">Destination</th>
              <th scope="col" className="px-4 py-3 font-medium">Category</th>
              <th scope="col" className="px-4 py-3 font-medium">Date</th>
              <th scope="col" className="px-4 py-3 font-medium">Status</th>
              <th scope="col" className="px-4 py-3 font-medium">Amount</th>
              <th scope="col" className="w-10"><span className="sr-only">Open</span></th>
            </tr>
          </thead>
          <tbody className="divide-y divide-line">
            {items.map((t) => (
              <tr key={t.id} className="cursor-pointer hover:bg-gray-50" onClick={() => open(t)}>
                <td className="pl-4" onClick={(e) => e.stopPropagation()}>
                  <input type="checkbox" aria-label={`Select ${t.reference}`} checked={selected.has(t.id)} onChange={() => toggle(t.id)}
                    className="size-4 rounded border-gray-300 accent-brand-500" />
                </td>
                {showReference && <td className="whitespace-nowrap px-4 py-3.5 text-gray-700">{t.reference}</td>}
                <td className="px-4 py-3.5">
                  <div className="flex items-center gap-2.5" title={t.description}>
                    <span className="shrink-0" aria-hidden>{icon(t)}</span>
                    <span className="truncate text-ink">{destinationLabel(t)}</span>
                  </div>
                </td>
                <td className="px-4 py-3.5"><Tag>{t.category}</Tag></td>
                <td className="whitespace-nowrap px-4 py-3.5 text-gray-700">{figmaDateTime(t.createdAt)}</td>
                <td className="px-4 py-3.5"><StatusBadge status={t.status} /></td>
                <td className="whitespace-nowrap px-4 py-3.5"><AmountCell t={t} /></td>
                <td className="pr-3">
                  <button type="button" aria-label={`Open ${t.reference}`} onClick={(e) => { e.stopPropagation(); open(t); }}
                    className="rounded-lg p-1.5 text-gray-700 hover:bg-gray-100"><ChevronRight className="size-4" /></button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <TransactionDetailModal id={openId} onClose={() => setOpenId(null)} />
    </>
  );
}

/** Receipt view from the Figma: total, recipient, destination type, timestamp, reference, download. */
export function TransactionDetailModal({ id, onClose }: { id: string | null; onClose: () => void }) {
  const q = useTransaction(id);
  const toast = useToast();
  const [downloading, setDownloading] = useState(false);
  const d = q.data;
  const t = d?.transaction;

  const rows: [string, string][] = t ? [
    ["Recipient / destination", t.destinationName ?? "—"],
    ["Destination type", t.destinationType ?? (t.direction === "in" ? "Collection account" : "—")],
    ["Category", t.category],
    ["Timestamp", formatDate(t.createdAt, "datetime")],
    ["Reference", t.reference],
    ...(d?.transfer ? [
      ["Bank", `${d.transfer.destinationBankName} · ${d.transfer.destinationAccountNumber}`] as [string, string],
      ["Attempts", String(d.transfer.attemptNumber)] as [string, string],
    ] : []),
    ...(d?.payIn ? [
      ["Sender", d.payIn.senderName ?? "—"] as [string, string],
      ["Split", d.payIn.split ? "Yes" : "Waiting to be split"] as [string, string],
    ] : []),
  ] : [];

  return (
    <Modal open={!!id} onClose={onClose} title="Transaction details" size="sm"
      footer={t && (
        <Button block loading={downloading} icon={<Download className="size-4" />} onClick={async () => {
          setDownloading(true);
          try { await downloadReceipt(t.id); } catch (err) { toast.error(errorMessage(err)); } finally { setDownloading(false); }
        }}>Download receipt</Button>
      )}>
      {q.isLoading && <SkeletonRows rows={5} />}
      {q.isError && <ErrorState error={q.error} onRetry={() => q.refetch()} />}
      {t && (
        <div className="pt-2">
          <div className="text-center">
            <p className="text-sm text-muted">{t.typeLabel}</p>
            <p className={cn("mt-1 text-3xl font-semibold tabular-nums", t.amount > 0 && "text-success-600")}>{naira(t.amount, { sign: true })}</p>
            <div className="mt-2"><StatusBadge status={t.status} /></div>
          </div>
          {d?.transfer?.lastError && t.status !== "Success" && (
            <p className="mt-4 rounded-xl bg-warning-50 px-3 py-2 text-sm text-warning-600">{d.transfer.lastError}</p>
          )}
          {t.splitRunId && (
            <p className="mt-3 text-center">
              <Link to={`/splits/${t.splitRunId}`} onClick={onClose} className="text-sm font-medium text-brand-600 hover:underline">View split breakdown</Link>
            </p>
          )}
          <dl className="mt-5 divide-y divide-line rounded-2xl border border-line">
            {rows.map(([k, v]) => (
              <div key={k} className="flex justify-between gap-4 px-4 py-3 text-sm">
                <dt className="text-muted">{k}</dt>
                <dd className="text-right font-medium text-ink break-all">{v}</dd>
              </div>
            ))}
          </dl>
        </div>
      )}
    </Modal>
  );
}
