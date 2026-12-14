import { useEffect, useRef, useState, type SyntheticEvent, type ReactNode } from "react";
import { HandCoins, Plus, WalletCards } from "lucide-react";
import { errorMessage } from "../../api/client";
import { useBeneficiaries, useSaveRule, useWallets } from "../../api/hooks";
import type { RuleAmountType, RuleCondition, RuleDestinationType, RuleExecutionMode, SplitRule, SplitRuleRequest } from "../../api/types";
import { cn, naira, toBasisPoints } from "../../lib/format";
import { useToast } from "../ui/Bits";
import { Button } from "../ui/Button";
import { Input, MoneyInput, Select } from "../ui/Field";
import { Modal } from "../ui/Modal";
import { Alert } from "../ui/States";
import { BeneficiaryFormModal } from "../destinations/BeneficiaryForm";
import { WalletFormModal } from "../destinations/WalletForm";

interface FormState {
  name: string;
  priority: string;
  destinationType: RuleDestinationType;
  walletId: string;
  beneficiaryId: string;
  amountType: RuleAmountType;
  fixed: number | null;
  percent: string;
  condition: RuleCondition;
  minAmount: number | null;
  sender: string;
  mode: RuleExecutionMode;
  monthlyTarget: number | null;
}

const blank = (nextPriority: number): FormState => ({
  name: "", priority: String(nextPriority), destinationType: "Savings", walletId: "", beneficiaryId: "",
  amountType: "Fixed", fixed: null, percent: "", condition: "EveryInflow", minAmount: null, sender: "",
  mode: "AsMoneyComesIn", monthlyTarget: null,
});

const fromRule = (r: SplitRule): FormState => ({
  name: r.name, priority: String(r.priority + 1), destinationType: r.destinationType,
  walletId: r.savingsWalletId ?? "", beneficiaryId: r.beneficiaryId ?? "", amountType: r.amountType,
  fixed: r.fixedAmount, percent: r.percentageBasisPoints ? String(r.percentageBasisPoints / 100) : "",
  condition: r.condition, minAmount: r.conditionMinAmount, sender: r.conditionSenderName ?? "",
  mode: r.executionMode, monthlyTarget: r.monthlyTargetAmount,
});

/** "Create Split Rule" from the Figma, with the qualifying-inflow condition and execution mode. */
export function RuleFormModal({ open, onClose, rule, ruleCount, presetWalletId }: {
  open: boolean; onClose: () => void; rule?: SplitRule | null; ruleCount: number;
  /** New rule from a wallet's page: start with that wallet chosen. */
  presetWalletId?: string;
}) {
  const wallets = useWallets();
  const beneficiaries = useBeneficiaries();
  const save = useSaveRule();
  const toast = useToast();
  const [f, setF] = useState<FormState>(() => blank(ruleCount + 1));
  const [errors, setErrors] = useState<Partial<Record<keyof FormState | "form", string>>>({});
  const [newWallet, setNewWallet] = useState(false);
  const [newBen, setNewBen] = useState(false);

  useEffect(() => {
    if (open) { setF(rule ? fromRule(rule) : { ...blank(ruleCount + 1), walletId: presetWalletId ?? "" }); setErrors({}); }
  }, [open, rule, ruleCount, presetWalletId]);

  const formRef = useRef<HTMLFormElement>(null);
  // The button sits at the bottom of a scrolling form, so an error higher up could be off screen.
  // After a failed submit, bring the first problem into view and put the cursor there.
  const showFirstError = () => requestAnimationFrame(() => {
    const target = formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"], [data-form-error]');
    if (!target) return;
    target.scrollIntoView({ behavior: "smooth", block: "center" });
    if (target.matches("input, select, textarea")) target.focus({ preventScroll: true });
  });

  const set = <K extends keyof FormState>(k: K, v: FormState[K]) => setF((s) => ({ ...s, [k]: v }));

  function validate(): SplitRuleRequest | null {
    const e: typeof errors = {};
    if (!f.name.trim()) e.name = "Give the rule a name.";
    if (f.destinationType === "Savings" && !f.walletId) e.walletId = "Choose a wallet.";
    if (f.destinationType === "Beneficiary" && !f.beneficiaryId) e.beneficiaryId = "Choose a beneficiary.";
    const bp = f.amountType === "Percentage" ? toBasisPoints(f.percent) : null;
    if (f.amountType === "Fixed" && !(f.fixed && f.fixed > 0)) e.fixed = "Enter an amount.";
    if (f.amountType === "Percentage" && bp === null) e.percent = "Enter a percentage between 0.01 and 100.";
    if (f.condition === "MinimumAmount" && !(f.minAmount && f.minAmount > 0)) e.minAmount = "Enter the minimum inflow.";
    if (f.condition === "FromSender" && f.sender.trim().length < 2) e.sender = "Enter the sender's account name.";
    if (f.mode === "MonthlyTarget" && !(f.monthlyTarget && f.monthlyTarget > 0)) e.monthlyTarget = "Enter the monthly target.";
    if (f.mode === "MonthlyTarget" && f.amountType === "Fixed" && f.fixed && f.monthlyTarget && f.fixed > f.monthlyTarget)
      e.monthlyTarget = "The monthly target must be at least the fixed amount.";
    // A short summary at the top too, so there is always something visible near the title.
    if (Object.keys(e).length) e.form = "Please fix the highlighted field" + (Object.keys(e).length > 1 ? "s." : ".");
    setErrors(e);
    if (Object.keys(e).length) return null;

    const priority = Number(f.priority);
    return {
      name: f.name.trim(),
      destinationType: f.destinationType,
      savingsWalletId: f.destinationType === "Savings" ? f.walletId : null,
      beneficiaryId: f.destinationType === "Beneficiary" ? f.beneficiaryId : null,
      amountType: f.amountType,
      fixedAmount: f.amountType === "Fixed" ? f.fixed : null,
      percentageBasisPoints: f.amountType === "Percentage" ? bp : null,
      condition: f.condition,
      conditionMinAmount: f.condition === "MinimumAmount" ? f.minAmount : null,
      conditionSenderName: f.condition === "FromSender" ? f.sender.trim() : null,
      executionMode: f.mode,
      monthlyTargetAmount: f.mode === "MonthlyTarget" ? f.monthlyTarget : null,
      priority: Number.isFinite(priority) && priority > 0 ? priority - 1 : null,
      isActive: rule ? rule.isActive : true,
    };
  }

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    let body: SplitRuleRequest | null;
    try {
      body = validate();
    } catch (err) {
      // Never fail silently: show anything unexpected right in the form.
      console.error("Split rule form error", err);
      setErrors({ form: `Something went wrong in the form: ${errorMessage(err)}` });
      return showFirstError();
    }
    if (!body) return showFirstError();
    try {
      await save.mutateAsync({ id: rule?.id, body });
      toast.success(rule ? "Rule updated." : "Split rule activated.");
      onClose();
    } catch (err) {
      console.error("Saving split rule failed", err);
      setErrors({ form: errorMessage(err) });
      showFirstError();
    }
  }

  const priorities = Math.max(ruleCount + 1, 10);

  return (
    <>
      <Modal open={open} onClose={onClose} title={rule ? "Edit Split Rule" : "Create Split Rule"}
        description="Configure automatic distribution of incoming funds.">
        <form ref={formRef} onSubmit={submit} className="space-y-5 pt-2" noValidate>
          {errors.form && <div data-form-error tabIndex={-1}><Alert>{errors.form}</Alert></div>}

          <div className="grid gap-4 sm:grid-cols-[1fr_160px]">
            <Input label="Rule Name" required placeholder="e.g. Mum's monthly allowance" value={f.name} onChange={(e) => set("name", e.target.value)} error={errors.name} maxLength={60} />
            <Select label="Priority" value={f.priority} onChange={(e) => set("priority", e.target.value)} hint="1 runs first">
              {Array.from({ length: priorities }, (_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}
            </Select>
          </div>

          <fieldset>
            <legend className="mb-2 text-sm font-medium text-gray-700">Destination Type <span className="text-danger-600" aria-hidden>*</span></legend>
            <div className="grid gap-3 sm:grid-cols-2">
              <RadioCard name="destType" checked={f.destinationType === "Savings"} onChange={() => set("destinationType", "Savings")}
                icon={<WalletCards className="size-5" />} title="Move to Wallet" subtitle="Internal budget or savings" />
              <RadioCard name="destType" checked={f.destinationType === "Beneficiary"} onChange={() => set("destinationType", "Beneficiary")}
                icon={<HandCoins className="size-5" />} title="Send to Beneficiary" subtitle="External bank payout" />
            </div>
          </fieldset>

          {f.destinationType === "Savings" ? (
            <div>
              <Select label="Select Wallet" required value={f.walletId} onChange={(e) => set("walletId", e.target.value)} error={errors.walletId}>
                <option value="">{wallets.isLoading ? "Loading…" : "Choose a wallet"}</option>
                {wallets.data?.map((w) => <option key={w.id} value={w.id}>{w.name} (current bal: {naira(w.balance)})</option>)}
              </Select>
              <button type="button" onClick={() => setNewWallet(true)} className="mt-2 flex items-center gap-1 text-sm font-medium text-brand-600 hover:underline">
                <Plus className="size-4" aria-hidden /> New wallet
              </button>
            </div>
          ) : (
            <div>
              <Select label="Select Beneficiary" required value={f.beneficiaryId} onChange={(e) => set("beneficiaryId", e.target.value)} error={errors.beneficiaryId}>
                <option value="">{beneficiaries.isLoading ? "Loading…" : "Choose a beneficiary"}</option>
                {beneficiaries.data?.map((b) => <option key={b.id} value={b.id}>{b.nickname} ({b.bankName} · {b.accountNumber.slice(-4)})</option>)}
              </Select>
              <button type="button" onClick={() => setNewBen(true)} className="mt-2 flex items-center gap-1 text-sm font-medium text-brand-600 hover:underline">
                <Plus className="size-4" aria-hidden /> New beneficiary
              </button>
            </div>
          )}

          <fieldset>
            <legend className="mb-2 text-sm font-medium text-gray-700">Allocation Method &amp; Value <span className="text-danger-600" aria-hidden>*</span></legend>
            <Toggle value={f.amountType} onChange={(v) => set("amountType", v)}
              options={[{ value: "Fixed", label: "Fixed Amount (₦)" }, { value: "Percentage", label: "Percentage (%)" }]} />
            <div className="mt-3">
              {f.amountType === "Fixed"
                ? <MoneyInput placeholder="e.g. 30,000" value={f.fixed} onChange={(v) => set("fixed", v)} error={errors.fixed} />
                : <Input inputMode="decimal" placeholder="e.g. 10" value={f.percent} onChange={(e) => set("percent", e.target.value.replace(/[^\d.]/g, ""))}
                    error={errors.percent} hint="Percent of each qualifying inflow, rounded down to the kobo." aria-label="Percentage" />}
            </div>
          </fieldset>

          <div>
            <Select label="Qualifying-Inflow Condition" value={f.condition} onChange={(e) => set("condition", e.target.value as RuleCondition)}>
              <option value="EveryInflow">Every eligible inflow</option>
              <option value="MinimumAmount">Inflows above a minimum amount</option>
              <option value="FromSender">Inflows from a specific sender</option>
            </Select>
            {f.condition === "MinimumAmount" && (
              <MoneyInput wrapperClassName="mt-3" label="Minimum inflow" value={f.minAmount} onChange={(v) => set("minAmount", v)} error={errors.minAmount} />
            )}
            {f.condition === "FromSender" && (
              <Input wrapperClassName="mt-3" label="Sender's account name" placeholder="e.g. Acme Nigeria Ltd" value={f.sender}
                onChange={(e) => set("sender", e.target.value)} error={errors.sender}
                hint="Matches the name on the sender's bank account. Capitals and word order don't matter." />
            )}
          </div>

          <div>
            <Select label="Execution Mode" value={f.mode} onChange={(e) => set("mode", e.target.value as RuleExecutionMode)}>
              <option value="AsMoneyComesIn">As money comes in</option>
              <option value="MonthlyTarget">Monthly target</option>
            </Select>
            {f.mode === "MonthlyTarget" && (
              <MoneyInput wrapperClassName="mt-3" label="Monthly allocation amount" value={f.monthlyTarget} onChange={(v) => set("monthlyTarget", v)}
                error={errors.monthlyTarget} hint="The rule stops for the month once this much has been moved." />
            )}
          </div>

          <Button type="submit" block size="lg" loading={save.isPending}>{rule ? "Save Rule" : "Activate Split Rule"}</Button>
        </form>
      </Modal>
      <WalletFormModal open={newWallet} onClose={() => setNewWallet(false)} onSaved={(w) => set("walletId", w.id)} />
      <BeneficiaryFormModal open={newBen} onClose={() => setNewBen(false)} onSaved={(b) => set("beneficiaryId", b.id)} />
    </>
  );
}

export function RadioCard({ name, checked, onChange, icon, title, subtitle }: {
  name: string; checked: boolean; onChange: () => void; icon: ReactNode; title: string; subtitle: string;
}) {
  return (
    <label className={cn("flex cursor-pointer items-center gap-3 rounded-2xl border p-3.5 transition-colors focus-within:ring-2 focus-within:ring-brand-400",
      checked ? "border-ink bg-white" : "border-line hover:bg-gray-50")}>
      <input type="radio" name={name} checked={checked} onChange={onChange} className="sr-only" />
      <span className="flex size-10 items-center justify-center rounded-xl bg-gray-100 text-ink" aria-hidden>{icon}</span>
      <span className="min-w-0 flex-1">
        <span className="block font-medium">{title}</span>
        <span className="block truncate text-sm text-muted">{subtitle}</span>
      </span>
      <span className={cn("flex size-5 items-center justify-center rounded-full border-2", checked ? "border-ink" : "border-gray-300")} aria-hidden>
        {checked && <span className="size-2.5 rounded-full bg-ink" />}
      </span>
    </label>
  );
}

export function Toggle<T extends string>({ value, onChange, options }: { value: T; onChange: (v: T) => void; options: { value: T; label: string }[] }) {
  return (
    <div className="inline-flex rounded-xl bg-gray-100 p-1">
      {options.map((o) => (
        <label key={o.value} className={cn("cursor-pointer rounded-lg px-3 py-1.5 text-sm", value === o.value ? "bg-white font-medium shadow-sm" : "text-gray-500")}>
          <input type="radio" className="sr-only" checked={value === o.value} onChange={() => onChange(o.value)} />
          {o.label}
        </label>
      ))}
    </div>
  );
}
