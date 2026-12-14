import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { api, onSessionChange, refreshSession, setSession } from "../api/client";
import type { AuthResponse, RegisterRequest, User } from "../api/types";

interface AuthState {
  user: User | null;
  /** True until we've tried to restore the session from the refresh cookie. */
  booting: boolean;
  isAdmin: boolean;
  login: (email: string, password: string, opts?: { admin?: boolean; remember?: boolean }) => Promise<User>;
  /** Confirm the signed-in user's email with the 6-digit code. */
  verifyEmail: (code: string) => Promise<User>;
  register: (body: RegisterRequest) => Promise<User | null>;
  logout: () => Promise<void>;
  /** Re-read the user (e.g. after KYC). */
  refreshUser: () => Promise<void>;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null);
  const [booting, setBooting] = useState(true);
  const queryClient = useQueryClient();

  // Keep React state in step with the API client's session (refreshes happen there too).
  useEffect(() => onSessionChange((s) => setUser(s?.user ?? null)), []);

  // On load, try the refresh cookie so a page reload doesn't sign the user out.
  useEffect(() => {
    refreshSession().finally(() => setBooting(false));
  }, []);

  const login = useCallback(async (email: string, password: string, opts: { admin?: boolean; remember?: boolean } = {}) => {
    const session = await api<AuthResponse>(opts.admin ? "/api/auth/admin/login" : "/api/auth/login", {
      method: "POST", body: { email, password, rememberMe: !!opts.remember }, anonymous: true,
    });
    queryClient.clear();
    setSession(session);
    return session.user;
  }, [queryClient]);

  const register = useCallback(async (body: RegisterRequest) => {
    // The API returns 202 (no session) when email confirmation is required.
    const session = await api<AuthResponse | { message: string }>("/api/auth/register", { method: "POST", body, anonymous: true });
    if (session && "accessToken" in session) {
      queryClient.clear();
      setSession(session);
      return session.user;
    }
    return null;
  }, [queryClient]);

  const logout = useCallback(async () => {
    try {
      await api<void>("/api/auth/logout", { method: "POST", anonymous: true });
    } finally {
      setSession(null);
      queryClient.clear();
    }
  }, [queryClient]);

  const verifyEmail = useCallback(async (code: string) => {
    const me = await api<User>("/api/me/verify-email", { method: "POST", body: { code } });
    setUser(me);
    return me;
  }, []);

  const refreshUser = useCallback(async () => {
    const me = await api<User>("/api/me");
    setUser(me);
  }, []);

  const value = useMemo<AuthState>(() => ({
    user, booting, isAdmin: !!user?.roles.includes("Admin"), login, register, logout, verifyEmail, refreshUser,
  }), [user, booting, login, register, logout, verifyEmail, refreshUser]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error("useAuth must be used inside <AuthProvider>");
  return ctx;
}
