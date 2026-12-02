type Props = { label: string; onClick: () => void; disabled?: boolean };

export default function UpdateActionButton({ label, onClick, disabled }: Props) {
  return <button type="button" disabled={disabled} title="Update" aria-label={label} onClick={onClick} className="inline-flex h-9 w-9 items-center justify-center rounded-md text-orange-500 hover:bg-orange-50 hover:text-orange-700 disabled:opacity-50 dark:text-orange-400 dark:hover:bg-orange-500/10">
    <svg className="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M12 20h9M16.5 3.5a2.12 2.12 0 0 1 3 3L8 18l-4 1 1-4Z" /></svg>
  </button>;
}
