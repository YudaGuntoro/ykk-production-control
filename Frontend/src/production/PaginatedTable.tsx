"use client";

import { Children, cloneElement, isValidElement, useId, useState, type ReactElement, type ReactNode } from "react";

type ElementWithChildren = ReactElement<{ children?: ReactNode }>;

export default function PaginatedTable({ children, loading = false, toolbar }: { children: ElementWithChildren; loading?: boolean; toolbar?: ReactNode }) {
  const [pageSize, setPageSize] = useState(10);
  const [selection, setSelection] = useState({ signature: "", page: 1 });
  const id = useId();
  const tableChildren = Children.toArray(children.props.children);
  const body = tableChildren.find((child) => isValidElement(child) && child.type === "tbody") as ElementWithChildren | undefined;
  const head = tableChildren.find((child) => isValidElement(child) && child.type === "thead") as ElementWithChildren | undefined;
  const headRow = Children.toArray(head?.props.children).find(isValidElement) as ElementWithChildren | undefined;
  const columnCount = Children.count(headRow?.props.children);
  const rows = Children.toArray(body?.props.children).filter(isValidElement);
  const signature = rows.map((row) => row.key).join("|");
  const totalPages = Math.max(1, Math.ceil(rows.length / pageSize));
  const page = Math.min(selection.signature === signature ? selection.page : 1, totalPages);
  const start = (page - 1) * pageSize;
  const pagedBody = body ? cloneElement(body, undefined, loading
    ? Array.from({ length: 5 }, (_, row) => (
      <tr key={`skeleton-${row}`} aria-hidden="true">
        {Array.from({ length: columnCount }, (_, column) => (
          <td className="px-4 py-5" key={column}>
            <div className="h-4 w-3/4 animate-pulse rounded bg-gray-100 motion-reduce:animate-none dark:bg-white/[0.05]" />
          </td>
        ))}
      </tr>
    ))
    : rows.slice(start, start + pageSize)) : null;
  const table = cloneElement(children, undefined, tableChildren.map((child) => child === body ? pagedBody : child));

  return <div aria-busy={loading}>
    {loading ? <span role="status" className="sr-only">Loading data...</span> : null}
    <div className="mb-4 flex flex-col gap-4 sm:flex-row sm:items-end sm:justify-between">
      <div className="flex h-10 items-center gap-2 text-sm text-slate-600 dark:text-slate-300">
      <label htmlFor={id}>Show</label>
      <select id={id} value={pageSize} disabled={loading} onChange={(event) => { setPageSize(Number(event.target.value)); setSelection({ signature, page: 1 }); }} className="h-9 rounded-md border border-slate-300 bg-white px-2 text-sm text-slate-700 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200">
        {[10, 25, 50, 100].map((size) => <option key={size} value={size}>{size}</option>)}
      </select><span>rows</span>
      </div>
      {toolbar}
    </div>
    {table}
    {!loading ? <div className="mt-4 flex flex-col gap-3 text-sm text-slate-500 dark:text-slate-400 sm:flex-row sm:items-center sm:justify-between">
      <span>Showing {rows.length ? start + 1 : 0}–{Math.min(start + pageSize, rows.length)} of {rows.length} rows</span>
      <nav aria-label="Table pagination" className="flex items-center gap-2">
        <button type="button" disabled={page === 1} onClick={() => setSelection({ signature, page: page - 1 })} className="h-9 rounded-md border border-slate-200 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Previous</button>
        <span className="px-2 text-xs font-semibold" aria-live="polite">{page} / {totalPages}</span>
        <button type="button" disabled={page === totalPages} onClick={() => setSelection({ signature, page: page + 1 })} className="h-9 rounded-md border border-slate-200 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Next</button>
      </nav>
    </div> : null}
  </div>;
}
