"use client";

import { useEffect, useState } from "react";
import { apiGet } from "@/lib/api";
import { formatDateTime } from "./ui";

type RemainHistoryEntry = {
  id: number;
  reason: string | null;
  created_at: string;
  username: string | null;
};

export default function RemainsHistoryPanel({ workOrderId }: { workOrderId: number }) {
  const [items, setItems] = useState<RemainHistoryEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    apiGet<RemainHistoryEntry[]>(`/api/production/remaining-history?workOrderId=${workOrderId}`)
      .then((records) => { if (active) setItems(records); })
      .catch((err: unknown) => {
        if (active) setError(err instanceof Error ? err.message : "Gagal memuat riwayat remain.");
      })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [workOrderId, retry]);

  return (
    <section aria-label="Remains History" aria-busy={loading} className="min-w-0 rounded-md border border-slate-200 p-4 dark:border-slate-700 md:col-span-2 xl:col-span-1">
      <div className="flex items-center justify-between gap-3">
        <h3 className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Remains History</h3>
        {!loading && !error ? <span className="rounded-full bg-orange-50 px-2 py-0.5 text-xs font-bold text-orange-700 dark:bg-orange-500/10 dark:text-orange-300">{items.length}</span> : null}
      </div>
      <div className="mt-4 max-h-[360px] overflow-y-auto pr-1">
        {loading ? <p className="text-sm text-slate-500 dark:text-slate-300" role="status">Memuat riwayat remain...</p> : error ? (
          <div role="alert" className="text-sm text-rose-600 dark:text-rose-300">
            <p>{error}</p>
            <button type="button" className="mt-2 font-semibold underline" onClick={() => { setError(""); setLoading(true); setRetry((value) => value + 1); }}>Coba lagi</button>
          </div>
        ) : items.length === 0 ? (
          <p className="text-sm text-slate-400 dark:text-slate-300">Belum ada riwayat remain.</p>
        ) : (
          <ol className="space-y-3">
            {items.map((item, index) => (
              <li key={item.id} className="rounded-md border border-orange-100 bg-orange-50/50 p-3 dark:border-orange-500/20 dark:bg-orange-500/5">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <p className="text-xs font-bold text-orange-700 dark:text-orange-300">Remain #{items.length - index}</p>
                  <time dateTime={item.created_at} className="text-xs text-slate-500 dark:text-slate-300">{formatDateTime(item.created_at)}</time>
                </div>
                <p className="mt-2 whitespace-pre-wrap break-words text-sm font-semibold text-slate-900 dark:text-white">{item.reason || "-"}</p>
                <p className="mt-2 break-words text-xs text-slate-500 dark:text-slate-300">User: {item.username || "-"}</p>
              </li>
            ))}
          </ol>
        )}
      </div>
    </section>
  );
}
