"use client";

import { useState, useSyncExternalStore } from "react";
import { apiRequest } from "@/lib/api";
import { getStoredUser } from "@/lib/auth";
import { useToast } from "@/context/ToastContext";

const subscribeToAuth = (callback: () => void) => { window.addEventListener("storage", callback); return () => window.removeEventListener("storage", callback); };
const adminSnapshot = () => getStoredUser()?.role?.toUpperCase() === "ADMIN";

export default function AdminDeleteButton({ label, path, onDeleted, disabled = false, confirmMessage }: { label: string; path: string; onDeleted: () => void | Promise<void>; disabled?: boolean; confirmMessage?: string }) {
  const toast = useToast();
  const isAdmin = useSyncExternalStore(subscribeToAuth, adminSnapshot, () => false);
  const [busy, setBusy] = useState(false);
  async function remove() {
    if (!window.confirm(confirmMessage ?? `Hapus ${label}? Data yang sudah digunakan tidak dapat dihapus.`)) return;
    setBusy(true);
    try {
      await apiRequest(path, { method: "DELETE" });
      toast.success({ message: `${label} berhasil dihapus.` });
      await onDeleted();
    } catch (err) { toast.error({ message: err instanceof Error ? err.message : `Gagal menghapus ${label}.` }); }
    finally { setBusy(false); }
  }
  if (!isAdmin) return null;
  return <button type="button" disabled={disabled || busy} title={`Hapus ${label}`} aria-label={`Hapus ${label}`} onClick={(event) => { event.stopPropagation(); void remove(); }} className="inline-flex h-9 w-9 items-center justify-center rounded-md border border-rose-200 bg-white text-rose-500 hover:border-rose-300 hover:bg-rose-50 hover:text-rose-700 disabled:opacity-50 dark:border-rose-500/30 dark:bg-slate-900 dark:text-rose-400 dark:hover:bg-rose-500/10"><svg className="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M4 7h16M10 11v6m4-6v6M5 7l1 13h12l1-13M9 7V4h6v3" /></svg></button>;
}
