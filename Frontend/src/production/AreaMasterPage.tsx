"use client";

import PaginatedTable from "./PaginatedTable";

import UpdateActionButton from "./UpdateActionButton";
import AdminDeleteButton from "./AdminDeleteButton";

import { FormEvent, useCallback, useEffect, useState } from "react";
import { useToast } from "@/context/ToastContext";
import { apiGet, apiPost, apiPut } from "@/lib/api";
import type { AreaMaster, ProductionLine } from "./types";

const inputClass =
  "h-11 w-full rounded-md border border-slate-200 bg-white px-3 text-sm text-slate-800 placeholder:text-slate-500 outline-none focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 disabled:cursor-not-allowed disabled:opacity-60 dark:border-slate-600 dark:bg-slate-950 dark:text-slate-50 dark:placeholder:text-slate-300";

const emptyForm = {
  parent_line_id: "",
  line_no: "",
  line_name: "",
  description: "",
  is_active: true,
};

type AreaForm = typeof emptyForm;

function toForm(item: AreaMaster): AreaForm {
  return {
    parent_line_id: item.parent_line_id?.toString() ?? "",
    line_no: item.line_no,
    line_name: item.line_name,
    description: item.description ?? "",
    is_active: item.is_active,
  };
}

export default function AreaMasterPage() {
  const toast = useToast();
  const [lines, setLines] = useState<ProductionLine[]>([]);
  const [items, setItems] = useState<AreaMaster[]>([]);
  const [lineFilter, setLineFilter] = useState("");
  const [form, setForm] = useState<AreaForm>(emptyForm);
  const [editing, setEditing] = useState<AreaMaster | null>(null);
  const [editForm, setEditForm] = useState<AreaForm>(emptyForm);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      const [firstPage, productionLines] = await Promise.all([
        apiGet<AreaMaster[]>("/api/production/line-master?page=1&pageSize=100"),
        apiGet<ProductionLine[]>("/api/production/production-lines"),
      ]);
      const areas = [...firstPage];
      let page = 2;
      let lastPage = firstPage;
      while (lastPage.length === 100) {
        lastPage = await apiGet<AreaMaster[]>(`/api/production/line-master?page=${page}&pageSize=100`);
        areas.push(...lastPage);
        page += 1;
      }
      setItems(areas);
      setLines(productionLines);
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to load area master." });
    }
  }, [toast]);

  useEffect(() => {
    void load();
  }, [load]);

  function updateForm<K extends keyof AreaForm>(key: K, value: AreaForm[K]) {
    setForm((current) => ({ ...current, [key]: value }));
  }

  function updateEditForm<K extends keyof AreaForm>(key: K, value: AreaForm[K]) {
    setEditForm((current) => ({ ...current, [key]: value }));
  }

  async function createArea(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (!form.line_no.trim() || !form.line_name.trim()) {
      toast.error({ message: "Area No dan Area Name wajib diisi." });
      return;
    }

    setBusy(true);
    try {
      await apiPost<AreaMaster>("/api/production/line-master", {
        parent_line_id: form.parent_line_id ? Number(form.parent_line_id) : null,
        line_no: form.line_no.trim(),
        line_name: form.line_name.trim(),
        description: form.description.trim() || null,
        is_active: form.is_active,
      });
      setForm(emptyForm);
      toast.success({ message: "Area master berhasil ditambahkan." });
      await load();
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to create area master." });
    } finally {
      setBusy(false);
    }
  }

  async function updateArea(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!editing) return;

    if (!editForm.line_no.trim() || !editForm.line_name.trim()) {
      toast.error({ message: "Area No dan Area Name wajib diisi." });
      return;
    }

    setBusy(true);
    try {
      await apiPut<AreaMaster>(`/api/production/line-master/${editing.id}`, {
        parent_line_id: editForm.parent_line_id ? Number(editForm.parent_line_id) : null,
        line_no: editForm.line_no.trim(),
        line_name: editForm.line_name.trim(),
        description: editForm.description.trim() || null,
        is_active: editForm.is_active,
      });
      setEditing(null);
      setEditForm(emptyForm);
      toast.success({ message: "Area master berhasil diupdate." });
      await load();
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to update area master." });
    } finally {
      setBusy(false);
    }
  }

  function openEdit(item: AreaMaster) {
    setEditing(item);
    setEditForm(toForm(item));
  }

  const filteredItems = items.filter((item) => !lineFilter || (lineFilter === "unassigned" ? item.parent_line_id == null : String(item.parent_line_id) === lineFilter));

  return (
    <div className="space-y-6">
      {editing ? (
        <div className="fixed inset-0 z-[100000] flex items-center justify-center bg-slate-950/50 p-4">
          <form className="w-full max-w-3xl overflow-hidden rounded-lg border border-[#0799c9] bg-white shadow-xl dark:bg-slate-900" onSubmit={(event) => void updateArea(event)}>
            <div className="flex items-center justify-between bg-[#0799c9] px-5 py-3 text-white">
              <div>
                <h2 className="text-sm font-black text-white">Update Area Master</h2>
                <p className="mt-0.5 text-xs font-semibold text-cyan-50">{editing.line_no}</p>
              </div>
              <button
                aria-label="Close update area modal"
                className="flex h-8 w-8 items-center justify-center rounded-md text-sm font-black text-white/80 hover:bg-white/15 hover:text-white"
                disabled={busy}
                onClick={() => setEditing(null)}
                type="button"
              >
                X
              </button>
            </div>

            <div className="grid gap-4 p-5 md:grid-cols-2">
              <label className="block">
                <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Line</span>
                <select className={`${inputClass} mt-2`} disabled={busy} value={editForm.parent_line_id} onChange={(event) => updateEditForm("parent_line_id", event.target.value)}>
                  <option value="">Line belum diisi</option>
                  {lines.map((line) => <option key={line.id} value={line.id}>{line.name}</option>)}
                </select>
              </label>
              <label className="block">
                <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Area No</span>
                <input className={`${inputClass} mt-2 font-mono uppercase`} disabled={busy} onChange={(event) => updateEditForm("line_no", event.target.value)} value={editForm.line_no} />
              </label>
              <label className="block">
                <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Area Name</span>
                <input className={`${inputClass} mt-2`} disabled={busy} onChange={(event) => updateEditForm("line_name", event.target.value)} value={editForm.line_name} />
              </label>
              <label className="block md:col-span-2">
                <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Description</span>
                <input className={`${inputClass} mt-2`} disabled={busy} onChange={(event) => updateEditForm("description", event.target.value)} value={editForm.description} />
              </label>
              <label className="flex items-center gap-2 rounded-md bg-slate-50 px-3 py-3 text-sm font-bold text-slate-700 dark:bg-slate-800 dark:text-slate-200 md:col-span-2">
                <input className="h-4 w-4 rounded border-slate-300 text-[#0799c9]" checked={editForm.is_active} disabled={busy} onChange={(event) => updateEditForm("is_active", event.target.checked)} type="checkbox" />
                Active
              </label>
            </div>

            <div className="flex justify-end gap-3 border-t border-slate-100 px-5 py-4 dark:border-slate-800">
              <button className="h-10 rounded-md border border-slate-200 px-4 text-sm font-bold text-slate-700 hover:border-[#0799c9] hover:text-[#0799c9] dark:border-slate-700 dark:text-slate-200" disabled={busy} onClick={() => setEditing(null)} type="button">
                Cancel
              </button>
              <button className="h-10 rounded-md bg-[#0799c9] px-5 text-sm font-bold text-white hover:bg-[#087ea4] disabled:bg-[#0f5f78]" disabled={busy} type="submit">
                Update
              </button>
            </div>
          </form>
        </div>
      ) : null}

      <div>
        <p className="text-xs font-bold uppercase tracking-[0.2em] text-[#0799c9]">Master Data</p>
        <h1 className="mt-2 text-2xl font-black text-slate-900 dark:text-white">Area Master</h1>
        <p className="mt-1 text-sm text-slate-500 dark:text-slate-300">Hierarki produksi: Line → Area → Grup. Pilih Line pada setiap Area; data lama tetap dapat digunakan saat Line belum diisi.</p>
      </div>

      <section className="rounded-lg border border-slate-200 bg-white p-5 shadow-sm dark:border-slate-800 dark:bg-slate-900">
        <div>
          <h2 className="font-bold text-slate-900 dark:text-white">Tambah Area</h2>
          <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">Area No dan nama Area boleh sama pada Line berbeda, tetapi harus unik dalam Line yang sama.</p>
        </div>
        <form className="mt-4 grid gap-4 lg:grid-cols-5" onSubmit={(event) => void createArea(event)}>
              <label className="block">
                <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Line</span>
                <select className={`${inputClass} mt-2`} disabled={busy} value={form.parent_line_id} onChange={(event) => updateForm("parent_line_id", event.target.value)}>
                  <option value="">Line belum diisi</option>
                  {lines.map((line) => <option key={line.id} value={line.id}>{line.name}</option>)}
                </select>
              </label>
          <label className="block">
            <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Area No</span>
            <input
              autoComplete="off"
              className={`${inputClass} mt-2 font-mono uppercase`}
              disabled={busy}
              onChange={(event) => updateForm("line_no", event.target.value)}
              placeholder="AREA-01"
              value={form.line_no}
            />
          </label>
          <label className="block">
            <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Area Name</span>
            <input
              autoComplete="off"
              className={`${inputClass} mt-2`}
              disabled={busy}
              onChange={(event) => updateForm("line_name", event.target.value)}
              placeholder="Area 01"
              value={form.line_name}
            />
          </label>
          <label className="block">
            <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Description</span>
            <input
              autoComplete="off"
              className={`${inputClass} mt-2`}
              disabled={busy}
              onChange={(event) => updateForm("description", event.target.value)}
              placeholder="Optional"
              value={form.description}
            />
          </label>
          <div className="flex items-end">
            <button className="h-11 w-full rounded-md bg-[#0799c9] px-5 text-sm font-bold text-white transition hover:bg-[#087ea4] disabled:bg-[#0f5f78] disabled:text-cyan-50 disabled:opacity-100 lg:w-auto" disabled={busy} type="submit">
              Add Area
            </button>
          </div>
        </form>
      </section>

      <section className="overflow-hidden rounded-lg border border-slate-200 bg-white shadow-sm dark:border-slate-800 dark:bg-slate-900">
        <div className="border-b border-slate-100 px-5 py-4 dark:border-slate-800">
          <h2 className="font-bold text-slate-900 dark:text-white">Area List</h2>
          <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">Data master area yang dapat dipakai oleh modul produksi.</p>
        </div>
        <div className="overflow-x-auto p-5">
          <label className="mb-4 block w-full max-w-xs text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">
            Filter Line
            <select className={`${inputClass} mt-2`} value={lineFilter} onChange={(event) => setLineFilter(event.target.value)}>
              <option value="">Semua Line</option>
              <option value="unassigned">Line belum diisi</option>
              {lines.map((line) => <option key={line.id} value={line.id}>{line.name}</option>)}
            </select>
          </label>
          <PaginatedTable><table className="production-table w-full min-w-[860px] border-separate border-spacing-0 text-left">
            <thead className="text-[11px] uppercase tracking-wider text-white">
              <tr>
                <th className="rounded-l-lg bg-[#0799c9] px-5 py-3">Area No</th>
                <th className="bg-[#0799c9] px-4 py-3">Line</th>
                <th className="bg-[#0799c9] px-4 py-3">Area Name</th>
                <th className="bg-[#0799c9] px-4 py-3">Description</th>
                <th className="bg-[#0799c9] px-4 py-3">Status</th>
                <th className="rounded-r-lg bg-[#0799c9] px-5 py-3 text-right">Action</th>
              </tr>
            </thead>
            <tbody className="[&_td]:border-b [&_td]:border-slate-200 dark:[&_td]:border-slate-700">
              {filteredItems.map((item) => (
                <tr className="hover:bg-slate-50 dark:hover:bg-slate-800/50" key={item.id}>
                  <td className="px-5 py-4 font-mono text-xs font-bold text-slate-700 dark:text-slate-200">{item.line_no}</td>
                  <td className="px-4 py-4 text-sm text-slate-700 dark:text-slate-200">{item.parent_line_name || "Line belum diisi"}</td>
                  <td className="px-4 py-4 text-sm font-black text-slate-900 dark:text-white">{item.line_name}</td>
                  <td className="px-4 py-4 text-xs font-semibold text-slate-500 dark:text-slate-300">{item.description || "-"}</td>
                  <td className="px-4 py-4">
                    <span className={`rounded-full px-2.5 py-1 text-xs font-bold ${item.is_active ? "bg-emerald-50 text-emerald-700 dark:bg-emerald-500/10 dark:text-emerald-300" : "bg-slate-100 text-slate-500 dark:bg-slate-800 dark:text-slate-300"}`}>
                      {item.is_active ? "ACTIVE" : "INACTIVE"}
                    </span>
                  </td>
                  <td className="px-5 py-4 text-right">
                    <UpdateActionButton label="Update area" onClick={() => openEdit(item)} /><AdminDeleteButton label={`Area ${item.line_name}`} path={`/api/production/line-master/${item.id}`} onDeleted={load} disabled={busy} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table></PaginatedTable>
          {!filteredItems.length ? <p className="px-5 py-12 text-center text-sm text-slate-400 dark:text-slate-200">{items.length ? "Tidak ada area untuk Line yang dipilih." : "No area master data."}</p> : null}
        </div>
      </section>
    </div>
  );
}
