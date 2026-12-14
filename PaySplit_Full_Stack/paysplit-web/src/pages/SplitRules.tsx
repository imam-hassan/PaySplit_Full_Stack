import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { Pause, Play, Plus, Search, SquarePen, Trash2 } from "lucide-react";
import { errorMessage } from "../api/client";
import { useDeleteRule, useRulesOverview, useToggleRule } from "../api/hooks";
import type { SplitRule } from "../api/types";
import { RuleFormModal } from "../components/rules/RuleFormModal";
import { Badge, PageHeader, Panel, Segmented, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { ConfirmDialog } from "../components/ui/Modal";
import { EmptyState, ErrorState, Skeleton, SkeletonRows } from "../components/ui/States";
import { cn, naira, percent, SERIES_COLORS } from "../lib/format";
import { figmaDateTime } from "../components/transactions/TransactionsTable";

export function SplitRulesPage() {
  const q = useRulesOverview();
  const [form, setForm] = useState<{ open: boolean; rule?: SplitRule | null }>({ open: false });
  const [filter, setFilter] = useState<"all" | "active" | "paused">("all");
  const [search, setSearch] = useState("");
  const [deleting, setDeleting] = useState<SplitRule | null>(null);
  const [picked, setPicked] = useState<Set<string>>(new Set());
  const toggle = useToggleRule();
  const del = useDeleteRule();
  const toast = useToast();

  const rules = useMemo(() => {
    const all = q.data?.rules ?? [];
    const term = search.trim().toLowerCase();
    return all
      .filter((r) => filter === "all" || (filter === "active" ? r.isActive : !r.isActive))
      .filter((r) => !term || r.name.toLowerCase().includes(term) || r.destinationLabel.toLowerCase().includes(term));
  }, [q.data, filter, search]);

  return (
    <div>
      <PageHeader title="Split Rules" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Split Rules" }]}
        actions={<Button size="lg" onClick={() => setForm({ open: true })} icon={<Plus className="size-4" />}>Add New Rule</Button>} />

      <div className="space-y-6 rounded-[24px] border border-line bg-white p-3 sm:p-4">
        {q.isLoading ? <Skeleton className="h-44 rounded-2xl" /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : <Overview />}

        <Panel title="All Salary Rules"
          actions={<>
            <div className="relative">
              <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
              <input type="search" aria-label="Search rules" placeholder="Search" value={search} onChange={(e) => setSearch(e.target.value)}
                className="h-9 w-44 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
            </div>
            <Segmented label="Rule status" value={filter} onChange={setFilter}
              options={[{ value: "all", label: "All" }, { value: "active", label: "Active" }, { value: "paused", label: "Paused" }]} />
          </>}
          footer={q.data && `Showing ${rules.length} of ${q.data.rules.length} activity entries`}>
          {q.isLoading ? <SkeletonRows /> : !q.data?.rules.length ? (
            <EmptyState title="No rules yet" message="A rule says where part of your salary goes, e.g. 10% to Emergency Fund or ₦50,000 to Mum."
              action={<Button onClick={() => setForm({ open: true })} icon={<Plus className="size-4" />}>Create your first rule</Button>} />
          ) : rules.length === 0 ? (
            <EmptyState title="No matching rules" message="Try a different search or filter." />
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[860px] text-left text-sm">
                <thead className="border-b border-line text-xs text-muted">
                  <tr>
                    <th scope="col" className="w-10 pl-4">
                      <input type="checkbox" aria-label="Select all rules" className="size-4 accent-brand-500"
                        checked={rules.length > 0 && rules.every((r) => picked.has(r.id))}
                        onChange={(e) => setPicked(e.target.checked ? new Set(rules.map((r) => r.id)) : new Set())} />
                    </th>
                    <th scope="col" className="px-4 py-3 font-medium">Rule Name</th>
                    <th scope="col" className="px-4 py-3 font-medium">Destination</th>
                    <th scope="col" className="px-4 py-3 font-medium">Method</th>
                    <th scope="col" className="px-4 py-3 font-medium">Date Created</th>
                    <th scope="col" className="px-4 py-3 font-medium">Allocated This Month</th>
                    <th scope="col" className="px-4 py-3 font-medium">Action</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {rules.map((r) => (
                    <tr key={r.id} className={cn(!r.isActive && "bg-gray-50/70 text-muted")}>
                      <td className="pl-4">
                        <input type="checkbox" aria-label={`Select ${r.name}`} className="size-4 accent-brand-500" checked={picked.has(r.id)}
                          onChange={() => setPicked((prev) => { const n = new Set(prev); if (n.has(r.id)) n.delete(r.id); else n.add(r.id); return n; })} />
                      </td>
                      <td className="px-4 py-3.5 text-ink" title={describeRun(r)}>{r.name} {!r.isActive && <Badge tone="pending" className="ml-1">Paused</Badge>}</td>
                      <td className="px-4 py-3.5">{r.destinationLabel}</td>
                      <td className="px-4 py-3.5 tabular-nums">{r.amountType === "Fixed" ? naira(r.fixedAmount) : percent(r.percentageBasisPoints)}</td>
                      <td className="whitespace-nowrap px-4 py-3.5">{figmaDateTime(r.createdAt)}</td>
                      <td className="px-4 py-3.5 font-semibold tabular-nums text-ink">
                        {naira(r.allocatedThisMonth)}
                        {r.monthlyTargetAmount ? <span className="block text-xs font-normal text-muted">of {naira(r.monthlyTargetAmount)}</span> : null}
                      </td>
                      <td className="px-4 py-3.5">
                        <div className="flex gap-1">
                          <button type="button" aria-label={r.isActive ? `Pause ${r.name}` : `Resume ${r.name}`} title={r.isActive ? "Pause" : "Resume"}
                            className="rounded-lg p-1.5 text-ink hover:bg-gray-100 disabled:opacity-40" disabled={toggle.isPending}
                            onClick={() => toggle.mutate({ id: r.id, active: !r.isActive }, {
                              onSuccess: () => toast.success(r.isActive ? "Rule paused." : "Rule resumed."),
                              onError: (e) => toast.error(errorMessage(e)),
                            })}>
                            {r.isActive ? <Pause className="size-4" /> : <Play className="size-4" />}
                          </button>
                          <button type="button" aria-label={`Edit ${r.name}`} title="Edit" onClick={() => setForm({ open: true, rule: r })}
                            className="rounded-lg p-1.5 text-ink hover:bg-gray-100"><SquarePen className="size-4" /></button>
                          <button type="button" aria-label={`Delete ${r.name}`} title="Delete" onClick={() => setDeleting(r)}
                            className="rounded-lg p-1.5 text-danger-600 hover:bg-danger-50"><Trash2 className="size-4" /></button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>

      </div>

      <RuleFormModal open={form.open} rule={form.rule} ruleCount={q.data?.rules.length ?? 0} onClose={() => setForm({ open: false })} />
      <ConfirmDialog open={!!deleting} onClose={() => setDeleting(null)} danger confirmLabel="Delete rule" loading={del.isPending}
        title={`Delete "${deleting?.name ?? ""}"?`}
        message="Future salaries won't use this rule. Past splits keep their records. You can pause it instead if you might need it again."
        onConfirm={() => deleting && del.mutate(deleting.id, {
          onSuccess: () => { toast.success("Rule deleted."); setDeleting(null); },
          onError: (e) => toast.error(errorMessage(e)),
        })} />
    </div>
  );
}

function describeRun(r: SplitRule): string {
  const when = r.condition === "MinimumAmount" ? `Inflows ≥ ${naira(r.conditionMinAmount)}`
    : r.condition === "FromSender" ? `From ${r.conditionSenderName}` : "Every inflow";
  return r.executionMode === "MonthlyTarget" ? `${when} · monthly target` : when;
}

function Overview() {
  const q = useRulesOverview();
  const o = q.data!;
  const pct = Math.min(100, o.allocatedPercent);
  return (
    <section aria-labelledby="baseline-title" className="rounded-2xl bg-gradient-to-b from-brand-50 to-white p-5 sm:p-6">
      <div className="flex flex-wrap items-start justify-between gap-6">
        <div>
          <p id="baseline-title" className="text-xs text-gray-600">Monthly Salary Baseline</p>
          <p className="mt-1 text-3xl font-medium tabular-nums">{naira(o.monthlySalaryBaseline)}</p>
          {o.monthlySalaryBaseline === 0 && <Link to="/settings#splits" className="text-sm text-brand-600 hover:underline">Set your monthly salary</Link>}
        </div>
        <div className="flex gap-8">
          <div><p className="text-xs text-gray-600">Total Allocated</p><p className="mt-1 text-lg font-semibold tabular-nums">{naira(o.totalAllocated)}</p></div>
          <div><p className="text-xs text-gray-600">Spend Account Remainder</p><p className="mt-1 text-lg font-semibold tabular-nums text-success-600">{naira(o.remainder)}</p></div>
        </div>
      </div>

      <div className="mt-6 flex justify-between text-xs">
        <p className="text-gray-600">Allocation Progress: <span className="font-semibold text-ink">{o.allocatedPercent}% of Salary</span></p>
        <p className="text-muted">{naira(o.remainder)} unallocated</p>
      </div>
      <div className="mt-2 flex h-4 overflow-hidden rounded-full bg-gray-100" role="img"
        aria-label={`${o.allocatedPercent}% of salary allocated across ${o.segments.length} rules`}>
        {o.segments.map((s, i) => (
          <div key={s.ruleId} className={cn("h-full", i % 3 === 2 && "bar-stripes")} title={`${s.ruleName}: ${naira(s.amount)}`}
            style={{ width: `${o.monthlySalaryBaseline ? (s.amount / o.monthlySalaryBaseline) * 100 : 0}%`, backgroundColor: SERIES_COLORS[i % SERIES_COLORS.length] }} />
        ))}
        <div className="h-full" style={{ width: `${100 - pct}%` }} />
      </div>
      <ul className="mt-3 flex flex-wrap gap-x-5 gap-y-2 text-xs text-gray-700">
        {o.segments.map((s, i) => (
          <li key={s.ruleId} className="flex items-center gap-1.5">
            <span className="size-2 rounded-full" style={{ backgroundColor: SERIES_COLORS[i % SERIES_COLORS.length] }} aria-hidden />
            {s.destinationLabel.replace(/ \(wallet\)$/i, "")}
          </li>
        ))}
        <li className="flex items-center gap-1.5"><span className="size-2 rounded-full bg-gray-300" aria-hidden />Spend Balance</li>
      </ul>
    </section>
  );
}
