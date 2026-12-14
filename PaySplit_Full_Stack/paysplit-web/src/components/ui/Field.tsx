import { forwardRef, useId, useState, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes } from "react";
import { Eye, EyeOff } from "lucide-react";
import { cn, koboToInput, toKobo } from "../../lib/format";

const control =
  "w-full h-12 rounded-xl border border-line bg-white px-4 text-[15px] text-ink placeholder:text-gray-400 " +
  "focus:border-brand-400 focus:ring-4 focus:ring-brand-100 focus:outline-none disabled:bg-gray-50 disabled:text-muted " +
  "aria-[invalid=true]:border-danger-600 aria-[invalid=true]:ring-red-100";

interface FieldProps {
  label?: ReactNode;
  hint?: ReactNode;
  error?: string | null;
  required?: boolean;
  className?: string;
  children: (id: string, describedBy: string | undefined) => ReactNode;
}

/** Label + control + hint/error, wired up for screen readers. */
export function Field({ label, hint, error, required, className, children }: FieldProps) {
  const id = useId();
  const msgId = `${id}-msg`;
  return (
    <div className={cn("flex flex-col gap-1.5", className)}>
      {label && (
        <label htmlFor={id} className="text-sm font-medium text-gray-700">
          {label} {required && <span className="text-danger-600" aria-hidden>*</span>}
        </label>
      )}
      {children(id, error || hint ? msgId : undefined)}
      {error ? (
        <p id={msgId} role="alert" className="text-sm text-danger-600">{error}</p>
      ) : hint ? (
        <p id={msgId} className="text-sm text-muted">{hint}</p>
      ) : null}
    </div>
  );
}

type InputProps = InputHTMLAttributes<HTMLInputElement> & { label?: ReactNode; hint?: ReactNode; error?: string | null; wrapperClassName?: string };

export const Input = forwardRef<HTMLInputElement, InputProps>(function Input(
  { label, hint, error, required, wrapperClassName, className, type, ...rest }, ref,
) {
  const [show, setShow] = useState(false);
  const isPassword = type === "password";
  return (
    <Field label={label} hint={hint} error={error} required={required} className={wrapperClassName}>
      {(id, describedBy) => (
        <div className="relative">
          <input
            ref={ref}
            id={id}
            type={isPassword && show ? "text" : type}
            required={required}
            aria-invalid={!!error || undefined}
            aria-describedby={describedBy}
            className={cn(control, isPassword && "pr-12", className)}
            {...rest}
          />
          {isPassword && (
            <button
              type="button"
              onClick={() => setShow((s) => !s)}
              aria-label={show ? "Hide password" : "Show password"}
              className="absolute right-3 top-1/2 -translate-y-1/2 rounded p-1 text-muted hover:text-ink"
            >
              {show ? <EyeOff className="size-5" /> : <Eye className="size-5" />}
            </button>
          )}
        </div>
      )}
    </Field>
  );
});

type SelectProps = SelectHTMLAttributes<HTMLSelectElement> & { label?: ReactNode; hint?: ReactNode; error?: string | null; wrapperClassName?: string };

export const Select = forwardRef<HTMLSelectElement, SelectProps>(function Select(
  { label, hint, error, required, wrapperClassName, className, children, ...rest }, ref,
) {
  return (
    <Field label={label} hint={hint} error={error} required={required} className={wrapperClassName}>
      {(id, describedBy) => (
        <select
          ref={ref}
          id={id}
          required={required}
          aria-invalid={!!error || undefined}
          aria-describedby={describedBy}
          className={cn(control, "appearance-none bg-[url('data:image/svg+xml;utf8,<svg xmlns=%22http://www.w3.org/2000/svg%22 width=%2220%22 height=%2220%22 fill=%22none%22 stroke=%22%23667085%22 stroke-width=%222%22><path d=%22m5 8 5 5 5-5%22/></svg>')] bg-[length:20px] bg-[right_14px_center] bg-no-repeat pr-10", className)}
          {...rest}
        >
          {children}
        </select>
      )}
    </Field>
  );
});

interface MoneyInputProps {
  label?: ReactNode;
  hint?: ReactNode;
  error?: string | null;
  required?: boolean;
  placeholder?: string;
  /** Value in kobo, or null when empty. */
  value: number | null;
  onChange: (kobo: number | null) => void;
  disabled?: boolean;
  wrapperClassName?: string;
  autoFocus?: boolean;
}

/** Naira input that hands back kobo. Formats with commas when the field loses focus. */
export function MoneyInput({ label, hint, error, required, placeholder, value, onChange, disabled, wrapperClassName, autoFocus }: MoneyInputProps) {
  const [text, setText] = useState(() => koboToInput(value));
  const [focused, setFocused] = useState(false);
  const shown = focused ? text : koboToInput(value);
  return (
    <Field label={label} hint={hint} error={error} required={required} className={wrapperClassName}>
      {(id, describedBy) => (
        <div className="relative">
          <span className="pointer-events-none absolute left-4 top-1/2 -translate-y-1/2 text-muted">₦</span>
          <input
            id={id}
            inputMode="decimal"
            autoComplete="off"
            autoFocus={autoFocus}
            disabled={disabled}
            required={required}
            placeholder={placeholder}
            aria-invalid={!!error || undefined}
            aria-describedby={describedBy}
            className={cn(control, "pl-9")}
            value={shown}
            onFocus={() => { setFocused(true); setText(value === null ? "" : (value / 100).toString()); }}
            onBlur={() => setFocused(false)}
            onChange={(e) => {
              const next = e.target.value.replace(/[^\d.,]/g, "");
              setText(next);
              onChange(next.trim() === "" ? null : toKobo(next));
            }}
          />
        </div>
      )}
    </Field>
  );
}

export function Checkbox({ label, ...rest }: InputHTMLAttributes<HTMLInputElement> & { label: ReactNode }) {
  const id = useId();
  return (
    <div className="flex items-start gap-2.5">
      <input id={id} type="checkbox" className="mt-0.5 size-4 shrink-0 rounded border-line accent-brand-500" {...rest} />
      <label htmlFor={id} className="text-sm text-gray-700">{label}</label>
    </div>
  );
}
