"use client";

import PaginatedTable from "./PaginatedTable";

import { useEffect, useState } from "react";
import { apiGet, getApiBaseUrl } from "@/lib/api";
import { getStoredToken } from "@/lib/auth";
import { ExcelIcon } from "@/icons";
import type { ProductionWorkOrderStatus } from "./types";
import { formatDateTime, ProductionDateFilter, StatusBadge, useDebouncedValue, type ProductionDateFilterMode, type ProductionDateRange } from "./ui";

type RemainingRecord = {
  id: number; order_number: string; lot_no: string | null; project_no: string | null;
  reason: string; created_at: string; username: string | null; current_status: ProductionWorkOrderStatus;
};
const fieldClass = "h-11 w-full rounded-lg border border-slate-300 bg-white px-3 text-sm text-slate-800 dark:border-slate-700 dark:bg-slate-950 dark:text-white";

function buildQuery(startDate: string, endDate: string, search: string, status: string) {
  const params = new URLSearchParams();
  if (startDate) params.set("startDate", startDate);
  if (endDate) params.set("endDate", endDate);
  if (search.trim()) params.set("search", search.trim());
  if (status) params.set("status", status);
  return params.toString();
}

export default function RemainingHistoryPage() {
  const [items, setItems] = useState<RemainingRecord[]>([]);
  const [dateMode, setDateMode] = useState<ProductionDateFilterMode>("date");
  const [date, setDate] = useState("");
  const [range, setRange] = useState<ProductionDateRange>({ startDate: "", endDate: "" });
  const [dateResetKey, setDateResetKey] = useState(0);
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("");
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(true);
  const [exporting, setExporting] = useState(false);
  const debouncedSearch = useDebouncedValue(search);
  const startDate = dateMode === "date" ? date : range.startDate;
  const endDate = dateMode === "date" ? date : range.endDate;

  function clearDate() {
    setDate("");
    setRange({ startDate: "", endDate: "" });
    setDateResetKey((key) => key + 1);
  }

  useEffect(() => {
    let active = true;
    if (startDate && endDate && startDate > endDate) return () => { active = false; };
    const params = buildQuery(startDate, endDate, debouncedSearch, status);
    Promise.resolve().then(() => {
      if (!active) return null;
      setLoading(true); setError("");
      return apiGet<RemainingRecord[]>(`/api/production/remaining-history?${params}`);
    }).then((data) => {
      if (active && data) setItems(data);
    }).catch((err) => {
      if (active) setError(err instanceof Error ? err.message : "Failed to load remaining history.");
    }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [startDate, endDate, debouncedSearch, status]);

  async function exportHistory() {
    setExporting(true);
    setError("");
    try {
      const headers = new Headers();
      const token = getStoredToken();
      if (token) headers.set("Authorization", `Bearer ${token}`);
      const response = await fetch(`${getApiBaseUrl()}/api/production/remaining-history/export?${buildQuery(startDate, endDate, debouncedSearch, status)}`, { headers });
      if (!response.ok) throw new Error(`Export failed (${response.status}).`);
      const blob = await response.blob();
      const url = URL.createObjectURL(blob);
      try {
        const link = document.createElement("a");
        link.href = url;
        link.download = `Remaining-History-${new Date().toISOString().slice(0, 10)}.xlsx`;
        document.body.appendChild(link);
        link.click();
        link.remove();
      } finally { URL.revokeObjectURL(url); }
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to export remaining history.");
    } finally { setExporting(false); }
  }

  return (
    <div className="space-y-6">
      <div><p className="text-xs font-bold uppercase tracking-[0.2em] text-[#0799c9]">Traceability</p><h1 className="mt-2 text-2xl font-black text-slate-900 dark:text-white">Remaining History</h1></div>
      <section className="rounded-lg border border-slate-200 bg-white shadow-sm dark:border-slate-800 dark:bg-slate-900">
        <div className="border-b border-slate-100 p-5 dark:border-slate-800 sm:p-6">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <div><h2 className="font-bold text-slate-900 dark:text-white">Remaining Records</h2><p className="mt-1 text-xs text-slate-400">Filter by remaining date, work order, or current status.</p></div>
            <button className="inline-flex h-10 items-center justify-center gap-2 rounded-lg bg-[#107C41] px-4 text-sm font-bold text-white hover:bg-[#0b6535] disabled:cursor-not-allowed disabled:opacity-50" type="button" disabled={loading || exporting || search !== debouncedSearch || Boolean(startDate && endDate && startDate > endDate)} onClick={() => void exportHistory()}><ExcelIcon className="size-5" />{exporting ? "Exporting..." : "Export Excel"}</button>
          </div>
          <div className="mt-5 grid items-end gap-4 sm:grid-cols-2 xl:grid-cols-[minmax(260px,1fr)_minmax(240px,1fr)_minmax(180px,0.65fr)_auto]">
            <div><span className="mb-2 block text-xs font-bold text-slate-600 dark:text-slate-300">Date / Date Range</span><ProductionDateFilter date={date} mode={dateMode} onClear={clearDate} onDateChange={setDate} onModeChange={setDateMode} onRangeChange={setRange} range={range} resetKey={dateResetKey} fullWidth showClear={false} /></div>
            <label className="block text-xs font-bold text-slate-600 dark:text-slate-300">Work Order / Lot / Project<input className={`${fieldClass} mt-2`} value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search order, lot, or project" /></label>
            <label className="block text-xs font-bold text-slate-600 dark:text-slate-300">Current Status<select className={`${fieldClass} mt-2`} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All Status</option><option value="WAITING">Waiting</option><option value="IN_PROGRESS">In Progress</option><option value="REMAINING">Remaining</option><option value="FINISH">Finish</option></select></label>
            <button className="h-11 rounded-lg border border-slate-300 px-4 text-sm font-semibold text-slate-600 transition hover:bg-slate-50 dark:border-slate-700 dark:text-slate-300 dark:hover:bg-slate-800" type="button" onClick={() => { clearDate(); setDateMode("date"); setSearch(""); setStatus(""); }}>Clear filters</button>
          </div>
        </div>
        {startDate && endDate && startDate > endDate ? <p className="p-5 text-sm text-rose-600" role="alert">Start Date must be on or before End Date.</p> : error ? <p className="p-5 text-sm text-rose-600" role="alert">{error}</p> : loading ? <p className="p-5 text-sm text-slate-400">Loading history...</p> : (
          <div className="overflow-x-auto p-5"><PaginatedTable><table className="production-table w-full min-w-[850px] text-left text-sm"><thead className="bg-[#0799c9] text-xs uppercase text-white"><tr>{["Order No", "Lot No", "Project No", "Reason", "Remaining At", "User", "Current Status"].map((heading) => <th className="px-4 py-3" key={heading}>{heading}</th>)}</tr></thead><tbody className="[&_td]:border-b [&_td]:border-slate-200 dark:[&_td]:border-slate-700">{items.map((item) => <tr key={item.id} className="text-slate-700 dark:text-slate-200"><td className="px-4 py-3 font-semibold">{item.order_number}</td><td className="px-4 py-3">{item.lot_no || "-"}</td><td className="px-4 py-3">{item.project_no || "-"}</td><td className="whitespace-pre-wrap px-4 py-3">{item.reason}</td><td className="px-4 py-3">{formatDateTime(item.created_at)}</td><td className="px-4 py-3">{item.username || "-"}</td><td className="px-4 py-3"><StatusBadge status={item.current_status} /></td></tr>)}</tbody></table></PaginatedTable>{items.length === 0 ? <p className="py-10 text-center text-sm text-slate-400">No remaining history found.</p> : null}</div>
        )}
      </section>
    </div>
  );
}
