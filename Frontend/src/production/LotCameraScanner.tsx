"use client";

import { useEffect, useRef, useState } from "react";

export default function LotCameraScanner({ onScan, onClose }: { onScan: (value: string) => void; onClose: () => void }) {
  const videoRef = useRef<HTMLVideoElement>(null);
  const onScanRef = useRef(onScan);
  const [error, setError] = useState("");
  onScanRef.current = onScan;

  useEffect(() => {
    let cancelled = false;
    let scanned = false;
    let stop: (() => void) | undefined;
    async function start() {
      if (!navigator.mediaDevices?.getUserMedia) {
        setError("Kamera tidak tersedia. Buka aplikasi melalui HTTPS atau localhost, lalu coba lagi.");
        return;
      }
      try {
        const { BrowserMultiFormatReader } = await import("@zxing/browser");
        if (cancelled || !videoRef.current) return;
        const reader = new BrowserMultiFormatReader();
        const controls = await reader.decodeFromConstraints({ video: { facingMode: { ideal: "environment" } }, audio: false }, videoRef.current, (result) => {
          if (!result || cancelled || scanned) return;
          const value = result.getText().trim();
          if (!value) return;
          scanned = true;
          onScanRef.current(value);
        });
        stop = () => controls.stop();
        if (cancelled || scanned) stop();
      } catch {
        if (!cancelled) setError("Kamera tidak dapat dibuka. Periksa izin kamera dan pastikan kamera tidak sedang digunakan aplikasi lain.");
      }
    }
    void start();
    return () => { cancelled = true; stop?.(); };
  }, []);

  return <div className="fixed inset-0 z-[100010] flex items-center justify-center bg-slate-950/60 p-4" role="dialog" aria-modal="true" aria-labelledby="lot-camera-title">
    <div className="w-full max-w-lg overflow-hidden rounded-xl bg-white shadow-xl dark:bg-slate-900">
      <div className="flex items-center justify-between border-b border-slate-200 px-5 py-4 dark:border-slate-700">
        <div><h2 id="lot-camera-title" className="text-base font-bold text-slate-900 dark:text-white">Scan Lot dengan Kamera</h2><p className="mt-1 text-xs text-slate-500 dark:text-slate-400">Arahkan kamera ke barcode atau QR code Lot No.</p></div>
        <button type="button" onClick={onClose} aria-label="Tutup kamera" className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md text-xl text-slate-500 hover:bg-slate-100 dark:text-slate-300 dark:hover:bg-slate-800">×</button>
      </div>
      <div className="p-5">
        {error ? <p role="alert" className="rounded-lg border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700 dark:border-rose-800 dark:bg-rose-950/30 dark:text-rose-300">{error}</p> : null}
        <div className={`relative overflow-hidden rounded-lg bg-slate-950 ${error ? "hidden" : ""}`}><video ref={videoRef} className="aspect-video w-full object-cover" autoPlay muted playsInline /><div className="pointer-events-none absolute inset-[15%] rounded-xl border-2 border-white/80" /></div>
        <button type="button" onClick={onClose} className="mt-4 h-10 w-full rounded-lg border border-slate-300 text-sm font-semibold text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Tutup</button>
      </div>
    </div>
  </div>;
}
