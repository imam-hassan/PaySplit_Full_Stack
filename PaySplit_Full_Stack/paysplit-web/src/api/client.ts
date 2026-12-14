import type { AuthResponse, Problem } from "./types";

/** In dev this is "" and Vite proxies /api to the backend. In production set VITE_API_URL. */
const BASE_URL = (import.meta.env.VITE_API_URL as string | undefined)?.replace(/\/$/, "") ?? "";

/** An error from the API, with the server's friendly message and a stable code to branch on. */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly fieldErrors: Record<string, string[]>;

  constructor(problem: Problem) {
    super(problem.title || "Something went wrong.");
    this.status = problem.status;
    this.code = problem.code ?? "error";
    this.fieldErrors = problem.errors ?? {};
  }

  /** First validation message, if the server sent field errors. */
  get firstFieldError(): string | undefined {
    const first = Object.values(this.fieldErrors)[0];
    return first?.[0];
  }
}

export function errorMessage(err: unknown): string {
  if (err instanceof ApiError) return err.firstFieldError ?? err.message;
  if (err instanceof Error && err.message) return err.message;
  return "Something went wrong. Please try again.";
}

// ---------- token handling ----------
// The access token lives in memory only (never localStorage). The refresh token is an httpOnly cookie.

let accessToken: string | null = null;
let refreshPromise: Promise<AuthResponse | null> | null = null;
type SessionListener = (session: AuthResponse | null) => void;
const listeners = new Set<SessionListener>();

export function setSession(session: AuthResponse | null) {
  accessToken = session?.accessToken ?? null;
  listeners.forEach((l) => l(session));
}

export function onSessionChange(listener: SessionListener): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Uses the refresh cookie to get a new access token. Concurrent callers share one request. */
export function refreshSession(): Promise<AuthResponse | null> {
  refreshPromise ??= (async () => {
    try {
      const res = await fetch(`${BASE_URL}/api/auth/refresh`, { method: "POST", credentials: "include" });
      if (!res.ok) {
        setSession(null);
        return null;
      }
      const session = (await res.json()) as AuthResponse;
      setSession(session);
      return session;
    } catch {
      return null;
    } finally {
      refreshPromise = null;
    }
  })();
  return refreshPromise;
}

// ---------- requests ----------

export interface RequestOptions {
  method?: "GET" | "POST" | "PUT" | "DELETE";
  body?: unknown;
  headers?: Record<string, string>;
  query?: Record<string, string | number | boolean | null | undefined>;
  /** Skip the bearer token (sign-in endpoints). */
  anonymous?: boolean;
  signal?: AbortSignal;
}

function buildUrl(path: string, query?: RequestOptions["query"]): string {
  const url = `${BASE_URL}${path}`;
  if (!query) return url;
  const params = new URLSearchParams();
  for (const [k, v] of Object.entries(query)) {
    if (v !== undefined && v !== null && v !== "") params.set(k, String(v));
  }
  const qs = params.toString();
  return qs ? `${url}?${qs}` : url;
}

async function send(path: string, opts: RequestOptions): Promise<Response> {
  const headers: Record<string, string> = { Accept: "application/json", ...opts.headers };
  if (opts.body !== undefined) headers["Content-Type"] = "application/json";
  if (!opts.anonymous && accessToken) headers.Authorization = `Bearer ${accessToken}`;

  return fetch(buildUrl(path, opts.query), {
    method: opts.method ?? "GET",
    headers,
    body: opts.body === undefined ? undefined : JSON.stringify(opts.body),
    credentials: "include",
    signal: opts.signal,
  });
}

async function toProblem(res: Response): Promise<Problem> {
  try {
    const body = await res.json();
    return { status: res.status, title: body.title ?? res.statusText, code: body.code, traceId: body.traceId, errors: body.errors };
  } catch {
    return {
      status: res.status,
      title: res.status === 0 || res.status >= 500 ? "We couldn't reach PaySplit. Please try again." : res.statusText,
    };
  }
}

/** Sends the request once; on 401 refreshes the session and tries one more time. */
async function sendWithRefresh(path: string, opts: RequestOptions): Promise<Response> {
  let res: Response;
  try {
    res = await send(path, opts);
  } catch {
    throw new ApiError({ status: 0, title: "You seem to be offline. Check your connection and try again.", code: "network" });
  }
  if (res.status === 401 && !opts.anonymous) {
    const session = await refreshSession();
    if (session) res = await send(path, opts);
  }
  return res;
}

export async function api<T>(path: string, opts: RequestOptions = {}): Promise<T> {
  const res = await sendWithRefresh(path, opts);
  if (!res.ok) throw new ApiError(await toProblem(res));
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** Downloads a file (PDF/CSV) using the same auth, and saves it with the server's file name. */
/** A signed-in file (e.g. the profile photo) as a Blob. */
export async function fetchBlob(path: string): Promise<Blob> {
  const res = await sendWithRefresh(path, { headers: { Accept: "image/*" } });
  if (!res.ok) throw new ApiError(await toProblem(res));
  return res.blob();
}

export async function download(path: string, fallbackName: string, query?: RequestOptions["query"]): Promise<void> {
  const res = await sendWithRefresh(path, { query, headers: { Accept: "*/*" } });
  if (!res.ok) throw new ApiError(await toProblem(res));
  const blob = await res.blob();
  const disposition = res.headers.get("content-disposition") ?? "";
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition);
  const name = match ? decodeURIComponent(match[1]) : fallbackName;

  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
