import { useState, type SyntheticEvent, type ReactNode } from "react";
import { useNavigate } from "react-router-dom";
import { BadgeCheck, Check, ChevronLeft, ChevronRight, Copy, IdCard, ScanFace, UserRound } from "lucide-react";
import { errorMessage } from "../api/client";
import { useCollectionAccount, useCreateCollectionAccount, useKyc, useUpdateProfile, useVerifyKyc } from "../api/hooks";
import type { CollectionAccount, KycIdType } from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { CelebrationModal } from "../components/auth/AuthShell";
import { SelfieCapture } from "../components/SelfieCapture";
import { Card, PageHeader, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { Input, Select } from "../components/ui/Field";
import { Alert, ErrorState, Skeleton } from "../components/ui/States";
import { cn, formatDate } from "../lib/format";

type Step = 0 | 1 | 2;

const STEPS = [
  { title: "Profile Basics", icon: UserRound, help: "We'll use this number for verification and messages about your account." },
  { title: "Identity Verification", icon: IdCard, help: "Your BVN or NIN confirms who you are. We only keep the last 4 digits." },
  { title: "Biometrics Liveness", icon: ScanFace, help: "A quick selfie proves it's really you. It's checked by our partner and never stored by PaySplit." },
] as const;

/** "Complete KYC" from the Figma: three steps on the right, progress on the left, then "Identity Approved". */
export function KycPage() {
  const kyc = useKyc();
  const { user, refreshUser } = useAuth();
  const navigate = useNavigate();
  const verify = useVerifyKyc();
  const updateProfile = useUpdateProfile();
  const createAccount = useCreateCollectionAccount();
  const existingAccount = useCollectionAccount(!!user?.hasCollectionAccount);

  const [step, setStep] = useState<Step>(0);
  const [country, setCountry] = useState("NG");
  const [phone, setPhone] = useState(() => (user?.phoneNumber ?? "").replace(/^\+?234/, "").replace(/^0/, ""));
  const [idType, setIdType] = useState<KycIdType>("BVN");
  const [idNumber, setIdNumber] = useState("");
  const [selfie, setSelfie] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [approved, setApproved] = useState(false);

  if (kyc.isLoading) return <Skeleton className="h-[560px]" />;
  if (kyc.isError) return <ErrorState error={kyc.error} onRetry={() => kyc.refetch()} />;
  const status = kyc.data!;
  // Liveness can be switched off on the server (Dojah:RequireLiveness). Then KYC is NIN only, two steps.
  const liveness = status.livenessRequired !== false;
  const account = verify.data?.collectionAccount ?? createAccount.data ?? existingAccount.data ?? null;

  // Already verified (and not just now): show the summary instead of the wizard.
  if (status.status === "Verified" && !approved) {
    return (
      <div className="mx-auto max-w-2xl">
        <PageHeader title="Identity verification" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Verification" }]} />
        <Card className="p-8 text-center">
          <div className="mx-auto mb-4 flex size-14 items-center justify-center rounded-full bg-success-50 text-success-600"><BadgeCheck className="size-8" /></div>
          <h2 className="text-xl font-semibold">Identity approved</h2>
          <p className="mt-1 text-muted">
            {status.idType} {status.idNumberMasked ?? ""}{liveness ? " and liveness check" : ""} confirmed{status.verifiedAt ? ` on ${formatDate(status.verifiedAt)}` : ""}.
          </p>
          {account ? <AccountBox account={account} /> : (
            <div className="mt-6 space-y-3">
              <Alert tone="warning">Your salary account isn't ready yet.</Alert>
              <Button loading={createAccount.isPending} onClick={() => createAccount.mutate(undefined, { onSuccess: () => void refreshUser() })}>Create my salary account</Button>
              {createAccount.isError && <Alert>{errorMessage(createAccount.error)}</Alert>}
            </div>
          )}
          <Button variant="secondary" className="mt-6" onClick={() => navigate("/dashboard")}>Go to dashboard</Button>
        </Card>
      </div>
    );
  }

  const steps = liveness ? STEPS : STEPS.slice(0, 2);
  const lastStep = (steps.length - 1) as Step;
  const idKind: KycIdType = liveness ? idType : "NIN";
  const failedReason = verify.data?.status === "Failed" ? verify.data.reason : status.lastFailureReason;
  const attemptsLeft = status.attemptsLeftToday;

  async function next(e: SyntheticEvent) {
    e.preventDefault();
    setError(null);

    if (step === 0) {
      const digits = phone.replace(/\D/g, "");
      if (digits.length !== 10) return setError("Enter your 10-digit mobile number, e.g. 803 456 7890.");
      if (user && `+234${digits}` !== user.phoneNumber) {
        try {
          await updateProfile.mutateAsync({ firstName: user.firstName, lastName: user.lastName, phoneNumber: `+234${digits}` });
        } catch (err) { return setError(errorMessage(err)); }
      }
      return setStep(1);
    }

    if (step === 1) {
      if (!/^\d{11}$/.test(idNumber)) return setError(`${idKind} must be exactly 11 digits.`);
      if (liveness) return setStep(2);
    }

    if (liveness && !selfie) return setError("Take a selfie or upload a clear photo of your face.");
    try {
      const res = await verify.mutateAsync(liveness ? { idType: idKind, idNumber, selfieImage: selfie! } : { idType: "NIN", idNumber });
      if (res.status === "Verified") {
        await refreshUser();
        setApproved(true);
      } else {
        setSelfie(null);
        // A wrong ID number sends you back to fix it; a bad selfie keeps you here.
        if (/find that|check the number|already linked/i.test(res.reason ?? "")) setStep(1);
      }
    } catch (err) {
      setError(errorMessage(err));
    }
  }

  const current = STEPS[step];

  return (
    <div>
      <PageHeader title="Complete KYC" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Onboarding" }]} />

      <div className="grid gap-4 rounded-[24px] border border-line bg-white p-3 lg:grid-cols-[340px_1fr]">
        {/* ---------- Left: progress ---------- */}
        <aside className="flex flex-col items-center rounded-2xl bg-gradient-to-b from-brand-50 to-white px-6 py-10 text-center">
          <div className="flex size-24 items-center justify-center rounded-3xl bg-white shadow-sm ring-1 ring-line" aria-hidden>
            <current.icon className="size-11 text-gray-500" />
          </div>
          <ol className="mt-10 space-y-6" aria-label="KYC steps">
            {steps.map((s, i) => {
              const done = i < step;
              const active = i === step;
              return (
                <li key={s.title} aria-current={active ? "step" : undefined} className="flex flex-col items-center gap-1.5">
                  <span className={cn("flex size-6 items-center justify-center rounded-full border-2",
                    done ? "border-brand-500 bg-brand-500 text-white" : active ? "border-brand-500 bg-brand-500 text-white" : "border-gray-300 text-gray-300")}>
                    <Check className="size-3.5" strokeWidth={3} aria-hidden />
                  </span>
                  <span className={cn("text-lg", active ? "font-medium text-brand-500" : done ? "text-gray-700" : "text-gray-400")}>{s.title}</span>
                  <span className="sr-only">{done ? "(done)" : active ? "(current step)" : "(to do)"}</span>
                </li>
              );
            })}
          </ol>
          <p className="mt-10 max-w-[260px] text-sm text-gray-700">{current.help}</p>
        </aside>

        {/* ---------- Right: the current step ---------- */}
        <section className="rounded-2xl bg-gray-50 p-2" aria-labelledby="step-title">
          <div className="flex items-center justify-between px-3 py-2 text-sm">
            <button type="button" disabled={step === 0} onClick={() => { setError(null); setStep((s) => (s - 1) as Step); }}
              className="flex items-center gap-1 text-gray-600 hover:text-ink disabled:opacity-40"><ChevronLeft className="size-4" aria-hidden /> Previous</button>
            {step === 0 && (
              <button type="button" onClick={() => { setError(null); setStep(1); }} className="flex items-center gap-1 text-brand-500 hover:underline">
                Skip step <ChevronRight className="size-4" aria-hidden />
              </button>
            )}
          </div>

          <form onSubmit={next} noValidate className="flex min-h-[460px] flex-col rounded-2xl border border-line bg-white px-6 py-8 sm:px-12 sm:py-10">
            <h2 id="step-title" className="text-2xl font-medium">{current.title}</h2>
            <p className="mt-1 text-gray-600">
              {step === 0 && "Select your operating region and default currency for salary processing."}
              {step === 1 && (liveness ? "Enter your Bank Verification Number or National Identification Number." : "Enter your National Identification Number (NIN).")}
              {step === 2 && "Take a live selfie. Face the camera in good light, without glasses or a hat."}
            </p>

            <div className="mt-8 flex-1 space-y-5">
              {error && <Alert>{error}</Alert>}
              {step === lastStep && failedReason && !error && (
                <Alert>{failedReason} {attemptsLeft > 0 ? `You have ${attemptsLeft} tries left today.` : "You've used all your tries for today."}</Alert>
              )}

              {step === 0 && (
                <>
                  <Select label="Country" value={country} onChange={(e) => setCountry(e.target.value)}
                    hint={country !== "NG" ? "Only Nigeria is supported for now." : "Salary is processed in Naira (₦)."}>
                    <option value="NG">Nigeria</option>
                    <option value="GH" disabled>Ghana (coming soon)</option>
                    <option value="KE" disabled>Kenya (coming soon)</option>
                  </Select>
                  <PhoneField value={phone} onChange={setPhone} />
                </>
              )}

              {step === 1 && (
                <>
                  {liveness && <fieldset>
                    <legend className="mb-2 text-sm font-medium text-gray-700">ID type</legend>
                    <div className="inline-flex rounded-xl border border-line bg-gray-100 p-1">
                      {(["BVN", "NIN"] as const).map((t) => (
                        <label key={t} className={cn("cursor-pointer rounded-lg px-5 py-1.5 text-sm font-medium", idType === t ? "bg-white shadow-sm" : "text-gray-600")}>
                          <input type="radio" name="idType" value={t} checked={idType === t} onChange={() => setIdType(t)} className="sr-only" />{t}
                        </label>
                      ))}
                    </div>
                  </fieldset>}
                  <Input label={idKind === "BVN" ? "Bank Verification Number (BVN)" : "National Identification Number (NIN)"}
                    inputMode="numeric" autoComplete="off" maxLength={11} placeholder="11 digits"
                    value={idNumber} onChange={(e) => setIdNumber(e.target.value.replace(/\D/g, ""))}
                    hint={idKind === "BVN" ? "Dial *565*0# on your registered line to see your BVN. Sandbox test BVN: 22222222222" : "Sandbox test NIN: 70123456789"} />
                </>
              )}

              {step === 2 && <SelfieCapture value={selfie} onChange={setSelfie} />}
            </div>

            <Button type="submit" block size="lg" className="mt-8"
              loading={updateProfile.isPending || verify.isPending}
              disabled={step === lastStep && attemptsLeft <= 0}>
              {step < lastStep ? "Continue" : verify.isPending ? "Checking your identity…" : "Verify my identity"}
            </Button>
          </form>
        </section>
      </div>

      <CelebrationModal open={approved} title="Identity Approved"
        message={<>
          <p>Your {idKind}{liveness ? " and liveness check have" : " has"} been authenticated by the provider.</p>
          {account && <p className="mt-3 text-sm">Your salary account: <b className="tabular-nums text-ink">{account.accountNumber}</b> · {account.bankName}</p>}
          {!account && verify.data?.collectionAccountError && <p className="mt-3 text-sm text-warning-600">{verify.data.collectionAccountError}</p>}
        </>}>
        <Button block size="lg" onClick={() => navigate("/dashboard", { replace: true })}>Continue to Setup Checklist</Button>
      </CelebrationModal>
    </div>
  );
}

function PhoneField({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  return (
    <div>
      <label htmlFor="kyc-phone" className="mb-1.5 block text-sm font-medium text-gray-700">Mobile Phone Number</label>
      <div className="flex h-12 overflow-hidden rounded-xl border border-line bg-white focus-within:border-brand-400 focus-within:ring-4 focus-within:ring-brand-100">
        <span className="flex items-center border-r border-line px-3 text-[15px] text-gray-700">+234</span>
        <input id="kyc-phone" type="tel" inputMode="numeric" autoComplete="tel-national" placeholder="803 456 7890"
          value={value} onChange={(e) => onChange(e.target.value.replace(/[^\d ]/g, "").replace(/^0/, "").slice(0, 12))}
          className="flex-1 px-3 text-[15px] outline-none placeholder:text-gray-400" />
      </div>
    </div>
  );
}

/** Salary account details with copy buttons. Also used on the dashboard. */
export function AccountBox({ account }: { account: CollectionAccount | null }) {
  const toast = useToast();
  if (!account) return null;
  const copy = (text: string, what: string) =>
    navigator.clipboard.writeText(text).then(() => toast.success(`${what} copied`), () => toast.error("Couldn't copy. Please copy it by hand."));

  return (
    <div className="mt-6 rounded-2xl border border-line bg-gray-50 p-5 text-left">
      <p className="text-sm text-muted">Give your employer these details for your salary:</p>
      <dl className="mt-3 space-y-3">
        {[["Account number", account.accountNumber], ["Bank", account.bankName], ["Account name", account.accountName]].map(([label, value]) => (
          <Row key={label} label={label} value={value} big={label === "Account number"}
            action={<button type="button" onClick={() => copy(value, label)} aria-label={`Copy ${label.toLowerCase()}`}
              className="rounded-lg p-2 text-muted hover:bg-white hover:text-ink"><Copy className="size-4" /></button>} />
        ))}
      </dl>
    </div>
  );
}

function Row({ label, value, big, action }: { label: string; value: string; big?: boolean; action: ReactNode }) {
  return (
    <div className="flex items-center justify-between gap-3">
      <div>
        <dt className="text-xs text-muted">{label}</dt>
        <dd className={cn("font-semibold", big && "text-xl tracking-wider tabular-nums")}>{value}</dd>
      </div>
      {action}
    </div>
  );
}
