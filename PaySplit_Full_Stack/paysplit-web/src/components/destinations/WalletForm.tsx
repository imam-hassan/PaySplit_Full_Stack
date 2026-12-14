import { useEffect, useState, type SyntheticEvent } from "react";
import { Briefcase, GraduationCap, HeartPulse, Home, Landmark, PiggyBank, Plane, Receipt, TrendingUp, Users } from "lucide-react";
import { errorMessage } from "../../api/client";
import { newIdempotencyKey, useSaveWallet, useWalletOptions, useWithdrawSavings } from "../../api/hooks";
import type { Wallet } from "../../api/types";
import { accent, naira } from "../../lib/format";
import { useToast } from "../ui/Bits";
import { Button } from "../ui/Button";
import { Checkbox, Input, MoneyInput, Select } from "../ui/Field";
import { Modal } from "../ui/Modal";
import { Alert } from "../ui/States";

const CATEGORY_ICONS: Record<string, typeof PiggyBank> = {
  Savings: PiggyBank, Emergency: HeartPulse, Vacation: Plane, Investment: TrendingUp, Rent: Home,
  Education: GraduationCap, Bills: Receipt, Business: Briefcase, Family: Users, Other: Landmark,
};

export function WalletIconBadge({ category, color, size = "md" }: { category: string; color: string; size?: "md" | "lg" }) {
  const Icon = CATEGORY_ICONS[category] ?? PiggyBank;
  return (
    <span className={size === "lg" ? "flex size-12 shrink-0 items-center justify-center rounded-xl text-white" : "flex size-9 shrink-0 items-center justify-center rounded-lg text-white"}
      style={{ backgroundColor: accent(color).bg }} aria-hidden>
      <Icon className={size === "lg" ? "size-6" : "size-5"} />
    </span>
  );
}

/** "Create New Wallet" from the Figma: name, category, target (or no target), accent colour. */
export function WalletFormModal({ open, onClose, wallet, onSaved }: {
  open: boolean; onClose: () => void; wallet?: Wallet | null; onSaved?: (w: Wallet) => void;
}) {
  const options = useWalletOptions();
  const save = useSaveWallet();
  const toast = useToast();
  const [name, setName] = useState("");
  const [category, setCategory] = useState("Emergency");
  const [color, setColor] = useState("Green");
  const [target, setTarget] = useState<number | null>(null);
  const [noTarget, setNoTarget] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setName(wallet?.name ?? "");
    setCategory(wallet?.category ?? "Emergency");
    setColor(wallet?.accentColor ?? "Green");
    setTarget(wallet?.targetAmount ?? null);
    setNoTarget(!!wallet && wallet.targetAmount === null);
    setError(null);
  }, [open, wallet]);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (!name.trim()) return setError("Give your wallet a name.");
    if (!noTarget && target !== null && target <= 0) return setError("The target must be more than zero.");
    try {
      const saved = await save.mutateAsync({
        id: wallet?.id,
        body: { name: name.trim(), category, accentColor: color, targetAmount: noTarget ? null : target },
      });
      toast.success(wallet ? "Wallet updated." : `${saved.name} created.`);
      onSaved?.(saved);
      onClose();
    } catch (err) {
      setError(errorMessage(err));
    }
  }

  const categories = options.data?.categories ?? Object.keys(CATEGORY_ICONS);
  const colors = options.data?.colors ?? ["Green", "Orange", "Purple", "Blue"];

  return (
    <Modal open={open} onClose={onClose} title={wallet ? "Edit Wallet" : "Create New Wallet"}>
      <form id="wallet-form" onSubmit={submit} className="space-y-5 pt-2" noValidate>
        {error && <Alert>{error}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Input label="Wallet Name" required placeholder="e.g. Children school fees" value={name} onChange={(e) => setName(e.target.value)} maxLength={60} />
          <Select label="Select Category" value={category} onChange={(e) => setCategory(e.target.value)}>
            {categories.map((c) => <option key={c} value={c}>{c}</option>)}
          </Select>
          <div>
            <MoneyInput label="Budget Target Amount (₦)" placeholder="e.g. 1,500,000" value={noTarget ? null : target} onChange={setTarget} disabled={noTarget} />
            <div className="mt-2"><Checkbox label="No targeted amount" checked={noTarget} onChange={(e) => setNoTarget(e.target.checked)} /></div>
          </div>
          <fieldset>
            <legend className="mb-1.5 text-sm font-medium text-gray-700">Accent Colour</legend>
            <div className="flex flex-wrap gap-2">
              {colors.map((c) => (
                <label key={c} title={c} className="cursor-pointer">
                  <input type="radio" name="accent" value={c} checked={color === c} onChange={() => setColor(c)} className="peer sr-only" />
                  <span className="block size-9 rounded-full ring-offset-2 peer-checked:ring-2 peer-checked:ring-ink peer-focus-visible:ring-2 peer-focus-visible:ring-brand-500"
                    style={{ backgroundColor: accent(c).bg }} />
                  <span className="sr-only">{c}</span>
                </label>
              ))}
            </div>
          </fieldset>
        </div>
        <div className="flex gap-3 pt-2">
          <Button variant="secondary" block onClick={onClose}>Cancel</Button>
          <Button type="submit" block loading={save.isPending}>{wallet ? "Save changes" : "Create wallet"}</Button>
        </div>
      </form>
    </Modal>
  );
}

/** Move money from a wallet back to the salary account. */
export function WithdrawModal({ wallet, onClose }: { wallet: Wallet | null; onClose: () => void }) {
  const withdraw = useWithdrawSavings();
  const toast = useToast();
  const [amount, setAmount] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);
  // One key per opening of the dialog: a double-click or retry can't withdraw twice.
  const [key, setKey] = useState(newIdempotencyKey);

  useEffect(() => { if (wallet) { setAmount(null); setError(null); setKey(newIdempotencyKey()); } }, [wallet]);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (!wallet) return;
    if (!amount || amount <= 0) return setError("Enter an amount.");
    if (amount > wallet.balance) return setError(`You can withdraw up to ${naira(wallet.balance)}.`);
    try {
      await withdraw.mutateAsync({ id: wallet.id, amount, key });
      toast.success(`${naira(amount)} moved to your salary account.`);
      onClose();
    } catch (err) {
      setError(errorMessage(err));
    }
  }

  return (
    <Modal open={!!wallet} onClose={onClose} title="Withdraw from wallet" size="sm"
      description={wallet ? `${wallet.name} has ${naira(wallet.balance)}. Money goes back to your salary account.` : undefined}>
      <form onSubmit={submit} className="space-y-4 pt-2" noValidate>
        {error && <Alert>{error}</Alert>}
        <MoneyInput label="Amount" required value={amount} onChange={setAmount} autoFocus />
        {wallet && (
          <button type="button" className="text-sm font-medium text-brand-600 hover:underline" onClick={() => setAmount(wallet.balance)}>
            Withdraw everything
          </button>
        )}
        <Button type="submit" block loading={withdraw.isPending}>Withdraw</Button>
      </form>
    </Modal>
  );
}
