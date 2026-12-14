import { useEffect, useState } from "react";
import { fetchBlob } from "../../api/client";
import type { User } from "../../api/types";
import { cn } from "../../lib/format";

/** One photo download per version, shared by every avatar on the page. */
const cache = new Map<string, Promise<string>>();

/** A photo as an object URL, or null while loading / when there's no photo. Default: the signed-in user's own. */
export function useAvatarUrl(version: number | null | undefined, path = "/api/me/avatar"): string | null {
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    if (!version) { setUrl(null); return; }
    let alive = true;
    const key = `${path}?v=${version}`;
    let p = cache.get(key);
    if (!p) {
      p = fetchBlob(key).then((b) => URL.createObjectURL(b));
      cache.set(key, p);
      p.catch(() => cache.delete(key));
    }
    p.then((u) => { if (alive) setUrl(u); }).catch(() => { if (alive) setUrl(null); });
    return () => { alive = false; };
  }, [version, path]);
  return url;
}

/** Photo if there is one, otherwise initials. */
export function Avatar({ user, className, path }: { user: Pick<User, "firstName" | "lastName" | "avatarVersion">; className?: string; path?: string }) {
  const url = useAvatarUrl(user.avatarVersion, path);
  const initials = `${user.firstName[0] ?? ""}${user.lastName[0] ?? ""}`.toUpperCase();
  return url
    ? <img src={url} alt="" className={cn("shrink-0 rounded-full object-cover", className)} />
    : <span className={cn("flex shrink-0 items-center justify-center rounded-full bg-brand-100 font-semibold text-brand-700", className)} aria-hidden>{initials}</span>;
}
