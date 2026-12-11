"use client";

import dynamic from "next/dynamic";
import Image from "next/image";
import type { ApexOptions } from "apexcharts";
import { useCallback, useEffect, useRef, useState } from "react";
import { apiGet } from "@/lib/api";
import { CalenderIcon } from "@/icons";
import type { AreaMaster, ProductionDashboardShiftOutput, ProductionDashboardSummary, ProductionLine } from "./types";
import { ProductionDatePicker, StatusBadge, todayParam } from "./ui";
import { groupShiftOutputs } from "./dashboardChartData";

const ReactApexChart = dynamic(() => import("react-apexcharts"), { ssr: false });

const metricStyles = {
  orders: { border: "border-sky-200 dark:border-sky-800", color: "text-sky-600 dark:text-sky-400", background: "bg-sky-50 dark:bg-sky-500/10", icon: "M8 4h8M8 3h8v3H8zM6 5H5a1 1 0 0 0-1 1v13a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V6a1 1 0 0 0-1-1h-1M8 11h8M8 15h8" },
  finished: { border: "border-emerald-200 dark:border-emerald-800", color: "text-emerald-600 dark:text-emerald-400", background: "bg-emerald-50 dark:bg-emerald-500/10", icon: "M20 12a8 8 0 1 1-16 0 8 8 0 0 1 16 0ZM8.5 12l2.5 2.5 4.5-5" },
  weight: { border: "border-violet-200 dark:border-violet-800", color: "text-violet-600 dark:text-violet-400", background: "bg-violet-50 dark:bg-violet-500/10", icon: "M9 8a3 3 0 1 1 6 0M7 8h10l3 11H4L7 8ZM9 15l3-3 3 3" },
  running: { border: "border-blue-200 dark:border-blue-800", color: "text-blue-600 dark:text-blue-400", background: "bg-blue-50 dark:bg-blue-500/10", icon: "M12 4v2m0 12v2M4 12h2m12 0h2M6.3 6.3l1.4 1.4m8.6 8.6 1.4 1.4m0-11.4-1.4 1.4m-8.6 8.6-1.4 1.4M10 9l5 3-5 3V9Z" },
  waiting: { border: "border-amber-200 dark:border-amber-800", color: "text-amber-600 dark:text-amber-400", background: "bg-amber-50 dark:bg-amber-500/10", icon: "M20 12a8 8 0 1 1-16 0 8 8 0 0 1 16 0ZM12 8v4l2.5 1.5" },
  remaining: { border: "border-orange-200 dark:border-orange-800", color: "text-orange-600 dark:text-orange-400", background: "bg-orange-50 dark:bg-orange-500/10", icon: "M4 7h16M4 12h10M4 17h7m5-3 4 3-4 3v-6Z" },
} as const;

function MetricCard({ kind, label, value, weight }: { kind: keyof typeof metricStyles; label: string; value: string | number; weight?: string }) {
  const style = metricStyles[kind];
  return (
    <div className={`rounded-xl border bg-white p-5 shadow-sm transition-shadow hover:shadow-md dark:bg-slate-900 sm:p-6 ${kind === "orders" ? "sm:col-span-2" : ""} ${style.border}`}>
      <div className="flex items-start justify-between gap-4">
        <div className="min-w-0">
          <p className="text-sm font-semibold text-slate-500 dark:text-slate-400">{label}</p>
          <p className="mt-3 text-3xl font-bold tracking-tight text-slate-900 dark:text-white">{value}</p>
          {weight !== undefined && <p className="mt-2 text-sm font-semibold text-slate-700 dark:text-slate-200">Total Weight: {weight}{weight === "..." ? "" : " Kg"}</p>}
        </div>
        <span className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-xl ${style.background} ${style.color}`} aria-hidden="true">
          <svg className="h-5 w-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round"><path d={style.icon} /></svg>
        </span>
      </div>
    </div>
  );
}

function FinishedShiftChart({ items, loading, startDate, endDate, metric = "count", byLine = false, byArea = false, byGroup = false }: { items: ProductionDashboardShiftOutput[]; loading: boolean; startDate: string; endDate: string; metric?: "count" | "weight"; byLine?: boolean; byArea?: boolean; byGroup?: boolean }) {
  const [isDarkMode, setIsDarkMode] = useState(false);
  const isWeight = metric === "weight";
  const grouped = byLine || byArea || byGroup ? { items, daysPerBar: 1 } : groupShiftOutputs(items);
  const chartItems = grouped.items;
  const formatValue = (value: number) => value.toLocaleString("en-US", { maximumFractionDigits: isWeight ? 3 : 0 });
  const categories = chartItems.map((item) => item.date_label);
  const hasData = chartItems.some((item) => (isWeight ? item.total_weight : item.total_count) > 0);
  const series = [
    { name: "Shift 1", data: chartItems.map((item) => isWeight ? item.shift_1_weight : item.shift_1_count) },
    { name: "Shift 2", data: chartItems.map((item) => isWeight ? item.shift_2_weight : item.shift_2_count) },
    { name: "Shift 3", data: chartItems.map((item) => isWeight ? item.shift_3_weight : item.shift_3_count) },
  ];
  const maxValue = Math.max(isWeight ? 1 : 4, ...chartItems.map((item) => isWeight ? item.total_weight : item.total_count));
  const chartTextColor = isDarkMode ? "#e2e8f0" : "#334155";
  const chartMutedColor = isDarkMode ? "#94a3b8" : "#64748b";
  const chartGridColor = isDarkMode ? "#64748b" : "#9ca3af";
  const chartHeight = 300;

  useEffect(() => {
    const root = document.documentElement;
    const syncTheme = () => setIsDarkMode(root.classList.contains("dark"));
    const observer = new MutationObserver(syncTheme);

    syncTheme();
    observer.observe(root, { attributes: true, attributeFilter: ["class"] });

    return () => observer.disconnect();
  }, []);

  const options: ApexOptions = {
    colors: ["#14b8a6", "#60a5fa", "#a855f7"],
    chart: {
      background: "transparent",
      foreColor: chartMutedColor,
      fontFamily: "Outfit, sans-serif",
      toolbar: { show: false },
      type: "bar",
      stacked: true,
      animations: { enabled: false },
    },
    dataLabels: {
      enabled: chartItems.length <= 20,
      formatter: (value) => Number(value) > 0 ? formatValue(Number(value)) : "",
      style: {
        colors: [chartTextColor],
        fontSize: "11px",
        fontWeight: 800,
      },
    },
    grid: {
      borderColor: chartGridColor,
      strokeDashArray: 5,
      xaxis: { lines: { show: false } },
      yaxis: { lines: { show: true } },
    },
    legend: {
      fontFamily: "Outfit",
      fontWeight: 700,
      horizontalAlign: "left",
      labels: { colors: chartMutedColor },
      markers: { size: 7 },
      position: "top",
      itemMargin: { horizontal: 8, vertical: 4 },
    },
    plotOptions: {
      bar: {
        borderRadius: 5,
        borderRadiusApplication: "end",
        borderRadiusWhenStacked: "last",
        columnWidth: "42%",
        dataLabels: { position: "center" },
      },
    },
    stroke: {
      colors: ["transparent"],
      show: true,
      width: 0,
    },
    tooltip: {
      theme: isDarkMode ? "dark" : "light",
      shared: true,
      intersect: false,
      custom: ({ dataPointIndex }: { dataPointIndex: number }) => {
        const item = chartItems[dataPointIndex];
        if (!item) return "";

        const values = isWeight
          ? [item.shift_1_weight, item.shift_2_weight, item.shift_3_weight]
          : [item.shift_1_count, item.shift_2_count, item.shift_3_count];
        const tooltip = document.createElement("div");
        tooltip.style.padding = "10px 12px";
        const title = document.createElement("div");
        title.style.marginBottom = "6px";
        title.textContent = item.date_label;
        tooltip.appendChild(title);

        values.forEach((value, index) => {
          const row = document.createElement("div");
          row.style.padding = "3px 0";
          const marker = document.createElement("span");
          marker.className = "apexcharts-tooltip-marker";
          marker.style.backgroundColor = ["#14b8a6", "#60a5fa", "#a855f7"][index];
          row.append(marker, document.createTextNode(`Shift ${index + 1}: ${formatValue(value)}${isWeight ? " Kg" : " order"}`));
          tooltip.appendChild(row);
        });

        const total = document.createElement("div");
        total.style.cssText = "border-top: 1px solid #cbd5e1; margin-top: 6px; padding-top: 6px; font-weight: 700";
        total.textContent = `Total: ${formatValue(values.reduce((sum, value) => sum + value, 0))}${isWeight ? " Kg" : " order"}`;
        tooltip.appendChild(total);
        return tooltip;
      },
    },
    xaxis: {
      axisBorder: { show: false },
      axisTicks: { show: false },
      categories,
      tickAmount: Math.max(1, Math.min(chartItems.length, 8)),
      labels: { rotate: 0, trim: true, hideOverlappingLabels: true, style: { colors: chartMutedColor, fontSize: "11px", fontWeight: 700 } },
    },
    yaxis: {
      forceNiceScale: true,
      labels: {
        formatter: (value) => formatValue(value),
        style: { colors: chartMutedColor, fontSize: "11px", fontWeight: 700 },
      },
      max: maxValue,
      min: 0,
      tickAmount: 4,
    },
  };

  return (
    <section className="relative rounded-lg border border-slate-200 bg-white shadow-sm dark:border-slate-800 dark:bg-slate-900">
      <div className="flex flex-col gap-3 border-b border-slate-100 px-4 py-4 dark:border-slate-800 sm:flex-row sm:items-start sm:justify-between sm:px-5">
        <div className="min-w-0">
          <h2 className="font-bold text-slate-900 dark:text-white">{`${isWeight ? "Produced Weight" : "Finished Orders"} ${byGroup ? "per Group" : byArea ? "per Area" : byLine ? "per Line" : "by date"} (${startDate} - ${endDate})`}</h2>
          {grouped.daysPerBar > 1 ? <p className="mt-1 text-xs text-slate-500 dark:text-slate-400">Setiap batang merangkum hingga {grouped.daysPerBar} hari agar grafik tetap mudah dibaca.</p> : null}
        </div>
        <span className="w-fit rounded-md bg-slate-100 px-3 py-1 text-[11px] font-bold text-slate-500 dark:bg-slate-800 dark:text-slate-300 sm:text-xs">
          Shift 1 / Shift 2 / Shift 3
        </span>
      </div>

      <div className="min-h-[330px] px-2 py-4 sm:px-4 [&_.apexcharts-canvas]:!mx-auto [&_.apexcharts-gridline]:!stroke-gray-400 [&_.apexcharts-gridline]:!opacity-100 [&_.apexcharts-tooltip]:!z-50 dark:[&_.apexcharts-gridline]:!stroke-slate-500">
        {loading ? (
          <div className="flex h-[300px] items-center justify-center text-sm font-semibold text-slate-400">Loading chart...</div>
        ) : (
          <>
            <ReactApexChart options={options} series={series} type="bar" height={chartHeight} />
            {!hasData ? <p className="-mt-2 text-center text-xs font-semibold text-slate-400">{isWeight ? "No produced weight data in this timeline." : "No finished order data in this timeline."}</p> : null}
          </>
        )}
      </div>
    </section>
  );
}

function formatWeight(value?: number | null) {
  return typeof value === "number" ? value.toLocaleString("en-US", { maximumFractionDigits: 3 }) : "-";
}

export default function ProductionDashboard() {
  const [startDate, setStartDate] = useState(todayParam());
  const [endDate, setEndDate] = useState(todayParam());
  const [useCurrentDate, setUseCurrentDate] = useState(true);
  const [lineId, setLineId] = useState("");
  const [areaId, setAreaId] = useState("");
  const [groupId, setGroupId] = useState("");
  const [lines, setLines] = useState<ProductionLine[]>([]);
  const [groups, setGroups] = useState<{ id: number; group_code: string; group_name: string; area_master_id: number; is_active: boolean }[]>([]);
  const [areas, setAreas] = useState<AreaMaster[]>([]);
  const [areaError, setAreaError] = useState("");
  const requestId = useRef(0);
  const [data, setData] = useState<ProductionDashboardSummary | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [dashboardPageSize, setDashboardPageSize] = useState(10);
  const [dashboardPage, setDashboardPage] = useState(1);
  const dashboardOrders = data?.work_orders ?? [];
  const dashboardTotalPages = Math.max(1, Math.ceil(dashboardOrders.length / dashboardPageSize));
  const currentDashboardPage = Math.min(dashboardPage, dashboardTotalPages);
  const dashboardStart = (currentDashboardPage - 1) * dashboardPageSize;
  const pagedDashboardOrders = dashboardOrders.slice(dashboardStart, dashboardStart + dashboardPageSize);

  const load = useCallback(async () => {
    const currentRequest = ++requestId.current;
    setLoading(true);
    setError(null);
    try {
      const currentEndDate = useCurrentDate ? todayParam() : endDate;
      if (startDate > currentEndDate) throw new Error("Start Date must be on or before End Date.");
      const params = new URLSearchParams({ startDate, endDate: currentEndDate });
      if (lineId) params.set("lineId", lineId);
      if (areaId) params.set("areaId", areaId);
      if (groupId) params.set("groupId", groupId);
      const result = await apiGet<ProductionDashboardSummary>(`/api/production/dashboard?${params}`);
      if (currentRequest === requestId.current) setData(result);
    } catch (err) {
      if (currentRequest === requestId.current) setError(err instanceof Error ? err.message : "Failed to load the production dashboard.");
    } finally {
      if (currentRequest === requestId.current) setLoading(false);
    }
  }, [startDate, endDate, useCurrentDate, lineId, areaId, groupId]);

  useEffect(() => {
    let active = true;
    async function loadAreas() {
      try {
        const [productionLines, productionGroups] = await Promise.all([
          apiGet<ProductionLine[]>("/api/production/production-lines"),
          apiGet<typeof groups>("/api/production/groups"),
        ]);
        const allAreas: AreaMaster[] = [];
        for (let page = 1; ; page++) {
          const items = await apiGet<AreaMaster[]>(`/api/production/line-master?page=${page}&pageSize=100`);
          allAreas.push(...items);
          if (items.length < 100) break;
        }
        if (active) { setLines(productionLines); setGroups(productionGroups); setAreas(allAreas); }
      } catch (err) {
        if (active) setAreaError(err instanceof Error ? err.message : "Failed to load dashboard filters.");
      }
    }
    void loadAreas();
    return () => { active = false; };
  }, []);

  useEffect(() => {
    void load();
    const intervalId = window.setInterval(() => void load(), 60_000);
    return () => window.clearInterval(intervalId);
  }, [load]);

  return (
    <div className="space-y-5 sm:space-y-6">
      <section className="relative z-20 rounded-2xl border border-cyan-100 bg-cyan-50/60 text-slate-900 shadow-sm dark:border-slate-700 dark:bg-slate-900 dark:text-white">
        <div className="absolute inset-y-0 left-0 w-1 rounded-l-2xl bg-[#0799c9]" aria-hidden="true" />
        <div className="relative flex flex-col gap-6 p-5 sm:p-6 xl:flex-row xl:items-center xl:justify-between xl:gap-10">
          <div className="min-w-0 pl-1">
            <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
              <p className="inline-flex items-center gap-2 text-[11px] font-bold uppercase tracking-[0.16em] text-[#0785ad] dark:text-cyan-400"><span className="h-1.5 w-1.5 rounded-full bg-[#0799c9]" aria-hidden="true" />Production Overview</p>
            </div>
            <h1 className="mt-2 max-w-xl text-xl font-bold leading-tight tracking-tight text-slate-950 dark:text-white sm:text-2xl">Production Control Monitoring System</h1>
            <p className="mt-2 max-w-xl text-sm leading-6 text-slate-500 dark:text-slate-400">Monitor work orders and production output across your areas.</p>
          </div>
          <div className="w-full rounded-xl border border-cyan-100 bg-white/85 p-4 shadow-sm dark:border-slate-700 dark:bg-slate-800/70 xl:w-[690px] xl:shrink-0">
            {useCurrentDate && data && !error ? (
              <div className="mb-2 flex justify-end" role="status" aria-label="Live: data sampai hari ini, diperbarui setiap 60 detik">
                <span className="inline-flex items-center gap-1.5">
                  <span className="dashboard-live-blink relative block h-6 w-[68px] overflow-hidden" aria-hidden="true"><Image src="/images/dashboard-live.png" alt="" width={2172} height={724} className="absolute -left-1/2 -top-1/2 h-[200%] w-[200%] max-w-none" /></span>
                </span>
              </div>
            ) : null}
            <div className="grid gap-3 sm:grid-cols-3 sm:items-end">
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-400" htmlFor="dashboard-line">
              Line
              <select id="dashboard-line" className="mt-1.5 h-11 w-full rounded-lg border border-gray-300 bg-white px-4 text-sm font-semibold text-gray-900 shadow-sm dark:border-gray-700 dark:bg-gray-900 dark:text-white" value={lineId} onChange={(event) => { setLineId(event.target.value); setAreaId(""); setGroupId(""); setDashboardPage(1); }}>
                <option value="">All Lines</option>
                {lines.map((line) => <option key={line.id} value={line.id}>{line.name}</option>)}
                <option value="-1">Line belum diisi</option>
              </select>
            </label>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-400" htmlFor="dashboard-area">
              Area
              <select id="dashboard-area" className="mt-1.5 h-11 w-full rounded-lg border border-gray-300 bg-white px-4 text-sm font-semibold text-gray-900 shadow-sm disabled:opacity-60 dark:border-gray-700 dark:bg-gray-900 dark:text-white" value={areaId} disabled={!lineId} onChange={(event) => { setAreaId(event.target.value); setGroupId(""); setDashboardPage(1); }}>
                <option value="">{lineId ? "All Areas" : "Pilih Line dahulu"}</option>
                {lineId === "-1" && <option value="-1">Unassigned Area</option>}
                {areas.filter((area) => lineId === "-1" ? !area.parent_line_id : String(area.parent_line_id) === lineId).map((area) => <option key={area.id} value={area.id}>{area.line_name || area.line_no}{area.is_active ? "" : " (Inactive)"}</option>)}
              </select>
            </label>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-400" htmlFor="dashboard-group">
              Group
              <select id="dashboard-group" className="mt-1.5 h-11 w-full rounded-lg border border-gray-300 bg-white px-4 text-sm font-semibold text-gray-900 shadow-sm disabled:opacity-60 dark:border-gray-700 dark:bg-gray-900 dark:text-white" value={groupId} disabled={!areaId || areaId === "-1"} onChange={(event) => { setGroupId(event.target.value); setDashboardPage(1); }}>
                <option value="">{areaId && areaId !== "-1" ? "All Groups" : "Pilih Area dahulu"}</option>
                {groups.filter((group) => String(group.area_master_id) === areaId).map((group) => <option key={group.id} value={group.id}>{group.group_code}{group.group_name ? ` - ${group.group_name}` : ""}{group.is_active ? "" : " (Inactive)"}</option>)}
              </select>
            </label>
            </div>
            <div className="mt-3 grid gap-3 sm:grid-cols-2 sm:items-end">
            <ProductionDatePicker label="Start Date" onChange={setStartDate} value={startDate} />
            <div>
              {useCurrentDate ? (
                <div>
                  <label className="mb-1.5 block text-sm font-medium text-gray-700 dark:text-gray-400" htmlFor="dashboard-current-date">End Date</label>
                  <div className="relative">
                    <input className="h-11 w-full rounded-lg border border-gray-300 bg-slate-100 px-4 pr-11 text-sm font-semibold text-gray-700 dark:border-gray-700 dark:bg-gray-800 dark:text-gray-300" id="dashboard-current-date" type="text" value={todayParam()} disabled />
                    <span className="pointer-events-none absolute right-3.5 top-1/2 flex size-5 -translate-y-1/2 items-center justify-center text-gray-400 leading-none dark:text-gray-500">
                      <CalenderIcon className="block size-5 overflow-visible" />
                    </span>
                  </div>
                </div>
              ) : <ProductionDatePicker label="End Date" onChange={setEndDate} value={endDate} />}
            </div>
            </div>
            <label className="mt-3 flex w-fit cursor-pointer items-center gap-2 text-xs font-medium text-slate-500 dark:text-slate-300 sm:ml-auto">
              <input className="size-4 rounded border-slate-300 text-[#0799c9] focus:ring-[#0799c9]" type="checkbox" checked={useCurrentDate} onChange={(event) => { setEndDate(todayParam()); setUseCurrentDate(event.target.checked); }} /> Use current date as end date
            </label>
          </div>
        </div>
      </section>

      {error ? <div className="rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-700">{error} <button className="font-bold underline" onClick={() => void load()}>Try again</button></div> : null}
      {areaError ? <div className="rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-700">Filter: {areaError}</div> : null}

      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <MetricCard kind="orders" label="Total Work Order" value={loading ? "..." : data?.total_work_orders ?? 0} />
        <MetricCard kind="finished" label="Finished" value={loading ? "..." : data?.completed_work_orders ?? 0} weight={loading ? "..." : formatWeight(data?.total_weight ?? 0)} />
        <MetricCard weight={loading ? "..." : formatWeight(data?.running_weight ?? 0)} kind="running" label="Running" value={loading ? "..." : data?.running_work_orders ?? 0} />
        <MetricCard weight={loading ? "..." : formatWeight(data?.waiting_weight ?? 0)} kind="waiting" label="Waiting" value={loading ? "..." : data?.waiting_work_orders ?? 0} />
        <MetricCard weight={loading ? "..." : formatWeight(data?.remaining_weight ?? 0)} kind="remaining" label="Remaining" value={loading ? "..." : data?.remaining_work_orders ?? 0} />
      </div>

      <FinishedShiftChart items={data?.daily_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} />
      <FinishedShiftChart items={data?.daily_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} metric="weight" />
      <FinishedShiftChart items={data?.line_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} byLine />
      <FinishedShiftChart items={data?.line_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} metric="weight" byLine />
      <FinishedShiftChart items={data?.area_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} byArea />
      <FinishedShiftChart items={data?.area_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} metric="weight" byArea />
      <FinishedShiftChart items={data?.group_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} byGroup />
      <FinishedShiftChart items={data?.group_shift_outputs ?? []} loading={loading} startDate={startDate} endDate={useCurrentDate ? todayParam() : endDate} metric="weight" byGroup />

      <div>
        <section className="overflow-hidden rounded-lg border border-slate-200 bg-white shadow-sm dark:border-slate-800 dark:bg-slate-900">
          <div className="border-b border-slate-100 px-4 py-4 dark:border-slate-800 sm:px-5">
            <div><h2 className="font-bold text-slate-900 dark:text-white">Production Line Status</h2><p className="mt-1 text-xs text-slate-400">Work orders in the selected date range</p></div>
          </div>
          <div className="flex items-center gap-2 px-5 pt-5 text-sm text-slate-600 dark:text-slate-300">
            <label htmlFor="dashboard-page-size">Show</label><select id="dashboard-page-size" value={dashboardPageSize} onChange={(event) => { setDashboardPageSize(Number(event.target.value)); setDashboardPage(1); }} className="h-9 rounded-md border border-slate-300 bg-white px-2 text-sm text-slate-700 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200">{[10, 25, 50, 100].map((size) => <option key={size} value={size}>{size}</option>)}</select><span>rows</span>
          </div>
          <div className="hidden overflow-x-auto p-5 md:block">
            <table className="production-table w-full min-w-[720px] border-separate border-spacing-0 text-left">
              <thead className="text-[11px] uppercase tracking-wider text-white"><tr><th className="rounded-l-lg bg-[#0799c9] px-5 py-3">Project No</th><th className="bg-[#0799c9] px-4 py-3">Order No</th><th className="bg-[#0799c9] px-4 py-3">Lot No</th><th className="bg-[#0799c9] px-4 py-3">Line</th><th className="bg-[#0799c9] px-4 py-3 text-right">Weight</th><th className="rounded-r-lg bg-[#0799c9] px-5 py-3">Status</th></tr></thead>
              <tbody className="[&_td]:border-b [&_td]:border-slate-200 dark:[&_td]:border-slate-700">
                {pagedDashboardOrders.map((order) => {
                  return (
                    <tr className="text-sm" key={order.id}>
                      <td className="px-5 py-4 font-bold text-slate-800 dark:text-white">{order.project_no || "-"}</td>
                      <td className="px-4 py-4 font-semibold text-slate-700 dark:text-slate-200">{order.order_no || "-"}</td>
                      <td className="px-4 py-4 font-semibold text-slate-700 dark:text-slate-200">{order.lot_no || "-"}</td>
                      <td className="px-4 py-4 font-semibold text-slate-700 dark:text-slate-200">{order.line || "-"}</td>
                      <td className="px-4 py-4 text-right text-xs font-semibold text-slate-500 dark:text-slate-300">{formatWeight(order.weight)}</td>
                      <td className="px-5 py-4"><StatusBadge status={order.status} /></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            {!loading && !(data?.work_orders.length) ? <p className="px-5 py-12 text-center text-sm text-slate-400">No latest work orders found.</p> : null}
          </div>
          <div className="space-y-3 p-4 md:hidden">
            {pagedDashboardOrders.map((order) => (
              <article className="rounded-lg border border-slate-200 bg-slate-50 p-4 dark:border-slate-800 dark:bg-slate-950" key={order.id}>
                <div className="flex items-start justify-between gap-3">
                  <div className="min-w-0">
                    <p className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Project No</p>
                    <p className="mt-1 break-words text-sm font-black text-slate-900 dark:text-white">{order.project_no || "-"}</p>
                  </div>
                  <StatusBadge status={order.status} />
                </div>
                <dl className="mt-4 grid grid-cols-1 gap-3 text-sm min-[420px]:grid-cols-2">
                  <div>
                    <dt className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Order No</dt>
                    <dd className="mt-1 break-words font-semibold text-slate-700 dark:text-slate-200">{order.order_no || "-"}</dd>
                  </div>
                  <div>
                    <dt className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Lot No</dt>
                    <dd className="mt-1 break-words font-semibold text-slate-700 dark:text-slate-200">{order.lot_no || "-"}</dd>
                  </div>
                  <div>
                    <dt className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Line</dt>
                    <dd className="mt-1 font-semibold text-slate-700 dark:text-slate-200">{order.line || "-"}</dd>
                  </div>
                  <div>
                    <dt className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Weight</dt>
                    <dd className="mt-1 font-semibold text-slate-700 dark:text-slate-200">{formatWeight(order.weight)}</dd>
                  </div>
                </dl>
              </article>
            ))}
            {!loading && !(data?.work_orders.length) ? <p className="px-5 py-12 text-center text-sm text-slate-400">No latest work orders found.</p> : null}
          </div>
          <div className="flex flex-col gap-3 border-t border-slate-100 px-5 py-4 text-sm text-slate-500 dark:border-slate-800 dark:text-slate-400 sm:flex-row sm:items-center sm:justify-between">
            <span>Showing {dashboardOrders.length ? dashboardStart + 1 : 0}–{Math.min(dashboardStart + dashboardPageSize, dashboardOrders.length)} of {dashboardOrders.length} recent work orders</span>
            <nav aria-label="Production line status pagination" className="flex items-center gap-2"><button type="button" disabled={currentDashboardPage === 1} onClick={() => setDashboardPage(currentDashboardPage - 1)} className="h-9 rounded-md border border-slate-200 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Previous</button><span className="px-2 text-xs font-semibold" aria-live="polite">{currentDashboardPage} / {dashboardTotalPages}</span><button type="button" disabled={currentDashboardPage === dashboardTotalPages} onClick={() => setDashboardPage(currentDashboardPage + 1)} className="h-9 rounded-md border border-slate-200 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Next</button></nav>
          </div>
        </section>
      </div>
    </div>
  );
}
