"use client";

import { useState, useSyncExternalStore } from "react";
import { createPortal } from "react-dom";
import { Modal, ConfirmModal } from "@/components/ui/modal";
import { apiGet, apiRequest } from "@/lib/api";
import { getStoredUser } from "@/lib/auth";
import { useToast } from "@/context/ToastContext";

const subscribeToAuth = (callback: () => void) => { window.addEventListener("storage", callback); return () => window.removeEventListener("storage", callback); };
const adminSnapshot = () => getStoredUser()?.role?.toUpperCase() === "ADMIN";
type Preview = { areas: string[]; groups: string[]; operator_history_count: number; active_operators: number; operator_history: { id: number; employee_no: string; name: string; is_active: boolean; scanned_at: string }[]; work_order_count: number; work_orders: { id: number; order_number: string; line: string; status_id: number }[]; other: string[] };
const previewKinds: Record<string, string> = { "production-lines": "line", "line-master": "area", groups: "group", "pic-cards": "operator", "shift-masters": "shift", users: "user", roles: "role" };

export default function AdminDeleteButton({ label, path, onDeleted, disabled = false, confirmMessage }: { label: string; path: string; onDeleted: () => void | Promise<void>; disabled?: boolean; confirmMessage?: string }) {
  const toast = useToast();
  const isAdmin = useSyncExternalStore(subscribeToAuth, adminSnapshot, () => false);
  const [busy, setBusy] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [previewError, setPreviewError] = useState("");
  const [selected, setSelected] = useState<number[]>([]);
  const [confirmOrders, setConfirmOrders] = useState(false);
  const [historyToDelete, setHistoryToDelete] = useState<number | null>(null);
  const parts = path.split("/").filter(Boolean);
  const kind = previewKinds[parts[parts.length - 2]];
  const previewPath = kind ? `/api/admin/delete-preview/${kind}/${parts[parts.length - 1]}` : "";
  async function refreshPreview() {
    setPreviewError("");
    try { setPreview(await apiGet<Preview>(previewPath)); }
    catch (err) { setPreviewError(err instanceof Error ? err.message : "Gagal memuat data terkait."); }
  }
  async function open() {
    setConfirmOpen(true); setSelected([]); setPreview(null); setPreviewError("");
    if (previewPath) { setBusy(true); await refreshPreview(); setBusy(false); }
  }
  async function remove() {
    if (busy) return;
    setBusy(true);
    try {
      await apiRequest(path, { method: "DELETE" });
      toast.success({ message: `${label} berhasil dihapus.` });
      setConfirmOpen(false); await onDeleted();
    } catch (err) { toast.error({ message: err instanceof Error ? err.message : `Gagal menghapus ${label}.` }); }
    finally { setBusy(false); }
  }
  async function removeSelectedOrders() {
    if (busy || !selected.length) return;
    setBusy(true); setConfirmOrders(false);
    let deleted = 0;
    try {
      for (const id of selected) { await apiRequest(`/api/production/work-orders/${id}`, { method: "DELETE" }); deleted++; }
      toast.success({ message: `${deleted} Work Order berhasil dihapus.` });
    } catch (err) { toast.error({ message: `${deleted} Work Order berhasil dihapus. ${err instanceof Error ? err.message : "Penghapusan berikutnya gagal."}` }); }
    finally { setSelected([]); await refreshPreview(); setBusy(false); }
  }
  async function removeHistory() {
    if (busy || historyToDelete === null) return;
    const id = historyToDelete; setHistoryToDelete(null); setBusy(true);
    try { await apiRequest(`${previewPath}/operator-history/${id}`, { method: "DELETE" }); toast.success({ message: "Riwayat operator berhasil dihapus." }); }
    catch (err) { toast.error({ message: err instanceof Error ? err.message : "Gagal menghapus riwayat operator." }); }
    finally { await refreshPreview(); setBusy(false); }
  }
  if (!isAdmin) return null;
  const hasRelated = !!preview && (preview.areas.length > 0 || preview.groups.length > (kind === "group" ? 1 : 0) || preview.work_order_count > 0 || preview.operator_history_count > 0);
  return <><button type="button" disabled={disabled || busy} title={`Hapus ${label}`} aria-label={`Hapus ${label}`} onClick={(event) => { event.stopPropagation(); void open(); }} className="inline-flex h-9 w-9 items-center justify-center rounded-md border border-rose-200 bg-white text-rose-500 hover:border-rose-300 hover:bg-rose-50 hover:text-rose-700 disabled:opacity-50 dark:border-rose-500/30 dark:bg-slate-900 dark:text-rose-400 dark:hover:bg-rose-500/10"><svg className="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M4 7h16M10 11v6m4-6v6M5 7l1 13h12l1-13M9 7V4h6v3" /></svg></button>
    {confirmOpen && createPortal(<div onClick={(event) => event.stopPropagation()}>
      {previewPath ? <Modal isOpen onClose={() => { if (!busy && !confirmOrders) setConfirmOpen(false); }} className="mx-4 max-w-[700px] p-6" showCloseButton={!busy}>
        <h2 className="pr-10 text-lg font-semibold text-gray-900 dark:text-white">Hapus {label}?</h2>
        <p className="mt-2 text-sm text-gray-500 dark:text-gray-400">Periksa data yang terhubung sebelum menghapus. Work Order yang tidak dipilih tidak akan dihapus.</p>
        {busy && !preview ? <p className="mt-5 text-sm text-gray-500">Memuat data terkait...</p> : null}
        {previewError && <p className="mt-5 text-sm text-red-600">{previewError}</p>}
        {preview && <div className="mt-5 max-h-[45vh] space-y-3 overflow-auto text-sm text-gray-700 dark:text-gray-200">
          {preview.areas.length > 0 && <p>Area: {preview.areas.join(", ")}</p>}
          {preview.groups.length > 0 && <p>Group: {preview.groups.join(", ")}</p>}
          {preview.operator_history_count > 0 && <p>Riwayat operator: {preview.operator_history_count} ({preview.active_operators} masih aktif)</p>}
          {preview.operator_history.map((item) => <div key={item.id} className="flex items-center justify-between gap-3 rounded-md border border-gray-200 p-2 dark:border-gray-700"><span>{item.employee_no} ? {item.name} ({item.is_active ? "Aktif" : "Sudah keluar"})</span><button type="button" disabled={busy || item.is_active} onClick={() => setHistoryToDelete(item.id)} className="text-xs font-semibold text-rose-600 disabled:opacity-40">Hapus riwayat</button></div>)}
          {preview.other.map((item) => <p key={item}>{item}</p>)}
          <p className="font-semibold">Work Order terkait: {preview.work_order_count}</p>
          {preview.work_order_count > preview.work_orders.length && <p>Menampilkan 200 Work Order terbaru; muat ulang setelah menghapus pilihan.</p>}
          {preview.work_orders.map((order) => <label key={order.id} className="flex items-center gap-3 rounded-md border border-gray-200 p-2 dark:border-gray-700"><input type="checkbox" disabled={busy} checked={selected.includes(order.id)} onChange={(event) => setSelected(event.target.checked ? [...selected, order.id] : selected.filter((id) => id !== order.id))} /><span>{order.order_number} — {order.line} (ID {order.id})</span></label>)}
          {hasRelated && <p className="text-amber-700 dark:text-amber-400">Data terkait lain tetap dipertahankan. Master masih tidak dapat dihapus selama memiliki referensi.</p>}
        </div>}
        <div className="mt-6 flex flex-wrap justify-end gap-2"><button type="button" disabled={busy} onClick={() => setConfirmOpen(false)} className="rounded-lg border px-4 py-2 text-sm dark:text-white">Batal</button>{selected.length > 0 && <button type="button" disabled={busy} onClick={() => setConfirmOrders(true)} className="rounded-lg bg-rose-600 px-4 py-2 text-sm font-semibold text-white">Hapus {selected.length} Work Order terpilih</button>}<button type="button" disabled={busy || !!previewError || !preview} onClick={() => void remove()} className="rounded-lg bg-rose-600 px-4 py-2 text-sm font-semibold text-white disabled:opacity-50">Hapus {label}</button></div>
      </Modal> : <ConfirmModal isOpen onClose={() => { if (!busy) setConfirmOpen(false); }} onConfirm={() => void remove()} title={`Hapus ${label}?`} message={confirmMessage ?? "Data yang sudah digunakan tidak dapat dihapus."} confirmText="Hapus" cancelText="Batal" isDestructive isLoading={busy} />}
      {historyToDelete !== null && <ConfirmModal isOpen onClose={() => setHistoryToDelete(null)} onConfirm={() => void removeHistory()} title="Hapus riwayat operator?" message="Riwayat masuk dan keluar yang dipilih akan dihapus permanen. Operator dan Work Order lain tetap disimpan." confirmText="Hapus riwayat" cancelText="Batal" isDestructive />}
      {confirmOrders && <ConfirmModal isOpen onClose={() => setConfirmOrders(false)} onConfirm={() => void removeSelectedOrders()} title={`Hapus ${selected.length} Work Order?`} message="Work Order terpilih beserta seluruh riwayat produksi, operator, remaining, scan dan detail Lot akan dihapus permanen. Pastikan semuanya data testing." confirmText="Ya, hapus" cancelText="Batal" isDestructive />}
    </div>, document.body)}
  </>;
}
