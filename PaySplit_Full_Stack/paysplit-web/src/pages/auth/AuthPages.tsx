import { useEffect, useState, type SyntheticEvent } from "react";
import { Link, useNavigate, useSearchParams } from "react-router-dom";
import { Star } from "lucide-react";
import { api, ApiError, errorMessage } from "../../api/client";
import { useAuth } from "../../auth/AuthContext";
import { AuthShell, OtpInput, SuccessBurst } from "../../components/auth/AuthShell";
import { Button } from "../../components/ui/Button";
import { Checkbox, Input } from "../../components/ui/Field";
import { Alert } from "../../components/ui/States";

const PASSWORD_HINT = "At least 8 characters, with an uppercase letter, a lowercase letter and a number.";
const linkCls = "font-medium text-brand-500 underline underline-offset-4 hover:text-brand-600";

function passwordProblem(pw: string): string | null {
  if (pw.length < 8) return "Use at least 8 characters.";
  if (!/[A-Z]/.test(pw) || !/[a-z]/.test(pw) || !/\d/.test(pw)) return "Add an uppercase letter, a lowercase letter and a number.";
  return null;
}

// ---------- Login (user and admin): "Welcome back!" ----------

export function LoginPage({ admin = false }: { admin?: boolean }) {
  const { login } = useAuth();
  const navigate = useNavigate();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [remember, setRemember] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (!email.trim() || !password) return setError("Enter your email and password.");
    setError(null);
    setBusy(true);
    try {
      // On success the route guard moves you on (confirm email → KYC → dashboard).
      await login(email.trim(), password, { admin, remember });
    } catch (err) {
      if (err instanceof ApiError && err.code === "email_not_confirmed") {
        navigate(`/confirm-email?email=${encodeURIComponent(email.trim())}`);
        return;
      }
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthShell
      title={admin ? "Admin sign in" : "Welcome back!"}
      subtitle={admin ? "Sign in with your admin account" : "Please enter your details, to log in to your account"}
      footer={
        <>
          <Button type="submit" form="login-form" block size="lg" loading={busy}>Confirm</Button>
          <p className="mt-4 text-center text-sm text-gray-600">
            {admin
              ? <Link to="/login" className={linkCls}>Back to user sign in</Link>
              : <>Don't have an account? <Link to="/register" className={linkCls}>Create One</Link></>}
          </p>
        </>
      }>
      <form id="login-form" onSubmit={submit} className="space-y-4" noValidate>
        {error && <Alert>{error}</Alert>}
        <Input label="Email" type="email" autoComplete="email" placeholder="Enter your email" value={email} onChange={(e) => setEmail(e.target.value)} />
        <Input label="Password" type="password" autoComplete="current-password" placeholder="••••••" value={password} onChange={(e) => setPassword(e.target.value)} />
        <div className="flex items-center justify-between gap-3">
          <Checkbox label="Remember for 30 days" checked={remember} onChange={(e) => setRemember(e.target.checked)} />
          {!admin && <Link to="/forgot-password" className="text-sm font-medium text-brand-500 hover:underline">Forgot password</Link>}
        </div>
      </form>
    </AuthShell>
  );
}

// ---------- Register: "Create an account" ----------

export function RegisterPage() {
  const { register } = useAuth();
  const [form, setForm] = useState({ firstName: "", lastName: "", email: "", password: "" });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [k]: e.target.value }));

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    const v: Record<string, string> = {};
    const contact = form.email.trim();
    if (!form.firstName.trim()) v.firstName = "Enter your first name.";
    if (!form.lastName.trim()) v.lastName = "Enter your last name.";
    if (!contact) v.email = "Enter your email address.";
    else if (/^\+?[\d\s-]{7,}$/.test(contact)) v.email = "Sign-up with a phone number is coming soon. Please use your email for now.";
    else if (!/^\S+@\S+\.\S+$/.test(contact)) v.email = "Enter a valid email address.";
    const pw = passwordProblem(form.password);
    if (pw) v.password = pw;
    setErrors(v);
    if (Object.keys(v).length) return;

    setBusy(true);
    setError(null);
    try {
      // Signs you in; next comes "Please check your email".
      await register({ firstName: form.firstName.trim(), lastName: form.lastName.trim(), email: contact, password: form.password });
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthShell
      title="Create an account"
      subtitle="Enter your email to create account"
      footer={
        <>
          <Button type="submit" form="register-form" block size="lg" loading={busy}>Confirm</Button>
          <p className="mt-4 text-center text-sm text-gray-600">Already have an account? <Link to="/login" className={linkCls}>Sign in</Link></p>
        </>
      }>
      <form id="register-form" onSubmit={submit} className="space-y-4" noValidate>
        {error && <Alert>{error}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Input label="First Name" autoComplete="given-name" placeholder="Enter first name" value={form.firstName} onChange={set("firstName")} error={errors.firstName} />
          <Input label="Last Name" autoComplete="family-name" placeholder="Enter last name" value={form.lastName} onChange={set("lastName")} error={errors.lastName} />
        </div>
        <Input label="Email or phone number" type="text" inputMode="email" autoComplete="email" placeholder="Enter your email/phone number"
          value={form.email} onChange={set("email")} error={errors.email} />
        <Input label="Password" type="password" autoComplete="new-password" placeholder="Create a password" value={form.password}
          onChange={set("password")} error={errors.password} hint={errors.password ? undefined : PASSWORD_HINT} />
      </form>
    </AuthShell>
  );
}

/** After the email code: the account's first password (the sign-up form has none, as in the Figma). */
function CreatePasswordStep() {
  const { refreshUser } = useAuth();
  const [pw, setPw] = useState("");
  const [confirm, setConfirm] = useState("");
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    const v: Record<string, string> = {};
    const problem = passwordProblem(pw);
    if (problem) v.pw = problem;
    if (!v.pw && confirm !== pw) v.confirm = "The two passwords don't match.";
    setErrors(v);
    if (Object.keys(v).length) return;
    setBusy(true);
    setError(null);
    try {
      await api("/api/me/set-password", { method: "POST", body: { newPassword: pw } });
      await refreshUser(); // hasPassword is now true, so the welcome screen shows
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthShell title="Create a password" subtitle="You'll use it with your email to sign in." closeTo={null}
      footer={<Button type="submit" form="password-form" block size="lg" loading={busy}>Confirm</Button>}>
      <form id="password-form" onSubmit={submit} className="space-y-4" noValidate>
        {error && <Alert>{error}</Alert>}
        <Input label="Password" type="password" autoComplete="new-password" placeholder="Create a password" value={pw}
          onChange={(e) => setPw(e.target.value)} error={errors.pw} hint={errors.pw ? undefined : PASSWORD_HINT} />
        <Input label="Confirm password" type="password" autoComplete="new-password" placeholder="Enter it again" value={confirm}
          onChange={(e) => setConfirm(e.target.value)} error={errors.confirm} />
      </form>
    </AuthShell>
  );
}

// ---------- Confirm email: "Please check your email" + "Welcome to PaySplit" ----------

/**
 * Two ways in:
 *  - signed in right after registering (or logging in unconfirmed): uses /api/me/verify-email
 *  - not signed in, from the login screen: /confirm-email?email=..., uses /api/auth/confirm-email
 */
export function ConfirmEmailPage() {
  const { user, verifyEmail } = useAuth();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const email = user?.email ?? params.get("email") ?? "";
  const [code, setCode] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [cooldown, setCooldown] = useState(0);
  const [resent, setResent] = useState(false);
  const [done, setDone] = useState(false);

  useEffect(() => {
    if (cooldown <= 0) return;
    const t = setTimeout(() => setCooldown((c) => c - 1), 1000);
    return () => clearTimeout(t);
  }, [cooldown]);

  async function submit(e?: SyntheticEvent) {
    e?.preventDefault();
    if (code.length !== 6) return setError("Enter the 6-digit code from your email.");
    setBusy(true);
    setError(null);
    try {
      if (user) await verifyEmail(code);
      else await api("/api/auth/confirm-email", { method: "POST", anonymous: true, body: { email, code } });
      setDone(true);
    } catch (err) {
      setError(errorMessage(err));
      setCode("");
    } finally {
      setBusy(false);
    }
  }

  // Submit as soon as the 6th digit is typed or pasted.
  useEffect(() => { if (code.length === 6 && !busy && !done) void submit(); /* eslint-disable-line react-hooks/exhaustive-deps */ }, [code]);

  async function resend() {
    setError(null);
    try {
      if (user) await api("/api/me/resend-verification", { method: "POST" });
      else await api("/api/auth/resend-confirmation", { method: "POST", anonymous: true, body: { email } });
      setResent(true);
      setCooldown(30);
    } catch (err) {
      setError(errorMessage(err));
    }
  }

  // Already confirmed, or just confirmed: the "Welcome to PaySplit" modal.
  if (done || user?.emailConfirmed) {
    if (user && user.hasPassword === false) return <CreatePasswordStep />;
    if (!user) {
      return (
        <AuthShell title="Email confirmed" subtitle="You can now sign in to your account." footer={
          <Button block size="lg" data-autofocus onClick={() => navigate("/login")}>Continue to sign in</Button>
        }>
          <SuccessBurst />
        </AuthShell>
      );
    }
    return <WelcomeModal firstName={user.firstName} />;
  }

  if (!email) {
    return (
      <AuthShell title="Confirm your email" subtitle="Sign in and we'll send you a code." footer={
        <Button block size="lg" data-autofocus onClick={() => navigate("/login")}>Go to sign in</Button>
      }><span /></AuthShell>
    );
  }

  return (
    <AuthShell
      title="Please check your email"
      subtitle={<>We've sent a code to <span className="font-medium text-ink">{email}</span></>}
      closeTo={user ? null : "/"}
      footer={<Button type="submit" form="otp-form" block size="lg" loading={busy}>Verify email</Button>}>
      <form id="otp-form" onSubmit={submit} className="space-y-4" noValidate>
        <OtpInput value={code} onChange={(v) => { setCode(v); setError(null); }} invalid={!!error} disabled={busy} />
        {error && <p role="alert" className="text-center text-sm text-danger-600">{error}</p>}
        <p className="text-center text-sm text-gray-600" aria-live="polite">
          {resent && cooldown > 0 ? <>New code sent. You can ask again in {cooldown}s.</> : (
            <>Didn't get a code?{" "}
              <button type="button" onClick={resend} className="underline underline-offset-2 hover:text-ink">Click to resend</button>.</>
          )}
        </p>
      </form>
    </AuthShell>
  );
}

/** "Welcome to PaySplit, Paul": shown once the email is confirmed. */
function WelcomeModal({ firstName }: { firstName: string }) {
  const navigate = useNavigate();
  return (
    <AuthShell wide closeTo={null} title={`Welcome to PaySplit, ${firstName}`}
      subtitle="Your account and security credentials are confirmed. Let's personalise your profile and set up your salary partitions in under 3 minutes."
      footer={
        <div className="grid gap-3 sm:grid-cols-2">
          <Button variant="secondary" size="lg" block onClick={() => navigate("/dashboard", { replace: true })}>Go to Dashboard</Button>
          <Button size="lg" block data-autofocus onClick={() => navigate("/verify", { replace: true })}>Continue to KYC</Button>
        </div>
      }>
      <div className="-mt-2"><SuccessBurst /></div>
      <ol className="mt-2 grid gap-4 sm:grid-cols-2">
        {[["Step 1", "Profile & Identity Verification", "Biometric liveness"], ["Step 2", "Setup Checklist", "Income, wallets & rules"]].map(([step, title, sub]) => (
          <li key={step} className="rounded-2xl border border-line p-5">
            <span className="inline-flex items-center gap-1.5 rounded-full bg-gray-100 px-3 py-1 text-xs text-gray-600"><Star className="size-3.5 fill-gray-400 text-gray-400" aria-hidden />{step}</span>
            <p className="mt-3 font-semibold">{title}</p>
            <p className="mt-1 text-sm text-gray-600">{sub}</p>
          </li>
        ))}
      </ol>
    </AuthShell>
  );
}

// ---------- Forgot / reset password ----------

export function ForgotPasswordPage() {
  const [email, setEmail] = useState("");
  const [sent, setSent] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (!/^\S+@\S+\.\S+$/.test(email.trim())) return setError("Enter a valid email address.");
    setBusy(true);
    setError(null);
    try {
      await api("/api/auth/forgot-password", { method: "POST", body: { email: email.trim() }, anonymous: true });
      setSent(true);
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthShell title="Forgot password?" subtitle={sent ? "Check your inbox for a reset link." : "Enter your email and we'll send you a reset link"}
      footer={
        <>
          {!sent && <Button type="submit" form="forgot-form" block size="lg" loading={busy}>Send reset link</Button>}
          <p className={sent ? "text-center text-sm text-gray-600" : "mt-4 text-center text-sm text-gray-600"}>
            Remembered it? <Link to="/login" className={linkCls}>Back to sign in</Link>
          </p>
        </>
      }>
      {sent ? (
        <Alert tone="success">If an account exists for {email}, a reset link is on its way.</Alert>
      ) : (
        <form id="forgot-form" onSubmit={submit} className="space-y-4" noValidate>
          {error && <Alert>{error}</Alert>}
          <Input label="Email" type="email" autoComplete="email" placeholder="Enter your email" value={email} onChange={(e) => setEmail(e.target.value)} />
        </form>
      )}
    </AuthShell>
  );
}

export function ResetPasswordPage() {
  const [params] = useSearchParams();
  const navigate = useNavigate();
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);
  const email = params.get("email") ?? "";
  const token = params.get("token") ?? "";

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    const problem = passwordProblem(password);
    if (problem) return setError(problem);
    if (password !== confirm) return setError("The passwords don't match.");
    setBusy(true);
    setError(null);
    try {
      await api("/api/auth/reset-password", { method: "POST", body: { email, token, newPassword: password }, anonymous: true });
      setDone(true);
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  if (!email || !token) {
    return (
      <AuthShell title="Link not valid" subtitle="This reset link is incomplete. Please request a new one."
        footer={<Button block size="lg" data-autofocus onClick={() => navigate("/forgot-password")}>Request a new link</Button>}><span /></AuthShell>
    );
  }

  if (done) {
    return (
      <AuthShell title="Password updated" subtitle="You've been signed out everywhere. Sign in with your new password."
        footer={<Button block size="lg" data-autofocus onClick={() => navigate("/login")}>Continue to sign in</Button>}>
        <SuccessBurst />
      </AuthShell>
    );
  }

  return (
    <AuthShell title="Set a new password" subtitle={`For ${email}`}
      footer={<Button type="submit" form="reset-form" block size="lg" loading={busy}>Save new password</Button>}>
      <form id="reset-form" onSubmit={submit} className="space-y-4" noValidate>
        {error && <Alert>{error}</Alert>}
        <Input label="New password" type="password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} hint={PASSWORD_HINT} />
        <Input label="Confirm new password" type="password" autoComplete="new-password" value={confirm} onChange={(e) => setConfirm(e.target.value)} />
      </form>
    </AuthShell>
  );
}
