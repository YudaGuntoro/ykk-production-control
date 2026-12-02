import type { MouseEventHandler } from "react";

export default function DetailActionButton({ onClick, className = "" }: { onClick: MouseEventHandler<HTMLButtonElement>; className?: string }) {
  return <button type="button" onClick={onClick} className={`inline-flex h-9 items-center justify-center gap-2 rounded-md border border-sky-200 bg-sky-50/50 px-3 text-xs font-semibold text-sky-700 hover:border-sky-400 hover:bg-sky-50 dark:border-sky-800 dark:bg-sky-950/30 dark:text-sky-300 ${className}`}>
    <svg className="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M2 12s3.6-6.5 10-6.5S22 12 22 12s-3.6 6.5-10 6.5S2 12 2 12Z" /><circle cx="12" cy="12" r="3" /></svg>
    Detail
  </button>;
}
