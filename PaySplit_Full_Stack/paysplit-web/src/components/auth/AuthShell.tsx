import { useEffect, useRef, type ClipboardEvent, type KeyboardEvent, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { useNavigate } from "react-router-dom";
import { Check, X } from "lucide-react";
import { LandingPage } from "../../pages/Landing";
import { cn } from "../../lib/format";

/** The black octagon mark at the top of every auth modal in the Figma. */
export function AuthMark() {
  return (
    <svg viewBox="0 0 48 48" className="mx-auto size-12" aria-hidden>
      <path d="M16 4h16l12 12v16L32 44H16L4 32V16z" fill="#0b0d12" />
      <path d="M13 37 37 11" stroke="#fff" strokeWidth="3.5" strokeLinecap="round" />
    </svg>
  );
}

/**
 * Auth screens are modals over the (blurred) landing page, as in the Figma.
 * The landing page behind is inert, so keyboard and screen-reader users stay inside the modal.
 */
export function AuthShell({ title, subtitle, children, footer, wide, closeTo = "/" }: {
  title: ReactNode;
  subtitle?: ReactNode;
  children: ReactNode;
  /** Primary button + link under the divider. */
  footer?: ReactNode;
  wide?: boolean;
  closeTo?: string | null;
}) {
  const navigate = useNavigate();
  const card = useRef<HTMLDivElement>(null);

  useEffect(() => {
    document.body.style.overflow = "hidden";
    requestAnimationFrame(() => card.current?.querySelector<HTMLElement>("input, button[data-autofocus]")?.focus());
    const onKey = (e: globalThis.KeyboardEvent) => { if (e.key === "Escape" && closeTo) navigate(closeTo); };
    document.addEventListener("keydown", onKey);
    return () => { document.body.style.overflow = ""; document.removeEventListener("keydown", onKey); };
  }, [navigate, closeTo]);

  return (
    <>
      <div inert aria-hidden className="pointer-events-none fixed inset-0 overflow-hidden">
        <div className="scale-[1.02] blur-[6px]"><LandingPage /></div>
      </div>
      <div className="fixed inset-0 z-40 bg-black/55" aria-hidden />
      <div className="fixed inset-0 z-50 overflow-y-auto">
        <div className="flex min-h-full items-center justify-center p-4 py-10">
          <div ref={card} role="dialog" aria-modal="true" aria-labelledby="auth-title"
            className={cn("relative w-full rounded-[24px] bg-white text-ink shadow-2xl", wide ? "max-w-[800px]" : "max-w-[540px]")}>
            {closeTo && (
              <button type="button" onClick={() => navigate(closeTo)} aria-label="Close"
                className="absolute right-5 top-5 rounded-lg p-1.5 text-gray-500 hover:bg-gray-100 hover:text-ink">
                <X className="size-5" />
              </button>
            )}
            <div className="px-6 pt-8 sm:px-8">
              <AuthMark />
              <h1 id="auth-title" className="mt-5 text-center text-2xl font-medium">{title}</h1>
              {subtitle && <p className="mt-1.5 text-center text-sm text-gray-600">{subtitle}</p>}
            </div>
            <div className="px-6 pb-6 pt-6 sm:px-8">{children}</div>
            {footer && <div className="border-t border-line px-6 pb-7 pt-6 sm:px-8">{footer}</div>}
          </div>
        </div>
      </div>
    </>
  );
}

/** Six single-digit boxes, as in "Please check your email". Supports typing, backspace and pasting the whole code. */
export function OtpInput({ value, onChange, length = 6, invalid, disabled }: {
  value: string; onChange: (v: string) => void; length?: number; invalid?: boolean; disabled?: boolean;
}) {
  const refs = useRef<(HTMLInputElement | null)[]>([]);
  const digits = Array.from({ length }, (_, i) => value[i] ?? "");

  const setAt = (i: number, d: string) => {
    const next = digits.slice();
    next[i] = d;
    onChange(next.join("").slice(0, length));
  };

  const onKeyDown = (i: number, e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "Backspace" && !digits[i] && i > 0) { refs.current[i - 1]?.focus(); setAt(i - 1, ""); e.preventDefault(); }
    if (e.key === "ArrowLeft" && i > 0) refs.current[i - 1]?.focus();
    if (e.key === "ArrowRight" && i < length - 1) refs.current[i + 1]?.focus();
  };

  const onPaste = (e: ClipboardEvent<HTMLInputElement>) => {
    const pasted = e.clipboardData.getData("text").replace(/\D/g, "").slice(0, length);
    if (!pasted) return;
    e.preventDefault();
    onChange(pasted);
    refs.current[Math.min(pasted.length, length - 1)]?.focus();
  };

  return (
    <fieldset className="flex justify-center gap-2 sm:gap-3">
      <legend className="sr-only">Enter the {length}-digit code</legend>
      {digits.map((d, i) => (
        <input key={i} ref={(el) => { refs.current[i] = el; }}
          value={d} disabled={disabled} inputMode="numeric" autoComplete={i === 0 ? "one-time-code" : "off"} maxLength={1}
          aria-label={`Digit ${i + 1}`} aria-invalid={invalid || undefined}
          onChange={(e) => {
            const v = e.target.value.replace(/\D/g, "").slice(-1);
            setAt(i, v);
            if (v && i < length - 1) refs.current[i + 1]?.focus();
          }}
          onKeyDown={(e) => onKeyDown(i, e)} onPaste={onPaste}
          className={cn("size-12 rounded-xl border text-center text-2xl font-medium text-ink sm:size-[60px] sm:text-3xl",
            "focus:border-brand-400 focus:outline-none focus:ring-4 focus:ring-brand-100",
            invalid ? "border-danger-600" : d ? "border-brand-300" : "border-line")} />
      ))}
    </fieldset>
  );
}

/** The big gradient tick with soft rays, used by "Welcome to PaySplit" and "Identity Approved". */
export function SuccessBurst() {
  return (
    <div className="relative mx-auto flex h-44 w-full items-center justify-center overflow-hidden" aria-hidden>
      <div className="absolute size-[380px] rounded-full opacity-70"
        style={{ background: "repeating-conic-gradient(from 0deg, #f2f4f7 0deg 10deg, #ffffff 10deg 24deg)", maskImage: "radial-gradient(circle, black 30%, transparent 70%)" }} />
      <div className="relative flex size-[120px] items-center justify-center rounded-full bg-gradient-to-b from-[#05070b] to-brand-500 shadow-xl">
        <Check className="size-14 text-white" strokeWidth={3.5} />
      </div>
    </div>
  );
}

/** Centered celebration card on a dimmed page (no landing page behind), e.g. "Identity Approved" inside the app. */
export function CelebrationModal({ open, title, message, children, size = "sm" }: {
  open: boolean; title: string; message: ReactNode; children: ReactNode; size?: "sm" | "md";
}) {
  const card = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    document.body.style.overflow = "hidden";
    requestAnimationFrame(() => card.current?.querySelector<HTMLElement>("button, a")?.focus());
    return () => { document.body.style.overflow = ""; };
  }, [open]);
  if (!open) return null;
  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-gray-900/60 p-4 backdrop-blur-[2px]">
      <div ref={card} role="dialog" aria-modal="true" aria-labelledby="celebrate-title"
        className={cn("w-full overflow-hidden rounded-[24px] bg-white text-center shadow-2xl", size === "sm" ? "max-w-[440px]" : "max-w-[800px]")}>
        <div className="px-6 pt-6"><SuccessBurst /></div>
        <h2 id="celebrate-title" className="px-6 text-2xl font-medium">{title}</h2>
        <div className="mx-auto mt-2 max-w-lg px-6 pb-6 text-gray-600">{message}</div>
        <div className="border-t border-line p-6">{children}</div>
      </div>
    </div>,
    document.body,
  );
}
