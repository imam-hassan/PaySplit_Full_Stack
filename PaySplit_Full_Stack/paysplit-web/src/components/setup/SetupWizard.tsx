import { useEffect, useState, type ReactNode } from "react";
import { Briefcase, CheckCircle2, FileText, HandCoins, Repeat, WalletCards, Wallet as WalletIcon } from "lucide-react";
import { errorMessage } from "../../api/client";
import {
  resolveAccount, useBanks, useCreateBeneficiary, useRules, useSaveRule, useSaveSettings, useSaveWallet, useSettings, useWalletOptions, useWallets,
} from "../../api/hooks";
import type { Beneficiary, ResolvedAccount, RuleAmountType, RuleDestinationType, Wallet } from "../../api/types";
import { accent, cn, naira, toBasisPoints } from "../../lib/format";
import { useToast } from "../ui/Bits";
import { Button } from "../ui/Button";
import { Checkbox, Input, MoneyInput, Select } from "../ui/Field";
import { Modal } from "../ui/Modal";
import { Alert, Spinner } from "../ui/States";
import { RadioCard, Toggle } from "../rules/RuleFormModal";

/**
 * "Configure your Salary Partitions": the 4-step setup from the Figma, shown over the dashboard.
 * Income -> first wallet -> first beneficiary -> first split rule. Each step saves as you go,
 * using the same API as the full forms, so a half-finished setup is never lost.
 */

const STEPS = [
  { title: "Income", sub: "Salary Info", icon: Briefcase },
  { title: "Wallets", sub: "Savings Vault", icon: WalletIcon },
  { title: "Recipients", sub: "Beneficiary", icon: FileText },
  { title: "Rules", sub: "Split Strategy", icon: Repeat },
] as const;

const SECTION_TITLES = ["Salary Income Source", "Create First Wallet", "Create First Recipient/Beneficiary", "Create First Split Rule"];

const ordinal = (n: number) => {
  const s = n % 100 >= 11 && n % 100 <= 13 ? "th" : ({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[n % 10] ?? "th";
  return `${n}${s}`;
};

/** Remembers "Skip" per user in this browser, so the wizard doesn't pop up again. */
const dismissKey = (userId: string) => `paysplit.setup-wizard.dismissed.${userId}`;
export function wizardDismissed(userId: string): boolean {
  try { return localStorage.getItem(dismissKey(userId)) === "1"; } catch { return false; }
}
function rememberDismissed(userId: string) {
  try { localStorage.setItem(dismissKey(userId), "1"); } catch { /* storage unavailable: it just shows again next time */ }
}

export function SetupWizard({ open, userId, onClose }: { open: boolean; userId: string; onClose: () => void }) {
  const toast = useToast();
  const settings = useSettings();
  const saveSettings = useSaveSettings();
  const walletOptions = useWalletOptions();
  const saveWallet = useSaveWallet();
  const wallets = useWallets();
  const banks = useBanks();
  const createBen = useCreateBeneficiary();
  const rules = useRules();
  const saveRule = useSaveRule();

  const [step, setStep] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});

  // Step 1: income
  const [employer, setEmployer] = useState("");
  const [salary, setSalary] = useState<number | null>(null);
  const [payDay, setPayDay] = useState(25);

  // Step 2: wallet
  const [walletName, setWalletName] = useState("");
  const [walletCategory, setWalletCategory] = useState("Emergency");
  const [target, setTarget] = useState<number | null>(null);
  const [noTarget, setNoTarget] = useState(false);
  const [color, setColor] = useState("Green");
  const [wallet, setWallet] = useState<Wallet | null>(null);

  // Step 3: beneficiary
  const [bankCode, setBankCode] = useState("");
  const [accountNumber, setAccountNumber] = useState("");
  const [benCategory, setBenCategory] = useState("Emergency");
  const [narration, setNarration] = useState("");
  const [resolved, setResolved] = useState<ResolvedAccount | null>(null);
  const [resolving, setResolving] = useState(false);
  const [lookupError, setLookupError] = useState<string | null>(null);
  const [beneficiary, setBeneficiary] = useState<Beneficiary | null>(null);

  // Step 4: rule
  const [ruleName, setRuleName] = useState("");
  const [priority, setPriority] = useState(1);
  const [destType, setDestType] = useState<RuleDestinationType>("Savings");
  const [walletId, setWalletId] = useState("");
  const [beneficiaryId, setBeneficiaryId] = useState("");
  const [amountType, setAmountType] = useState<RuleAmountType>("Fixed");
  const [fixed, setFixed] = useState<number | null>(null);
  const [percent, setPercent] = useState("");

  // Start from what's already saved.
  useEffect(() => {
    if (!open || !settings.data) return;
    setEmployer(settings.data.employerName ?? "");
    setSalary(settings.data.expectedIncome);
    setPayDay(settings.data.payDay);
  }, [open, settings.data]);

  useEffect(() => {
    if (open) setPriority((rules.data?.length ?? 0) + 1);
  }, [open, rules.data]);

  // Account name lookup, debounced and cancelled when the inputs change.
  useEffect(() => {
    setResolved(null);
    setLookupError(null);
    if (accountNumber.length !== 10 || !bankCode) return;
    const ctrl = new AbortController();
    const t = setTimeout(async () => {
      setResolving(true);
      try {
        setResolved(await resolveAccount(accountNumber, bankCode, ctrl.signal));
      } catch (err) {
        if (!ctrl.signal.aborted) setLookupError(errorMessage(err));
      } finally {
        if (!ctrl.signal.aborted) setResolving(false);
      }
    }, 400);
    return () => { clearTimeout(t); ctrl.abort(); setResolving(false); };
  }, [accountNumber, bankCode]);

  const categories = walletOptions.data?.categories ?? ["Savings", "Emergency", "Vacation", "Investment", "Rent", "Education", "Bills", "Business", "Family", "Other"];
  const colors = walletOptions.data?.colors ?? ["Green", "Orange", "Purple", "Blue"];
  const busy = saveSettings.isPending || saveWallet.isPending || createBen.isPending || saveRule.isPending;

  const go = (n: number) => { setError(null); setFieldErrors({}); setStep(n); };

  function skip() {
    rememberDismissed(userId);
    onClose();
  }

  async function next() {
    setError(null);
    const v: Record<string, string> = {};
    try {
      if (step === 0) {
        if (!settings.data) throw new Error("Your settings are still loading. Please try again in a moment.");
        if (salary !== null && salary <= 0) v.salary = "Enter an amount above zero, or leave it empty.";
        if (Object.keys(v).length) return setFieldErrors(v);
        await saveSettings.mutateAsync({ ...settings.data, payDay, expectedIncome: salary, employerName: employer.trim() });
        return go(1);
      }

      if (step === 1) {
        if (!walletName.trim()) v.walletName = "Give your wallet a name.";
        if (!noTarget && target !== null && target <= 0) v.target = "The target must be more than zero.";
        if (Object.keys(v).length) return setFieldErrors(v);
        const saved = await saveWallet.mutateAsync({
          id: wallet?.id,
          body: { name: walletName.trim(), category: walletCategory, accentColor: color, targetAmount: noTarget ? null : target },
        });
        setWallet(saved);
        setWalletId(saved.id);
        return go(2);
      }

      if (step === 2) {
        // Optional: leave it empty to split only into wallets for now.
        const empty = !bankCode && !accountNumber;
        if (empty) { setDestType(wallet ? "Savings" : "Beneficiary"); return go(3); }
        if (!bankCode) v.bankCode = "Choose the bank.";
        if (accountNumber.length !== 10) v.accountNumber = "Enter the 10-digit account number.";
        else if (!resolved) v.accountNumber = lookupError ?? "We're still checking this account. Please wait a moment.";
        if (Object.keys(v).length) return setFieldErrors(v);

        const same = beneficiary && beneficiary.accountNumber === accountNumber && beneficiary.bankCode === bankCode;
        const ben = same ? beneficiary : await createBen.mutateAsync({
          nickname: resolved!.accountName.slice(0, 60), accountNumber, bankCode,
          category: benCategory, narration: narration.trim() || null,
        });
        setBeneficiary(ben);
        setBeneficiaryId(ben.id);
        if (!wallet) setDestType("Beneficiary");
        return go(3);
      }

      // step 3: the rule
      if (!ruleName.trim()) v.ruleName = "Give the rule a name.";
      if (destType === "Savings" && !walletId) v.walletId = "Choose a wallet.";
      if (destType === "Beneficiary" && !beneficiaryId) v.beneficiaryId = "Choose a beneficiary.";
      const bp = amountType === "Percentage" ? toBasisPoints(percent) : null;
      if (amountType === "Fixed" && (!fixed || fixed <= 0)) v.amount = "Enter an amount.";
      if (amountType === "Percentage" && (!bp || bp <= 0 || bp > 10_000)) v.amount = "Enter a percentage between 0.01 and 100.";
      if (Object.keys(v).length) return setFieldErrors(v);

      await saveRule.mutateAsync({
        body: {
          name: ruleName.trim(), destinationType: destType,
          savingsWalletId: destType === "Savings" ? walletId : null,
          beneficiaryId: destType === "Beneficiary" ? beneficiaryId : null,
          amountType, fixedAmount: amountType === "Fixed" ? fixed : null, percentageBasisPoints: amountType === "Percentage" ? bp : null,
          condition: "EveryInflow", conditionMinAmount: null, conditionSenderName: null,
          executionMode: "AsMoneyComesIn", monthlyTargetAmount: null, priority, isActive: true,
        },
      });
      rememberDismissed(userId);
      toast.success("Setup complete. Your salary will now split automatically.");
      onClose();
    } catch (err) {
      setError(errorMessage(err));
    }
  }

  const footer = step === 3 ? (
    <Button block size="lg" loading={busy} onClick={next}>Complete Setup &amp; Launch Dashboard</Button>
  ) : (
    <div className="grid grid-cols-2 gap-3">
      <Button variant="secondary" size="lg" block disabled={busy} onClick={step === 0 ? skip : () => go(step - 1)}>
        {step === 0 ? "Skip" : "Go Back"}
      </Button>
      <Button size="lg" block loading={busy} onClick={next}>{step === 2 ? "Create Split Rule" : "Next"}</Button>
    </div>
  );

  return (
    <Modal open={open} onClose={skip} title="Configure your Salary Partitions"
      description="Complete 5 steps to activate automated payroll distribution." footer={footer}>
      <form onSubmit={(e) => { e.preventDefault(); void next(); }} noValidate>
        <Stepper current={step} />
        <h3 className="mt-5 font-semibold text-ink">{SECTION_TITLES[step]}</h3>
        {error && <div className="mt-3"><Alert>{error}</Alert></div>}

        <div className="mt-4 space-y-4">
          {step === 0 && (
            <>
              <Input label="Employer" placeholder="e.g. Talent Nation" value={employer} onChange={(e) => setEmployer(e.target.value)} maxLength={120} />
              <div className="grid gap-4 sm:grid-cols-2">
                <MoneyInput label="Monthly Salary Amount" placeholder="e.g. 850,000" value={salary} onChange={setSalary} error={fieldErrors.salary} />
                <Select label="Expected Payday Day of Month" value={payDay} onChange={(e) => setPayDay(Number(e.target.value))}>
                  {Array.from({ length: 28 }, (_, i) => <option key={i + 1} value={i + 1}>{ordinal(i + 1)}</option>)}
                </Select>
              </div>
            </>
          )}

          {step === 1 && (
            <div className="grid gap-4 sm:grid-cols-2">
              <Input label="Wallet Name" required placeholder="e.g Children school fees" value={walletName}
                onChange={(e) => setWalletName(e.target.value)} error={fieldErrors.walletName} maxLength={60} />
              <Select label="Select Category" value={walletCategory} onChange={(e) => setWalletCategory(e.target.value)}>
                {categories.map((c) => <option key={c} value={c}>{c}</option>)}
              </Select>
              <div>
                <MoneyInput label="Budget Target Amount (₦)" placeholder="e.g 1,500,000" value={noTarget ? null : target}
                  onChange={setTarget} disabled={noTarget} error={fieldErrors.target} />
                <div className="mt-2"><Checkbox label="No Targeted Amount" checked={noTarget} onChange={(e) => setNoTarget(e.target.checked)} /></div>
              </div>
              <div className="relative">
                <Select label="Accent Color" value={color} onChange={(e) => setColor(e.target.value)} className="pl-12">
                  {colors.map((c) => <option key={c} value={c}>{c}</option>)}
                </Select>
                <span aria-hidden className="pointer-events-none absolute bottom-[13px] left-4 size-5 rounded-full" style={{ backgroundColor: accent(color).bg }} />
              </div>
            </div>
          )}

          {step === 2 && (
            <div className="space-y-4 rounded-2xl border border-line p-4">
              <Select label="Bank Name" required value={bankCode} onChange={(e) => setBankCode(e.target.value)} error={fieldErrors.bankCode}
                hint={banks.isError ? "We couldn't load banks. Please try again." : undefined}>
                <option value="">{banks.isLoading ? "Loading banks…" : "e.g Access bank"}</option>
                {banks.data?.map((b) => <option key={b.code} value={b.code}>{b.name}</option>)}
              </Select>
              <div className="grid gap-4 sm:grid-cols-[1.4fr_1fr]">
                <Input label="Account  Number (10 Digits)" inputMode="numeric" maxLength={10} placeholder="e.g 1234567898" value={accountNumber}
                  onChange={(e) => setAccountNumber(e.target.value.replace(/\D/g, ""))} error={fieldErrors.accountNumber ?? lookupError} />
                <Select label="Select Category" value={benCategory} onChange={(e) => setBenCategory(e.target.value)}>
                  {categories.map((c) => <option key={c} value={c}>{c}</option>)}
                </Select>
              </div>
              <div aria-live="polite" className="-mt-2 min-h-5">
                {resolving && <p className="flex items-center gap-2 text-sm text-muted"><Spinner className="size-4" /> Checking account…</p>}
                {resolved && (
                  <p className="flex items-center gap-1.5 text-sm font-medium text-success-600">
                    {resolved.accountName} <CheckCircle2 className="size-4" aria-label="Account verified" />
                  </p>
                )}
              </div>
              <Input label="Payment Narration / Reference Note (optional)" placeholder="e.g., payment for rent" value={narration}
                onChange={(e) => setNarration(e.target.value)} maxLength={100} />
              <p className="text-xs text-muted">No one to pay yet? Leave this empty and continue.</p>
            </div>
          )}

          {step === 3 && (
            <>
              <div className="grid gap-4 sm:grid-cols-[1fr_160px]">
                <Input label="Rule Name" required placeholder="e.g Payment for gbese" value={ruleName}
                  onChange={(e) => setRuleName(e.target.value)} error={fieldErrors.ruleName} maxLength={60} />
                <Select label="Priority" value={priority} onChange={(e) => setPriority(Number(e.target.value))} hint="1 runs first">
                  {Array.from({ length: Math.max((rules.data?.length ?? 0) + 1, 10) }, (_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}
                </Select>
              </div>

              <fieldset>
                <legend className="mb-2 text-sm font-medium text-gray-700">Destination Type <span className="text-danger-600" aria-hidden>*</span></legend>
                <div className="grid gap-3 sm:grid-cols-2">
                  <RadioCard name="wizardDest" checked={destType === "Savings"} onChange={() => setDestType("Savings")}
                    icon={<WalletCards className="size-5" />} title="Move to Wallet" subtitle="Internal budget, savings account" />
                  <RadioCard name="wizardDest" checked={destType === "Beneficiary"} onChange={() => setDestType("Beneficiary")}
                    icon={<HandCoins className="size-5" />} title="Send to Beneficiary" subtitle="External bank payout" />
                </div>
              </fieldset>

              {destType === "Savings" ? (
                <Select label="Select Wallet" required value={walletId} onChange={(e) => setWalletId(e.target.value)} error={fieldErrors.walletId}>
                  <option value="">{wallets.isLoading ? "Loading…" : "Choose a wallet"}</option>
                  {wallets.data?.map((w) => <option key={w.id} value={w.id}>{w.name} (current bal: {naira(w.balance)})</option>)}
                </Select>
              ) : (
                <Select label="Select Beneficiary" required value={beneficiaryId} onChange={(e) => setBeneficiaryId(e.target.value)} error={fieldErrors.beneficiaryId}>
                  <option value="">Choose a beneficiary</option>
                  {beneficiary && <option value={beneficiary.id}>{beneficiary.nickname} ({beneficiary.bankName} · {beneficiary.accountNumber.slice(-4)})</option>}
                </Select>
              )}

              <fieldset>
                <legend className="mb-2 text-sm font-medium text-gray-700">Allocation Method &amp; Value <span className="text-danger-600" aria-hidden>*</span></legend>
                <Toggle value={amountType} onChange={setAmountType}
                  options={[{ value: "Fixed", label: "Fix Amount (₦)" }, { value: "Percentage", label: "Percentage (%)" }]} />
                <div className="mt-3">
                  {amountType === "Fixed"
                    ? <MoneyInput placeholder="e.g 30,000" value={fixed} onChange={setFixed} error={fieldErrors.amount} />
                    : <Input inputMode="decimal" placeholder="e.g 10" value={percent} aria-label="Percentage"
                        onChange={(e) => setPercent(e.target.value.replace(/[^\d.]/g, ""))} error={fieldErrors.amount} />}
                </div>
              </fieldset>
            </>
          )}
        </div>
        {/* Lets Enter submit the step. */}
        <button type="submit" className="hidden" tabIndex={-1} aria-hidden />
      </form>
    </Modal>
  );
}

/** Four icon boxes joined by a line: blue up to the current step, then a dot, then grey. */
function Stepper({ current }: { current: number }) {
  return (
    <ol className="mt-1 flex items-start" aria-label={`Step ${current + 1} of ${STEPS.length}`}>
      {STEPS.map((s, i) => {
        const Icon = s.icon;
        const reached = i <= current;
        return (
          <li key={s.title} className={cn("flex items-start", i < STEPS.length - 1 && "flex-1")} aria-current={i === current ? "step" : undefined}>
            <div className="flex w-20 flex-col items-center text-center">
              <span className={cn("flex size-10 items-center justify-center rounded-xl border",
                reached ? "border-brand-100 bg-brand-50 text-brand-500" : "border-line bg-white text-gray-400")}>
                <Icon className="size-5" aria-hidden />
              </span>
              <span className="mt-1.5 text-sm font-medium text-ink">{s.title}</span>
              <span className="text-[11px] text-muted">{s.sub}</span>
            </div>
            {i < STEPS.length - 1 && <Connector state={i < current ? "done" : i === current ? "current" : "todo"} />}
          </li>
        );
      })}
    </ol>
  );
}

function Connector({ state }: { state: "done" | "current" | "todo" }): ReactNode {
  return (
    <span aria-hidden className="relative mt-5 -mx-4 h-0.5 flex-1 bg-line">
      {state === "done" && <span className="absolute inset-0 bg-brand-500" />}
      {state === "current" && (
        <>
          <span className="absolute inset-y-0 left-0 w-1/2 bg-brand-500" />
          <span className="absolute left-1/2 top-1/2 size-2 -translate-x-1/2 -translate-y-1/2 rounded-full bg-brand-500" />
        </>
      )}
    </span>
  );
}
