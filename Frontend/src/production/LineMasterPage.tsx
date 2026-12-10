"use client";

import { FormEvent, useCallback, useEffect, useState } from "react";
import { apiGet, apiPost, apiPut } from "@/lib/api";
import { useToast } from "@/context/ToastContext";
import UpdateActionButton from "./UpdateActionButton";
import AdminDeleteButton from "./AdminDeleteButton";
import type { ProductionLine } from "./types";

export default function LineMasterPage() {
  const toast = useToast();
  const [items, setItems] = useState<ProductionLine[]>([]);
  const [name, setName] = useState("");
  const [editing, setEditing] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [modalOpen, setModalOpen] = useState(false);
  const load = useCallback(async () => {
    try { setItems(await apiGet<ProductionLine[]>("/api/production/production-lines")); }
    catch (err) { toast.error({ message: err instanceof Error ? err.message : "Gagal memuat Line." }); }
  }, [toast]);
  useEffect(() => {
    let active = true;
    apiGet<ProductionLine[]>("/api/production/production-lines")
      .then((lines) => { if (active) setItems(lines); })
      .catch((err: unknown) => { if (active) toast.error({ message: err instanceof Error ? err.message : "Gagal memuat Line." }); });
    return () => { active = false; };
  }, [toast]);
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!name.trim()) { toast.error({ message: "Nama Line wajib diisi." }); return; }
    setBusy(true);
    try {
      if (editing === null) await apiPost("/api/production/production-lines", { name: name.trim() });
      else await apiPut(`/api/production/production-lines/${editing}`, { name: name.trim() });
      toast.success({ message: editing === null ? "Line berhasil ditambahkan." : "Line berhasil diperbarui." });
      setName(""); setEditing(null); setModalOpen(false); await load();
    } catch (err) { toast.error({ message: err instanceof Error ? err.message : "Gagal menyimpan Line." }); }
    finally { setBusy(false); }
  }
  return <div className="space-y-6">
    <div><p className="text-xs font-bold uppercase tracking-[0.2em] text-[#0799c9]">Master Data</p><h1 className="mt-2 text-2xl font-black text-slate-900 dark:text-white">Line Master</h1><p className="mt-1 text-sm text-slate-500 dark:text-slate-300">Kelola Line produksi, lalu hubungkan Area melalui Area Master.</p></div>
    <div className="flex justify-end">
      <button type="button" onClick={() => { setEditing(null); setName(""); setModalOpen(true); }} className="h-11 rounded-md bg-[#0799c9] px-5 text-sm font-bold text-white hover:bg-[#087ea4]">+ Add Line</button>
    </div>
    {modalOpen && <dialog ref={(dialog) => { if (dialog && !dialog.open) dialog.showModal(); }} aria-labelledby="line-modal-title" onCancel={(event) => { if (busy) event.preventDefault(); else { setModalOpen(false); setEditing(null); setName(""); } }} className="m-auto w-[calc(100%-2rem)] max-w-lg overflow-hidden rounded-lg border border-[#0799c9] bg-white p-0 shadow-xl backdrop:bg-slate-950/50 dark:bg-slate-900">
      <form onSubmit={(event) => void save(event)}>
        <div className="flex items-center justify-between bg-[#0799c9] px-5 py-3 text-white">
          <h2 id="line-modal-title" className="text-sm font-black">{editing === null ? "Tambah Line" : "Update Line"}</h2>
          <button type="button" aria-label="Tutup" disabled={busy} onClick={() => { setModalOpen(false); setEditing(null); setName(""); }} className="flex h-8 w-8 items-center justify-center rounded-md font-bold text-white/80 hover:bg-white/15 hover:text-white disabled:opacity-50">X</button>
        </div>
        <div className="p-5">
          <label className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Nama Line<input autoFocus required maxLength={50} value={name} disabled={busy} onChange={(event) => setName(event.target.value)} placeholder="Contoh: LINE 1" className="mt-2 h-11 w-full rounded-md border border-slate-200 bg-white px-3 text-sm text-slate-800 dark:border-slate-600 dark:bg-slate-950 dark:text-white" /></label>
        </div>
        <div className="flex justify-end gap-3 border-t border-slate-100 px-5 py-4 dark:border-slate-800">
          <button type="button" disabled={busy} onClick={() => { setModalOpen(false); setEditing(null); setName(""); }} className="h-10 rounded-md border border-slate-200 px-4 text-sm font-bold text-slate-700 dark:border-slate-700 dark:text-slate-200">Cancel</button>
          <button disabled={busy} type="submit" className="h-10 rounded-md bg-[#0799c9] px-5 text-sm font-bold text-white hover:bg-[#087ea4] disabled:opacity-60">{editing === null ? "Add Line" : "Save"}</button>
        </div>
      </form>
    </dialog>}
    <section className="overflow-hidden rounded-lg border border-slate-200 bg-white shadow-sm dark:border-slate-800 dark:bg-slate-900">
      <h2 className="border-b border-slate-100 px-5 py-4 font-bold text-slate-900 dark:border-slate-800 dark:text-white">Line List</h2>
      <table className="production-table w-full text-left text-sm"><thead className="bg-[#0799c9] text-xs uppercase text-white"><tr><th className="px-5 py-3">Line</th><th className="px-5 py-3 text-right">Action</th></tr></thead><tbody>{items.map((line) => <tr key={line.id} className="border-b border-slate-200 dark:border-slate-700"><td className="px-5 py-4 font-semibold text-slate-900 dark:text-white">{line.name}</td><td className="px-5 py-4 text-right"><UpdateActionButton label={`Update ${line.name}`} onClick={() => { setEditing(line.id); setName(line.name); setModalOpen(true); }} /><AdminDeleteButton label={`Line ${line.name}`} path={`/api/production/production-lines/${line.id}`} onDeleted={load} disabled={busy} /></td></tr>)}</tbody></table>
      {items.length === 0 && <p className="px-5 py-6 text-sm text-slate-400">Belum ada Line.</p>}
    </section>
  </div>;
}
