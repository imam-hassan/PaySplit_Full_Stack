import { useEffect, useState, type SyntheticEvent } from "react";
import { CheckCircle2 } from "lucide-react";
import { errorMessage } from "../../api/client";
import { resolveAccount, useBanks, useCreateBeneficiary } from "../../api/hooks";
import type { Beneficiary, ResolvedAccount } from "../../api/types";
import { useToast } from "../ui/Bits";
import { Button } from "../ui/Button";
import { Input, Select } from "../ui/Field";
import { Modal } from "../ui/Modal";
import { Alert, Spinner } from "../ui/States";

/**
 * Add a beneficiary. As soon as the account number and bank are filled, we look up the real
 * account name (name enquiry), so the user can see they're paying the right person.
 */
export function BeneficiaryFormModal({ open, onClose, onSaved }: { open: boolean; onClose: () => void; onSaved?: (b: Beneficiary) => void }) {
  const banks = useBanks();
  const create = useCreateBeneficiary();
  const toast = useToast();
  const [nickname, setNickname] = useState("");
  const [accountNumber, setAccountNumber] = useState("");
  const [bankCode, setBankCode] = useState("");
  const [resolved, setResolved] = useState<ResolvedAccount | null>(null);
  const [resolving, setResolving] = useState(false);
  const [lookupError, setLookupError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setNickname(""); setAccountNumber(""); setBankCode(""); setResolved(null); setLookupError(null); setError(null);
  }, [open]);

  // Name enquiry, debounced, cancelled if the inputs change.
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

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (!nickname.trim()) return setError("Give this person a name you'll recognise, e.g. Mum.");
    if (!resolved) return setError("Check the account number and bank first.");
    try {
      const b = await create.mutateAsync({ nickname: nickname.trim(), accountNumber, bankCode });
      toast.success(`${b.nickname} added.`);
      onSaved?.(b);
      onClose();
    } catch (err) {
      setError(errorMessage(err));
    }
  }

  return (
    <Modal open={open} onClose={onClose} title="Add Beneficiary" description="Send part of your salary to family, friends or bills.">
      <form onSubmit={submit} className="space-y-4 pt-2" noValidate>
        {error && <Alert>{error}</Alert>}
        <Select label="Bank" required value={bankCode} onChange={(e) => setBankCode(e.target.value)}
          hint={banks.isError ? "We couldn't load banks. Please try again." : undefined}>
          <option value="">{banks.isLoading ? "Loading banks…" : "Choose a bank"}</option>
          {banks.data?.map((b) => <option key={b.code} value={b.code}>{b.name}</option>)}
        </Select>
        <Input label="Account number" required inputMode="numeric" maxLength={10} placeholder="10 digits"
          value={accountNumber} onChange={(e) => setAccountNumber(e.target.value.replace(/\D/g, ""))} error={lookupError} />
        <div aria-live="polite" className="min-h-6">
          {resolving && <p className="flex items-center gap-2 text-sm text-muted"><Spinner className="size-4" /> Checking account…</p>}
          {resolved && (
            <p className="flex items-center gap-2 rounded-xl bg-success-50 px-3 py-2 text-sm font-medium text-success-600">
              <CheckCircle2 className="size-4" aria-hidden /> {resolved.accountName}
            </p>
          )}
        </div>
        <Input label="Nickname" required placeholder="e.g. Mum" value={nickname} onChange={(e) => setNickname(e.target.value)} maxLength={60} />
        <Button type="submit" block loading={create.isPending} disabled={!resolved}>Save beneficiary</Button>
      </form>
    </Modal>
  );
}
