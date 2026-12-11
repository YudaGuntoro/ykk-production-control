"use client";

import DetailActionButton from "./DetailActionButton";
import AdminDeleteButton from "./AdminDeleteButton";
import RemainsHistoryPanel from "./RemainsHistoryPanel";

import { FormEvent, KeyboardEvent, useCallback, useEffect, useMemo, useState } from "react";
import { useToast } from "@/context/ToastContext";
import { apiGet, apiPost } from "@/lib/api";
import type { ActiveOperatorSummary, AreaMaster, ProductionActiveOperator, ProductionLine, ProductionWorkOrder, ProductionWorkOrderStatus } from "./types";
import { dateValueToParam, formatDateTime, isDateMatchFilter, ProductionDateFilter, StatusBadge, statusStyles, todayParam, useDebouncedValue, type ProductionDateFilterMode, type ProductionDateRange } from "./ui";

const inputClass =
  "h-11 w-full rounded-md border border-slate-200 bg-white px-3 text-sm text-slate-800 placeholder:text-slate-500 outline-none focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 disabled:cursor-not-allowed disabled:opacity-100 dark:border-slate-600 dark:bg-slate-950 dark:text-slate-50 dark:placeholder:text-slate-300 disabled:dark:text-slate-300";
const scanButtonClass =
  "h-11 w-full shrink-0 rounded-md bg-[#0799c9] px-4 text-sm font-bold leading-tight text-white transition hover:bg-[#087ea4] disabled:bg-[#0f5f78] disabled:text-cyan-50 disabled:opacity-100 sm:w-[122px]";

const activeStatuses = new Set(["WAITING", "IN_PROGRESS", "REMAINING"]);
const workstationAreaStorageKey = "production-workstation-area-id";
const statusOptions: Array<ProductionWorkOrderStatus | "ALL"> = ["ALL", "WAITING", "IN_PROGRESS", "REMAINING", "FINISH"];
type AreaGroup = { id: number; group_code: string; group_name: string | null; area_master_id: number; is_active: boolean };
type OperatorPreview = { group_id: number; group_code: string; area_name: string; operator_id: number; employee_no: string; full_name: string; department: string; work_orders: { id: number; order_number: string; lot_no: string | null }[] };

function isActiveOrder(order: ProductionWorkOrder) {
  return activeStatuses.has(order.status);
}

function actualText(order?: ProductionWorkOrder | null) {
  return order?.completed_at ? order.actual_qty.toLocaleString("en-US") : "-";
}

function rejectText(order?: ProductionWorkOrder | null) {
  return order?.completed_at ? order.reject_qty.toLocaleString("en-US") : "-";
}

function shiftText(summary?: ActiveOperatorSummary | null) {
  const shift = summary?.current_shift;
  if (!shift) return "-";
  return [shift.shift_name, shift.shift_type].filter(Boolean).join(" / ");
}

function statusText(status: ProductionWorkOrderStatus) {
  return status.replaceAll("_", " ");
}

export default function ProductionControlPage() {
  const toast = useToast();
  const [orders, setOrders] = useState<ProductionWorkOrder[]>([]);
  const [activeSummary, setActiveSummary] = useState<ActiveOperatorSummary | null>(null);
  const [areaMasters, setAreaMasters] = useState<AreaMaster[]>([]);
  const [lines, setLines] = useState<ProductionLine[]>([]);
  const [selectedLineId, setSelectedLineId] = useState("");
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [selectedAreaMasterId, setSelectedAreaMasterId] = useState("");
  const [groups, setGroups] = useState<AreaGroup[]>([]);
  const [groupsLoading, setGroupsLoading] = useState(false);
  const [groupsError, setGroupsError] = useState(false);
  const [groupsRefreshKey, setGroupsRefreshKey] = useState(0);
  const [selectedGroupId, setSelectedGroupId] = useState("");
  const [groupLoading, setGroupLoading] = useState(false);
  const [groupActivationError, setGroupActivationError] = useState("");
  const [activationRefreshKey, setActivationRefreshKey] = useState(0);
  const [statusFilter, setStatusFilter] = useState<ProductionWorkOrderStatus | "ALL">("ALL");
  const [orderNumberFilter, setOrderNumberFilter] = useState("");
  const [ordersPage, setOrdersPage] = useState(1);
  const [ordersPageSize, setOrdersPageSize] = useState(10);
  const [ordersDateMode, setOrdersDateMode] = useState<ProductionDateFilterMode>("date");
  const [ordersDate, setOrdersDate] = useState("");
  const [ordersDateRange, setOrdersDateRange] = useState<ProductionDateRange>({ startDate: "", endDate: "" });
  const [ordersDateResetKey, setOrdersDateResetKey] = useState(0);
  const [orderNumberCode, setOrderNumberCode] = useState("");
  const [operatorCardUid, setOperatorCardUid] = useState("");
  const [addOperatorOpen, setAddOperatorOpen] = useState(false);
  const [operatorPreview, setOperatorPreview] = useState<OperatorPreview | null>(null);
  const [operatorError, setOperatorError] = useState("");
  const [verifiedOperatorCode, setVerifiedOperatorCode] = useState("");
  const [busy, setBusy] = useState(false);
  const [shiftPromptKey, setShiftPromptKey] = useState<string | null>(null);
  const [confirmRemoveShiftOperators, setConfirmRemoveShiftOperators] = useState(false);
  const [operatorPendingRemove, setOperatorPendingRemove] = useState<ProductionActiveOperator | null>(null);
  const [detailOpen, setDetailOpen] = useState(false);
  const [cancelFinishReason, setCancelFinishReason] = useState("");
  const [cancelFinishModalOpen, setCancelFinishModalOpen] = useState(false);
  const [remainingReason, setRemainingReason] = useState("");
  const [remainingModalOpen, setRemainingModalOpen] = useState(false);

  const load = useCallback(async (preferredId?: number, nextStatusFilter = statusFilter) => {
    try {
      const query = nextStatusFilter === "ALL" ? "" : `?status=${nextStatusFilter}`;
      const workOrders = await apiGet<ProductionWorkOrder[]>(`/api/production/work-orders${query}`);
      setOrders(workOrders);
      setSelectedId((current) => {
        if (preferredId && workOrders.some((order) => order.id === preferredId)) {
          return preferredId;
        }

        if (current && workOrders.some((order) => order.id === current)) {
          return current;
        }

        return workOrders.find(isActiveOrder)?.id ?? workOrders[0]?.id ?? null;
      });
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to load data." });
    }
  }, [statusFilter, toast]);

  useEffect(() => {
    void load();
  }, [load]);

  const loadAreaMasters = useCallback(async () => {
    try {
      const [areas, productionLines] = await Promise.all([
        apiGet<AreaMaster[]>("/api/production/line-master?page=1&pageSize=100&isActive=true"),
        apiGet<ProductionLine[]>("/api/production/production-lines"),
      ]);
      const sortedAreas = areas.filter((area) => area.is_active).sort((left, right) => left.id - right.id);
      setAreaMasters(sortedAreas);
      setLines(productionLines);
      let savedAreaId: string | null = null;
      try { savedAreaId = window.localStorage.getItem(workstationAreaStorageKey); } catch { /* Storage may be unavailable. */ }
      const savedArea = sortedAreas.find((area) => String(area.id) === savedAreaId);
      if (savedArea) {
        setSelectedLineId(savedArea.parent_line_id ? String(savedArea.parent_line_id) : "unassigned");
        setSelectedAreaMasterId(String(savedArea.id));
      } else if (savedAreaId) {
        try { window.localStorage.removeItem(workstationAreaStorageKey); } catch { /* Storage may be unavailable. */ }
        setSelectedAreaMasterId("");
        setSelectedGroupId("");
        setActiveSummary(null);
        setGroupActivationError("");
        setGroupLoading(false);
        setGroups([]);
        setGroupsError(false);
        setGroupsLoading(false);
      }
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to load area master." });
    }
  }, [toast]);

  useEffect(() => {
    void loadAreaMasters();
    const refresh = () => void loadAreaMasters();
    window.addEventListener("focus", refresh);
    return () => window.removeEventListener("focus", refresh);
  }, [loadAreaMasters]);

  useEffect(() => {
    let active = true;
    if (!selectedGroupId) return () => { active = false; };
    const activate = (initial: boolean) => {
      if (initial && active) { setGroupLoading(true); setActiveSummary(null); }
      return apiPost<ActiveOperatorSummary>(`/api/production/groups/${selectedGroupId}/activate`)
        .then((summary) => { if (active) { setActiveSummary(summary); setGroupActivationError(""); } })
        .catch((err) => { if (active) { setActiveSummary(null); setGroupActivationError(err instanceof Error ? err.message : "Failed to activate group."); } })
        .finally(() => { if (active && initial) setGroupLoading(false); });
    };
    void Promise.resolve().then(() => { if (active) void activate(true); });
    const interval = window.setInterval(() => void activate(false), 60_000);
    return () => { active = false; window.clearInterval(interval); };
  }, [selectedGroupId, activationRefreshKey]);

  useEffect(() => {
    let active = true;
    let requestId = 0;
    if (!selectedAreaMasterId) return () => { active = false; };
    const refreshGroups = () => {
      const currentRequest = ++requestId;
      apiGet<AreaGroup[]>(`/api/production/groups?areaId=${encodeURIComponent(selectedAreaMasterId)}&isActive=true`)
        .then((items) => {
          if (active && currentRequest === requestId) {
            const activeGroups = items.filter((item) => item.is_active);
            setGroups(activeGroups); setGroupsError(false);
            if (selectedGroupId && !activeGroups.some((item) => String(item.id) === selectedGroupId)) {
              setSelectedGroupId(""); setActiveSummary(null); setGroupActivationError(""); setGroupLoading(false);
            }
          }
        })
        .catch(() => {
          if (active && currentRequest === requestId) setGroupsError(true);
        })
        .finally(() => {
          if (active && currentRequest === requestId) setGroupsLoading(false);
        });
    };
    refreshGroups();
    const interval = window.setInterval(refreshGroups, 30_000);
    window.addEventListener("focus", refreshGroups);
    return () => { active = false; window.clearInterval(interval); window.removeEventListener("focus", refreshGroups); };
  }, [selectedAreaMasterId, selectedGroupId, groupsRefreshKey]);

  const availableAreas = areaMasters.filter((area) =>
    selectedLineId === "unassigned" ? !area.parent_line_id : selectedLineId !== "" && String(area.parent_line_id) === selectedLineId
  );

  function clearAreaSelection() {
    try { window.localStorage.removeItem(workstationAreaStorageKey); } catch { /* Storage may be unavailable. */ }
    setOrdersPage(1);
    setSelectedAreaMasterId("");
    setSelectedGroupId("");
    setActiveSummary(null);
    setGroupActivationError("");
    setGroupLoading(false);
    setGroups([]);
    setGroupsError(false);
    setGroupsLoading(false);
  }

  const selected = useMemo(
    () => orders.find((order) => order.id === selectedId) ?? null,
    [orders, selectedId],
  );

  const activeOperators = activeSummary?.operators ?? [];
  const activeOperatorIds = activeOperators.map((operator) => operator.id).join("-");
  const activeOrders = useMemo(() => orders.filter(isActiveOrder), [orders]);
  const debouncedOrderNumberFilter = useDebouncedValue(orderNumberFilter, 300);
  const visibleOrders = useMemo(() => {
    const keyword = debouncedOrderNumberFilter.trim().toLowerCase();
    return orders.filter((order) => {
      const matchesKeyword = !keyword || (order.lot_no || "").toLowerCase().includes(keyword) || order.order_number.toLowerCase().includes(keyword);
      const hasDateFilter = Boolean(ordersDate || ordersDateRange.startDate || ordersDateRange.endDate);
      const matchesArea = !selectedAreaMasterId || order.line_master_id === Number(selectedAreaMasterId) || (order.line_master_id == null && order.status === "WAITING");
      const matchesGroup = !selectedGroupId || order.group_id == null || order.group_id === Number(selectedGroupId);
      const matchesDefaultPeriod = Boolean(keyword || hasDateFilter) || isActiveOrder(order) || (order.status === "FINISH" && dateValueToParam(order.completed_at) === todayParam());
      return matchesArea && matchesGroup && matchesKeyword && matchesDefaultPeriod && (!hasDateFilter || isDateMatchFilter(order.plan_date, ordersDateMode, ordersDate, ordersDateRange));
    });
  }, [debouncedOrderNumberFilter, orders, ordersDate, ordersDateMode, ordersDateRange, selectedAreaMasterId, selectedGroupId]);
  const ordersTotalPages = Math.max(1, Math.ceil(visibleOrders.length / ordersPageSize));
  const currentOrdersPage = Math.min(ordersPage, ordersTotalPages);
  const ordersStart = (currentOrdersPage - 1) * ordersPageSize;
  const pagedOrders = visibleOrders.slice(ordersStart, ordersStart + ordersPageSize);
  const runningOrders = useMemo(
    () => activeOrders.filter((order) => order.status === "IN_PROGRESS"),
    [activeOrders],
  );

  useEffect(() => {
    if (!activeSummary?.has_shift_changed || !activeSummary.current_shift || !activeOperators.length) {
      setShiftPromptKey(null);
      setConfirmRemoveShiftOperators(false);
      return;
    }

    const key = `production-shift-decision:${activeSummary.current_shift.shift_code}:${activeOperatorIds}`;
    if (typeof window !== "undefined" && window.localStorage.getItem(key) === "done") {
      return;
    }

    setShiftPromptKey(key);
  }, [activeSummary, activeOperatorIds, activeOperators.length]);

  async function refreshFromResponse(order: ProductionWorkOrder, text: string, nextStatusFilter = statusFilter) {
    setSelectedId(order.id);
    toast.success({ message: text });
    await load(order.id, nextStatusFilter);
  }

  async function scanOrderNumber(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    await scanLot(orderNumberCode);
  }

  async function scanLot(value: string) {
    const code = value.trim();
    if (!code) {
      toast.error({ message: "Input Lot No first." });
      return;
    }

    if (!selectedAreaMasterId || !selectedGroupId) {
      toast.warning({ message: "Pilih Line, Area, dan Group sebelum scan Lot." });
      return;
    }

    setBusy(true);
    try {
      const order = await apiPost<ProductionWorkOrder>("/api/production/work-orders/scan", { lot_no: code, line_master_id: Number(selectedAreaMasterId), group_id: Number(selectedGroupId) });
      setOrderNumberCode("");
      setStatusFilter("ALL");
      await refreshFromResponse(order, "Active order selected.", "ALL");
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to load Lot No." });
    } finally {
      setBusy(false);
    }
  }

  function submitLotScanOnEnter(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "Enter") {
      event.preventDefault();
      event.currentTarget.form?.requestSubmit();
    }
  }

  async function previewOperator(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const cardUid = operatorCardUid.trim();
    if (!cardUid) {
      toast.error({ message: "Scan the operator ID first." });
      return;
    }

    setBusy(true);
    setOperatorError("");
    try {
      const result = await apiPost<OperatorPreview>("/api/production/active-operators/preview", { card_uid: cardUid, group_id: Number(selectedGroupId) });
      setOperatorPreview(result);
      setVerifiedOperatorCode(cardUid);
    } catch (err) {
      setOperatorPreview(null);
      setVerifiedOperatorCode("");
      setOperatorError(err instanceof Error ? err.message : "Failed to find operator.");
    } finally {
      setBusy(false);
    }
  }

  async function confirmAddOperator() {
    if (!operatorPreview || !verifiedOperatorCode || String(operatorPreview.group_id) !== selectedGroupId) return;
    setBusy(true);
    setOperatorError("");
    try {
      const summary = await apiPost<ActiveOperatorSummary>("/api/production/active-operators/scan", { card_uid: verifiedOperatorCode, group_id: operatorPreview.group_id, require_new: true, expected_work_order_ids: operatorPreview.work_orders.map((order) => order.id) });
      setActiveSummary(summary);
      setAddOperatorOpen(false);
      setOperatorPreview(null);
      setOperatorCardUid("");
      setVerifiedOperatorCode("");
      await load();
      toast.success({ message: "Operator added to the selected group." });
    } catch (err) {
      setOperatorPreview(null);
      setVerifiedOperatorCode("");
      setOperatorError(err instanceof Error ? err.message : "Failed to add operator.");
    } finally { setBusy(false); }
  }

  async function removeOperator(operatorId: number) {
    setBusy(true);
    try {
      const summary = await apiPost<ActiveOperatorSummary>(`/api/production/active-operators/${operatorId}/remove`);
      setActiveSummary(summary);
      setOperatorPendingRemove(null);
      toast.success({ message: "Operator removed from active list." });
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to remove operator." });
    } finally {
      setBusy(false);
    }
  }

  async function action(path: string, body?: unknown, success = "Updated successfully.") {
    if (!selected) return;
    setBusy(true);
    try {
      const order = await apiPost<ProductionWorkOrder>(`/api/production/work-orders/${selected.id}/${path}`, body);
      await refreshFromResponse(order, success);
      return true;
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Process failed." });
      return false;
    } finally {
      setBusy(false);
    }
  }

  function selectOrder(orderId: number) {
    setSelectedId(orderId);
  }

  function openDetail(orderId: number) {
    setSelectedId(orderId);
    setDetailOpen(true);
  }

  function selectOrderFromKeyboard(event: KeyboardEvent<HTMLTableRowElement>, orderId: number) {
    if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      selectOrder(orderId);
    }
  }

  const selectedOperators = selected?.operators ?? [];
  const canScanOperator = Boolean(selectedGroupId && !groupLoading && activeSummary);
  const canStart = Boolean(selected && (selected.status === "WAITING" || selected.status === "REMAINING") && activeOperators.length > 0 && selectedAreaMasterId && selectedGroupId && !groupLoading && (!selected.group_id || selected.group_id === Number(selectedGroupId)));
  const canFinish = Boolean(selected?.status === "IN_PROGRESS" && (!selected.group_id || selected.group_id === Number(selectedGroupId)));
  const canCancelFinish = selected?.status === "FINISH" && Boolean(selected.completed_at);

  useEffect(() => {
    if (detailOpen && !selected) {
      setDetailOpen(false);
    }
  }, [detailOpen, selected]);

  function startBlockedReason() {
    if (!selected) return "Pilih Order Number terlebih dahulu.";
    if (!selectedGroupId || groupLoading || !activeSummary) return "Pilih group terlebih dahulu.";
    if (selected.group_id && selected.group_id !== Number(selectedGroupId)) return "Pilih group yang sesuai dengan work order ini.";
    if (activeOperators.length < 1) return "Tidak boleh Start karena belum ada operator aktif. Scan minimal 1 operator terlebih dahulu.";
    if (!selectedAreaMasterId) return "Pilih Line dan Area kerja terlebih dahulu.";
    if (selected.status === "IN_PROGRESS") return "Tidak boleh Start karena Order Number sudah berjalan.";
    if (selected.status === "FINISH") return "Tidak boleh Start karena Order Number sudah finish.";
    return null;
  }

  function finishBlockedReason() {
    if (!selected) return "Pilih Order Number terlebih dahulu.";
    if (selected.group_id && selected.group_id !== Number(selectedGroupId)) return "Pilih group yang sesuai dengan work order ini.";
    if (selected.status === "FINISH") return "Tidak boleh Finish karena Order Number sudah finish.";
    return "Tidak boleh Finish karena Order Number belum Start / belum IN PROGRESS.";
  }

  function cancelFinishBlockedReason() {
    if (!selected) return "Pilih Order Number terlebih dahulu.";
    if (selected.status !== "FINISH" || !selected.completed_at) {
      return "Tidak boleh Cancel Finish karena Order Number belum finish.";
    }

    return null;
  }

  function showBlockedAction(reason: string | null) {
    if (!reason) {
      return false;
    }

    toast.error({ message: reason });
    return true;
  }

  async function submitCancelFinish(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const reason = cancelFinishReason.trim();

    if (!reason) {
      toast.error({ message: "Alasan cancel wajib diisi." });
      return;
    }

    await action("cancel-finish", { remarks: reason }, "Finish canceled.");
    setCancelFinishReason("");
    setCancelFinishModalOpen(false);
  }

  async function submitRemaining(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const reason = remainingReason.trim();
    if (!reason) { toast.error({ message: "Alasan remaining wajib diisi." }); return; }
    if (await action("remaining", { remarks: reason }, "Work order marked as remaining.")) {
      setRemainingReason("");
      setRemainingModalOpen(false);
    }
  }

  function keepShiftOperators() {
    if (shiftPromptKey && typeof window !== "undefined") {
      window.localStorage.setItem(shiftPromptKey, "done");
    }
    setShiftPromptKey(null);
    setConfirmRemoveShiftOperators(false);
  }

  async function removeAllShiftOperators() {
    setBusy(true);
    try {
      const summary = await apiPost<ActiveOperatorSummary>(`/api/production/active-operators/remove-all?groupId=${selectedGroupId}`);
      if (shiftPromptKey && typeof window !== "undefined") {
        window.localStorage.setItem(shiftPromptKey, "done");
      }
      setActiveSummary(summary);
      setShiftPromptKey(null);
      setConfirmRemoveShiftOperators(false);
      toast.success({ message: "All active operators removed. Scan the next team when ready." });
    } catch (err) {
      toast.error({ message: err instanceof Error ? err.message : "Failed to remove active operators." });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-6">
      {addOperatorOpen ? (
        <div className="fixed inset-0 z-[100010] flex items-center justify-center bg-slate-950/50 p-4">
          <div role="dialog" aria-modal="true" aria-labelledby="add-operator-title" className="max-h-[90vh] w-full max-w-lg overflow-y-auto rounded-xl bg-white p-5 shadow-xl dark:bg-slate-900 sm:p-6">
            <h2 id="add-operator-title" className="text-lg font-bold text-slate-900 dark:text-white">Add Operator</h2>
            <p className="mt-1 text-sm text-slate-500 dark:text-slate-400">Scan ID untuk memeriksa operator sebelum ditambahkan.</p>
            <div className="mt-4 grid grid-cols-2 gap-3 rounded-lg bg-slate-50 p-3 text-sm dark:bg-slate-800">
              <div><p className="text-xs text-slate-500 dark:text-slate-400">Area</p><p className="mt-1 font-bold text-slate-800 dark:text-white">{areaMasters.find((area) => String(area.id) === selectedAreaMasterId)?.parent_line_name || "Line belum diisi"} / {areaMasters.find((area) => String(area.id) === selectedAreaMasterId)?.line_name || "-"}</p></div>
              <div><p className="text-xs text-slate-500 dark:text-slate-400">Group</p><p className="mt-1 font-bold text-slate-800 dark:text-white">{groups.find((group) => String(group.id) === selectedGroupId)?.group_code || "-"}</p></div>
            </div>
            <form className="mt-4" onSubmit={(event) => void previewOperator(event)}>
              <label htmlFor="add-operator-card" className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Operator ID</label>
              <div className="mt-2 flex gap-2"><input id="add-operator-card" autoFocus className={inputClass} disabled={busy} value={operatorCardUid} onChange={(event) => { setOperatorCardUid(event.target.value); setOperatorPreview(null); setVerifiedOperatorCode(""); setOperatorError(""); }} placeholder="Scan card UID / employee no" /><button className={`${scanButtonClass} !w-auto`} disabled={busy || !operatorCardUid.trim()} type="submit">Check</button></div>
            </form>
            {operatorError ? <div role="alert" className="mt-4 rounded-lg border border-amber-200 bg-amber-50 p-3 text-sm text-amber-800 dark:border-amber-800 dark:bg-amber-950/30 dark:text-amber-200"><p className="font-bold">Operator belum dapat ditambahkan</p><p className="mt-1">{operatorError}</p></div> : null}
            {operatorPreview ? <div className="mt-4 space-y-3">
              <div className="rounded-lg border border-cyan-200 bg-cyan-50 p-3 dark:border-cyan-800 dark:bg-cyan-950/30"><p className="text-xs font-bold uppercase text-cyan-700 dark:text-cyan-300">Operator</p><p className="mt-1 font-bold text-slate-900 dark:text-white">{operatorPreview.full_name}</p><p className="mt-1 text-xs text-slate-600 dark:text-slate-300">{operatorPreview.employee_no} / {operatorPreview.department}</p></div>
              <div className="rounded-lg border border-slate-200 p-3 dark:border-slate-700"><p className="text-xs font-bold uppercase text-slate-500 dark:text-slate-300">WO yang sedang berjalan</p>{operatorPreview.work_orders.length ? <ul className="mt-2 max-h-36 space-y-1 overflow-y-auto text-sm text-slate-700 dark:text-slate-200">{operatorPreview.work_orders.map((order) => <li key={order.id}>{order.order_number}{order.lot_no ? ` / ${order.lot_no}` : ""}</li>)}</ul> : <p className="mt-2 text-sm text-slate-500">Tidak ada WO yang sedang berjalan pada group ini.</p>}<p className="mt-2 text-xs text-slate-400">Daftar WO dapat berubah sebelum konfirmasi.</p></div>
            </div> : null}
            <div className="mt-5 flex justify-end gap-3"><button type="button" disabled={busy} className="h-10 rounded-lg border border-slate-300 px-4 text-sm font-bold text-slate-600 dark:border-slate-700 dark:text-slate-200" onClick={() => { setAddOperatorOpen(false); setOperatorCardUid(""); setOperatorPreview(null); setVerifiedOperatorCode(""); setOperatorError(""); }}>Cancel</button><button type="button" disabled={busy || !operatorPreview} onClick={() => void confirmAddOperator()} className="h-10 rounded-lg bg-[#0799c9] px-5 text-sm font-bold text-white disabled:cursor-not-allowed disabled:opacity-50">Confirm</button></div>
          </div>
        </div>
      ) : null}
      {operatorPendingRemove ? (
        <div className="fixed inset-0 z-[100010] flex items-center justify-center bg-slate-950/50 px-4">
          <div className="w-full max-w-md rounded-lg bg-white p-5 shadow-xl dark:bg-slate-900">
            <h2 className="text-lg font-black text-slate-900 dark:text-white">Anda yakin?</h2>
            <p className="mt-2 text-sm text-slate-600 dark:text-slate-300">
              Yakin untuk remove <span className="font-bold">{operatorPendingRemove.full_name}</span> dari daftar Operator Aktif?
            </p>
            <p className="mt-2 text-xs text-slate-400 dark:text-slate-300">
              {operatorPendingRemove.employee_no} / {operatorPendingRemove.shift_name || "-"} / {operatorPendingRemove.shift_type || "-"}
            </p>
            <div className="mt-5 grid grid-cols-2 gap-3">
              <button
                className="h-10 rounded-md bg-rose-600 text-xs font-bold text-white hover:bg-rose-700 disabled:bg-rose-900 disabled:text-rose-50 disabled:opacity-100"
                disabled={busy}
                onClick={() => void removeOperator(operatorPendingRemove.id)}
                type="button"
              >
                Ya, Remove
              </button>
              <button
                className="h-10 rounded-md border border-slate-200 text-xs font-bold text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-200"
                disabled={busy}
                onClick={() => setOperatorPendingRemove(null)}
                type="button"
              >
                Batal
              </button>
            </div>
          </div>
        </div>
      ) : null}

      {remainingModalOpen ? (
        <div className="fixed inset-0 z-[100010] flex items-center justify-center bg-slate-950/50 px-4">
          <form className="w-full max-w-md rounded-lg bg-white p-5 shadow-xl dark:bg-slate-900" onSubmit={(event) => void submitRemaining(event)}>
            <h2 className="text-lg font-black text-slate-900 dark:text-white">Remaining</h2>
            <p className="mt-2 text-sm text-slate-600 dark:text-slate-300">Masukkan alasan work order menjadi remaining.</p>
            <label className="mt-5 block"><span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Reason</span>
              <textarea autoFocus required className="mt-2 min-h-28 w-full rounded-md border border-slate-200 bg-white px-3 py-2 text-sm text-slate-800 dark:border-slate-600 dark:bg-slate-950 dark:text-slate-50" value={remainingReason} onChange={(event) => setRemainingReason(event.target.value)} placeholder="Masukkan alasan remaining" />
            </label>
            <div className="mt-5 grid grid-cols-2 gap-3">
              <button className="h-10 rounded-md bg-orange-600 text-xs font-bold text-white hover:bg-orange-700 disabled:opacity-50" disabled={busy} type="submit">Submit</button>
              <button className="h-10 rounded-md border border-slate-200 text-xs font-bold text-slate-700 dark:text-slate-200" disabled={busy} type="button" onClick={() => { setRemainingModalOpen(false); setRemainingReason(""); }}>Batal</button>
            </div>
          </form>
        </div>
      ) : null}
      {cancelFinishModalOpen ? (
        <div className="fixed inset-0 z-[100010] flex items-center justify-center bg-slate-950/50 px-4">
          <form className="w-full max-w-md rounded-lg bg-white p-5 shadow-xl dark:bg-slate-900" onSubmit={(event) => void submitCancelFinish(event)}>
            <h2 className="text-lg font-black text-slate-900 dark:text-white">Cancel Finish</h2>
            <p className="mt-2 text-sm text-slate-600 dark:text-slate-300">Masukkan alasan sebelum membatalkan finish order.</p>
            <label className="mt-5 block">
              <span className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Reason</span>
              <textarea
                autoFocus
                className="mt-2 min-h-28 w-full rounded-md border border-slate-200 bg-white px-3 py-2 text-sm text-slate-800 placeholder:text-slate-400 outline-none focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 dark:border-slate-600 dark:bg-slate-950 dark:text-slate-50 dark:placeholder:text-slate-500"
                onChange={(event) => setCancelFinishReason(event.target.value)}
                placeholder="Silahkan input alasan cancel"
                value={cancelFinishReason}
              />
            </label>
            <div className="mt-5 grid grid-cols-2 gap-3">
              <button
                className="h-10 rounded-md bg-rose-600 text-xs font-bold text-white hover:bg-rose-700 disabled:bg-rose-900 disabled:text-rose-50 disabled:opacity-100"
                disabled={busy}
                type="submit"
              >
                Submit
              </button>
              <button
                className="h-10 rounded-md border border-slate-200 text-xs font-bold text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-200"
                disabled={busy}
                onClick={() => {
                  setCancelFinishModalOpen(false);
                  setCancelFinishReason("");
                }}
                type="button"
              >
                Batal
              </button>
            </div>
          </form>
        </div>
      ) : null}

      {shiftPromptKey ? (
        <div className="fixed inset-0 z-[100010] flex items-center justify-center bg-slate-950/50 px-4">
          <div className="w-full max-w-md rounded-lg bg-white p-5 shadow-xl dark:bg-slate-900">
            {!confirmRemoveShiftOperators ? (
              <>
                <h2 className="text-lg font-black text-slate-900 dark:text-white">Waktu shift sudah berganti</h2>
                <p className="mt-2 text-sm text-slate-600 dark:text-slate-300">
                  Current shift: <span className="font-bold">{shiftText(activeSummary)}</span>. Apakah ingin mempertahankan daftar operator yang sedang aktif?
                </p>
                <div className="mt-5 grid grid-cols-2 gap-3">
                  <button className="h-10 rounded-md bg-[#0799c9] text-xs font-bold text-white hover:bg-[#087ea4]" onClick={keepShiftOperators} type="button">
                    Pertahankan Operator
                  </button>
                  <button className="h-10 rounded-md border border-rose-200 text-xs font-bold text-rose-600 hover:bg-rose-50 dark:border-rose-500/40 dark:text-rose-300" onClick={() => setConfirmRemoveShiftOperators(true)} type="button">
                    Remove Operator
                  </button>
                </div>
              </>
            ) : (
              <>
                <h2 className="text-lg font-black text-slate-900 dark:text-white">Anda yakin?</h2>
                <p className="mt-2 text-sm text-slate-600 dark:text-slate-300">Semua operator aktif akan dihapus dari daftar aktif. Riwayat operator pada WO yang sudah berjalan tetap tersimpan.</p>
                <div className="mt-5 grid grid-cols-2 gap-3">
                  <button className="h-10 rounded-md bg-rose-600 text-xs font-bold text-white hover:bg-rose-700 disabled:bg-rose-900 disabled:text-rose-50 disabled:opacity-100" disabled={busy} onClick={() => void removeAllShiftOperators()} type="button">
                    Ya, Remove
                  </button>
                  <button
                    className="h-10 rounded-md border border-slate-200 text-xs font-bold text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-200"
                    disabled={busy}
                    onClick={() => {
                      setConfirmRemoveShiftOperators(false);
                      if (shiftPromptKey === "manual-remove-active-operators") {
                        setShiftPromptKey(null);
                      }
                    }}
                    type="button"
                  >
                    Batal
                  </button>
                </div>
              </>
            )}
          </div>
        </div>
      ) : null}

      <div className="flex flex-col gap-4 border-l-4 border-[#0799c9] py-1 pl-4">
        <div className="min-w-0">
          <p className="text-xs font-bold uppercase tracking-[0.2em] text-[#0799c9]">Operation</p>
          <h1 className="mt-2 text-2xl font-bold leading-tight tracking-tight text-slate-900 dark:text-white">Workstation</h1>
        </div>
      </div>

      <section className="overflow-hidden rounded-2xl border border-slate-300 bg-white shadow-sm dark:border-slate-700 dark:bg-slate-900">
        <div className="flex items-center gap-3 border-b border-slate-200 bg-slate-50 px-5 py-4 dark:border-slate-700 dark:bg-slate-800/50 sm:px-6">
          <span className="flex h-10 w-10 shrink-0 items-center justify-center text-cyan-700 dark:text-cyan-400" aria-hidden="true"><svg className="h-5 w-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round"><path d="M4 7V4h3m10 0h3v3M4 17v3h3m10 0h3v-3M4 12h16" /></svg></span>
          <div><h2 className="text-sm font-bold text-slate-900 dark:text-white">Workstation Operations</h2>
          <p className="mt-1 text-xs text-slate-500 dark:text-slate-400">Choose a line, area and group, then scan the lot.</p></div>
        </div>
        <div className="grid gap-6 p-5 sm:p-6 lg:grid-cols-2 lg:gap-8">
          <div className="order-2 grid content-start gap-4 sm:grid-cols-3 lg:border-l lg:border-slate-100 lg:pl-8 dark:lg:border-slate-800">
            <div>
              <label htmlFor="production-line" className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Line</label>
              <select id="production-line" className={`${inputClass} mt-2`} disabled={busy} value={selectedLineId} onChange={(event) => { clearAreaSelection(); setSelectedLineId(event.target.value); }}>
                <option value="">Select Line</option>
                {lines.map((line) => <option key={line.id} value={line.id}>{line.name}</option>)}
                {areaMasters.some((area) => !area.parent_line_id) && <option value="unassigned">Line belum diisi</option>}
              </select>
            </div>
            <div>
              <label htmlFor="production-area" className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Area</label>
              <select id="production-area" className={`${inputClass} mt-2`} disabled={!selectedLineId || availableAreas.length === 0 || busy} value={selectedAreaMasterId} onChange={(event) => { const areaId = event.target.value; try { window.localStorage.setItem(workstationAreaStorageKey, areaId); } catch { /* Storage may be unavailable. */ } setOrdersPage(1); setSelectedAreaMasterId(areaId); setSelectedGroupId(""); setActiveSummary(null); setGroupActivationError(""); setGroupLoading(false); setGroups([]); setGroupsError(false); setGroupsLoading(Boolean(areaId)); }}>
                <option value="">{!selectedLineId ? "Pilih Line dahulu" : availableAreas.length ? "Select Area" : "Area belum tersedia"}</option>
                {availableAreas.map((area) => <option key={area.id} value={String(area.id)}>{area.line_name || area.line_no}</option>)}
              </select>
            </div>
            <div>
              <label htmlFor="production-group" className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Group</label>
              <select id="production-group" className={`${inputClass} mt-2`} value={selectedGroupId} onChange={(event) => { setOrdersPage(1); setActiveSummary(null); setGroupActivationError(""); setGroupLoading(Boolean(event.target.value)); setSelectedGroupId(event.target.value); }} disabled={!selectedAreaMasterId || groups.length === 0 || busy}>
                <option value="">{groupsLoading ? "Loading groups..." : groupsError && !groups.length ? "Failed to load groups" : groups.length ? "Select Group" : "No groups available"}</option>
                {groups.map((group) => <option key={group.id} value={String(group.id)}>{group.group_code}{group.group_name ? ` - ${group.group_name}` : ""}</option>)}
              </select>
            </div>
              <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs leading-5 text-slate-600 dark:text-slate-300 sm:col-span-3">
                <p>{!selectedAreaMasterId ? "Pilih Line dan Area untuk melihat group." : groupLoading ? "Loading group operators..." : groupsError ? "Gagal memuat daftar group. Coba muat ulang." : !groupsLoading && !groups.length ? "Tidak ada group aktif pada area ini." : "Operator aktif dan work order mengikuti group yang dipilih."}</p>
                <button type="button" disabled={!selectedAreaMasterId || groupsLoading} onClick={() => { setGroupsLoading(true); setGroupsRefreshKey((key) => key + 1); }} className="font-semibold text-cyan-700 hover:underline disabled:opacity-50 dark:text-cyan-300">Muat ulang group</button>
              </div>
              {groupActivationError ? <div role="alert" className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-xs text-rose-700 dark:border-rose-800 dark:bg-rose-950/30 dark:text-rose-300 sm:col-span-3"><p>{groupActivationError}</p><button type="button" className="mt-1 font-semibold underline" disabled={groupLoading} onClick={() => { setGroupLoading(true); setActivationRefreshKey((key) => key + 1); }}>Coba aktifkan lagi</button></div> : null}
          </div>
          <div className="contents">
          <form className="order-1" onSubmit={(event) => void scanOrderNumber(event)}>
            <label className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Lot No</label>
            <div className="mt-2 flex flex-col gap-2 sm:flex-row">
              <input
                autoFocus
                className={inputClass}
                enterKeyHint="done"
                onKeyDown={submitLotScanOnEnter}
                onChange={(event) => setOrderNumberCode(event.target.value)}
                placeholder="Scan / type Lot No"
                value={orderNumberCode}
              />
              <button className={scanButtonClass} disabled={busy} type="submit">Scan Lot</button>
            </div>
            <p className="mt-3 text-xs leading-5 text-slate-500 dark:text-slate-400">Scan or enter a lot number to find a work order.</p>
          </form>

          </div>
        </div>
            <div className="grid grid-cols-1 gap-3 border-t border-slate-200 bg-slate-50 p-4 dark:border-slate-700 dark:bg-slate-950/30 sm:grid-cols-3 sm:p-5">
              {[
                { label: "Active Orders", value: activeOrders.length, color: "border-sky-200 dark:border-sky-800", iconColor: "bg-sky-50 text-sky-600 dark:bg-sky-500/10 dark:text-sky-400", icon: "M8 4h8M8 3h8v3H8zM6 5H5a1 1 0 0 0-1 1v13a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V6a1 1 0 0 0-1-1h-1M8 11h8M8 15h8" },
                { label: "Running in Parallel", value: runningOrders.length, color: "border-blue-200 dark:border-blue-800", iconColor: "bg-blue-50 text-blue-600 dark:bg-blue-500/10 dark:text-blue-400", icon: "M4 7h11m-3-3 3 3-3 3M20 17H9m3-3-3 3 3 3" },
                { label: "Active Operators", value: activeOperators.length, color: "border-emerald-200 dark:border-emerald-800", iconColor: "bg-emerald-50 text-emerald-600 dark:bg-emerald-500/10 dark:text-emerald-400", icon: "M16 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2M10 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8ZM20 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75" },
              ].map((metric) => (
                <div key={metric.label} className={`flex items-start justify-between gap-4 rounded-xl border bg-white p-5 shadow-sm transition-shadow hover:shadow-md dark:bg-slate-900 sm:p-6 ${metric.color}`}>
                  <div>
                    <p className="text-sm font-semibold text-slate-500 dark:text-slate-400">{metric.label}</p>
                    <p className="mt-3 text-3xl font-bold tracking-tight text-slate-900 dark:text-white">{metric.value}</p>
                  </div>
                  <span className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-xl ${metric.iconColor}`} aria-hidden="true">
                    <svg className="h-5 w-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round"><path d={metric.icon} /></svg>
                  </span>
                </div>
              ))}
            </div>
      </section>

      <section className="rounded-2xl border border-slate-300 bg-white p-5 shadow-sm dark:border-slate-700 dark:bg-slate-900 sm:p-6">
        <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div>
            <h2 className="text-base font-bold text-slate-900 dark:text-white">Operator Aktif <span className="ml-1 rounded-full bg-cyan-50 px-2 py-0.5 text-xs font-semibold text-cyan-700 dark:bg-cyan-500/10 dark:text-cyan-300">{activeOperators.length}</span></h2>
            <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">Current shift: {shiftText(activeSummary)}</p>
          </div>
          <div className="flex flex-col gap-2 sm:flex-row">
          <button type="button" disabled={!canScanOperator || busy} onClick={() => { setOperatorCardUid(""); setOperatorPreview(null); setVerifiedOperatorCode(""); setOperatorError(""); setAddOperatorOpen(true); }} className="h-9 rounded-md bg-[#0799c9] px-4 text-xs font-bold text-white hover:bg-[#087ea4] disabled:cursor-not-allowed disabled:opacity-40">+ Add Operator</button>
          <button
            className="h-9 w-full rounded-md border border-rose-200 px-3 text-xs font-bold text-rose-600 hover:bg-rose-50 disabled:opacity-40 dark:border-rose-500/30 dark:text-rose-300 sm:w-auto"
            disabled={!activeOperators.length || busy}
            onClick={() => {
              setShiftPromptKey("manual-remove-active-operators");
              setConfirmRemoveShiftOperators(true);
            }}
            type="button"
          >
            Remove All
          </button>
          </div>
        </div>
        <div className="mt-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
          {activeOperators.length ? activeOperators.map((operator) => (
            <div className="rounded-xl border border-slate-300 bg-slate-50 p-4 dark:border-slate-600 dark:bg-slate-800" key={operator.id}>
              <div className="flex flex-col gap-3 min-[420px]:flex-row min-[420px]:items-start min-[420px]:justify-between">
                <div className="min-w-0">
                  <p className="truncate text-sm font-bold text-slate-900 dark:text-white">{operator.full_name}</p>
                  <p className="mt-1 text-xs text-slate-500 dark:text-slate-300">{operator.employee_no} / {operator.department}</p>
                  <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">{operator.shift_name || "-"} / {operator.shift_type || "-"}</p>
                </div>
                <button className="h-8 shrink-0 rounded-md border border-rose-200 px-2 text-xs font-bold text-rose-600 hover:bg-rose-50 disabled:opacity-40 dark:border-rose-500/30 dark:text-rose-300 min-[420px]:w-auto" disabled={busy} onClick={() => setOperatorPendingRemove(operator)} type="button">
                  Remove
                </button>
              </div>
            </div>
          )) : (
            <p className="rounded-xl border border-dashed border-slate-200 bg-slate-50 px-4 py-5 text-sm text-slate-500 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-300 sm:col-span-2 xl:col-span-4">No active operators.</p>
          )}
        </div>
      </section>

      <section className="overflow-hidden rounded-2xl border border-slate-300 bg-white shadow-sm dark:border-slate-700 dark:bg-slate-900">
        <div className="flex flex-col gap-3 border-b border-slate-100 px-4 py-4 dark:border-slate-800 sm:px-5 lg:flex-row lg:items-center lg:justify-between">
          <div>
            <h2 className="text-base font-bold text-slate-900 dark:text-white">Work Orders</h2>
            <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">Open work orders and orders finished today. Use date or search to find older orders.</p>
          </div>
          <div className="grid w-full gap-4 sm:grid-cols-2 xl:w-auto xl:grid-cols-[minmax(240px,300px)_minmax(220px,280px)_160px] xl:items-end">
            <div className="min-w-0">
              <p className="mb-2 text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Production Date</p>
              <ProductionDateFilter fullWidth showClear={Boolean(ordersDate || ordersDateRange.startDate || ordersDateRange.endDate)} date={ordersDate} mode={ordersDateMode} range={ordersDateRange} resetKey={ordersDateResetKey}
                onDateChange={(value) => { setOrdersDate(value); setOrdersPage(1); }}
                onModeChange={setOrdersDateMode}
                onRangeChange={(value) => { setOrdersDateRange(value); setOrdersPage(1); }}
                onClear={() => { setOrdersDate(""); setOrdersDateRange({ startDate: "", endDate: "" }); setOrdersDateResetKey((value) => value + 1); setOrdersPage(1); }} />
            </div>
            <label className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">
              Lot No / Order Number
              <div className="mt-2 flex gap-2">
                <input
                  className="h-11 w-full min-w-0 rounded-lg border border-gray-300 bg-white px-4 text-sm font-semibold text-gray-900 outline-none placeholder:text-slate-400 focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 dark:border-gray-700 dark:bg-gray-900 dark:text-slate-100 dark:placeholder:text-slate-500"
                  onChange={(event) => { setOrdersPage(1); setOrderNumberFilter(event.target.value); }}
                  placeholder="Scan / type Lot No or order number"
                  value={orderNumberFilter}
                />
                {orderNumberFilter ? (
                  <button
                    className="h-11 w-11 shrink-0 rounded-lg border border-slate-200 text-xs font-bold text-slate-500 hover:border-[#0799c9] hover:text-[#0799c9] dark:border-slate-700 dark:text-slate-300"
                    onClick={() => { setOrdersPage(1); setOrderNumberFilter(""); }}
                    type="button"
                    aria-label="Clear Lot No filter"
                  >
                    X
                  </button>
                ) : null}
              </div>
            </label>
            <label className="block text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">
              Status
              <select
                className="mt-2 h-11 w-full rounded-lg border border-gray-300 bg-white px-4 text-sm font-semibold text-gray-900 outline-none focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 dark:border-gray-700 dark:bg-gray-900 dark:text-slate-100"
                onChange={(event) => { setOrdersPage(1); setStatusFilter(event.target.value as ProductionWorkOrderStatus | "ALL"); }}
                value={statusFilter}
              >
                {statusOptions.map((status) => (
                  <option key={status} value={status}>{status === "ALL" ? "ALL STATUS" : status.replaceAll("_", " ")}</option>
                ))}
              </select>
            </label>
          </div>
        </div>
        <div className="flex items-center gap-2 px-5 pt-5 text-sm text-slate-600 dark:text-slate-300">
          <label htmlFor="work-orders-page-size">Show</label>
          <select id="work-orders-page-size" value={ordersPageSize} onChange={(event) => { setOrdersPageSize(Number(event.target.value)); setOrdersPage(1); }} className="h-9 rounded-md border border-slate-300 bg-white px-2 text-sm text-slate-700 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200">
            {[10, 25, 50, 100].map((size) => <option key={size} value={size}>{size}</option>)}
          </select>
          <span>rows</span>
        </div>
        <div className="hidden overflow-x-auto p-5 md:block">
          <table className="production-table workstation-orders-table w-full min-w-[760px] border-separate border-spacing-0 text-left">
            <thead className="text-[11px] uppercase tracking-wider text-white">
              <tr>
                <th className="rounded-l-lg bg-[#0799c9] px-5 py-3">Lot No / Order Number</th>
                <th className="bg-[#0799c9] px-4 py-3">Line</th>
                <th className="bg-[#0799c9] px-4 py-3">Operators</th>
                <th className="bg-[#0799c9] px-4 py-3">Status</th>
                <th className="rounded-r-lg bg-[#0799c9] px-5 py-3 text-right">Action</th>
              </tr>
            </thead>
            <tbody className="[&_td]:border-b [&_td]:border-slate-200 dark:[&_td]:border-slate-700">
              {pagedOrders.map((order) => {
                const selectedRow = selectedId === order.id;
                return (
                  <tr
                    aria-selected={selectedRow}
                    className={`cursor-pointer border-l-4 text-sm outline-none transition focus-visible:bg-cyan-100 dark:focus-visible:bg-cyan-500/20 ${selectedRow ? "border-l-[#0799c9] bg-cyan-100 dark:bg-cyan-500/20" : "border-l-transparent hover:bg-slate-50 dark:hover:bg-slate-800/50"}`}
                    key={order.id}
                    onClick={() => selectOrder(order.id)}
                    onKeyDown={(event) => selectOrderFromKeyboard(event, order.id)}
                    tabIndex={0}
                  >
                    <td className="px-5 py-4">
                      <p className="font-bold text-slate-900 dark:text-white">{order.lot_no || "-"}</p>
                      <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">{order.order_number}</p>
                    </td>
                    <td className="px-4 py-4 text-xs font-semibold text-slate-500 dark:text-slate-300">{order.line_code || "-"}</td>
                    <td className="px-4 py-4">
                      <span className="rounded-md bg-slate-100 px-2.5 py-1 text-xs font-bold text-slate-700 dark:bg-slate-800 dark:text-slate-200">
                        {order.operators?.length ?? 0} operator
                      </span>
                    </td>
                    <td className="px-4 py-4"><StatusBadge status={order.status} /></td>
                    <td className="px-5 py-4 text-right">
                      <div className="flex items-center justify-center gap-2">
                      <DetailActionButton onClick={(event) => { event.stopPropagation(); openDetail(order.id); }} />
                      <AdminDeleteButton label={`Work Order ${order.order_number}`} path={`/api/production/work-orders/${order.id}`} disabled={busy} confirmMessage={`Hapus Work Order ${order.order_number} (Lot ${order.lot_no || "-"})? Semua riwayat produksi, operator, remaining, data scan dan detail Lot untuk work order ini akan dihapus permanen. Pastikan ini adalah Lot testing.`} onDeleted={async () => { if (selectedId === order.id) { setDetailOpen(false); setSelectedId(null); } await load(); }} />
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          {!visibleOrders.length ? <p className="px-5 py-12 text-center text-sm text-slate-400 dark:text-slate-200">No work orders found for the selected status.</p> : null}
        </div>
        <div className="space-y-3 p-4 md:hidden">
          {pagedOrders.map((order) => {
            const selectedRow = selectedId === order.id;
            return (
              <article
                aria-selected={selectedRow}
                className={`rounded-lg border p-4 transition ${selectedRow ? "border-[#0799c9] bg-cyan-50 dark:bg-cyan-500/10" : "border-slate-200 bg-slate-50 dark:border-slate-800 dark:bg-slate-950"}`}
                key={order.id}
              >
                <button
                  className="block w-full text-left"
                  onClick={() => selectOrder(order.id)}
                  type="button"
                >
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <p className="break-words text-sm font-black text-slate-900 dark:text-white">{order.lot_no || "-"}</p>
                      <p className="mt-1 break-words text-xs font-semibold text-slate-400 dark:text-slate-300">{order.order_number}</p>
                    </div>
                    <StatusBadge status={order.status} />
                  </div>
                  <dl className="mt-4 grid grid-cols-1 gap-3 text-sm min-[420px]:grid-cols-2">
                    <div>
                      <dt className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Line</dt>
                      <dd className="mt-1 break-words font-semibold text-slate-700 dark:text-slate-200">{order.line_code || "-"}</dd>
                    </div>
                    <div>
                      <dt className="text-[11px] font-bold uppercase tracking-wider text-slate-400">Operators</dt>
                      <dd className="mt-1 font-semibold text-slate-700 dark:text-slate-200">{order.operators?.length ?? 0} operator</dd>
                    </div>
                  </dl>
                </button>
                <div className="mt-4 flex items-center gap-2"><DetailActionButton className="w-full" onClick={() => openDetail(order.id)} /><AdminDeleteButton label={`Work Order ${order.order_number}`} path={`/api/production/work-orders/${order.id}`} disabled={busy} confirmMessage={`Hapus Work Order ${order.order_number} (Lot ${order.lot_no || "-"})? Semua riwayat produksi, operator, remaining, data scan dan detail Lot untuk work order ini akan dihapus permanen. Pastikan ini adalah Lot testing.`} onDeleted={async () => { if (selectedId === order.id) { setDetailOpen(false); setSelectedId(null); } await load(); }} /></div>
              </article>
            );
          })}
          {!visibleOrders.length ? <p className="px-5 py-12 text-center text-sm text-slate-400 dark:text-slate-200">No work orders found for the selected status.</p> : null}
        </div>
        <div className="flex flex-col gap-3 border-t border-slate-100 px-5 py-4 text-sm text-slate-500 dark:border-slate-800 dark:text-slate-400 sm:flex-row sm:items-center sm:justify-between">
          <span>Showing {visibleOrders.length ? ordersStart + 1 : 0}–{Math.min(ordersStart + ordersPageSize, visibleOrders.length)} of {visibleOrders.length} work orders</span>
          <nav aria-label="Work orders pagination" className="flex items-center gap-2">
            <button type="button" disabled={currentOrdersPage === 1} onClick={() => setOrdersPage(currentOrdersPage - 1)} className="h-9 rounded-md border border-slate-200 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Previous</button>
            <span className="px-2 text-xs font-semibold" aria-live="polite">{currentOrdersPage} / {ordersTotalPages}</span>
            <button type="button" disabled={currentOrdersPage === ordersTotalPages} onClick={() => setOrdersPage(currentOrdersPage + 1)} className="h-9 rounded-md border border-slate-200 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40 dark:border-slate-700 dark:text-slate-200 dark:hover:bg-slate-800">Next</button>
          </nav>
        </div>
      </section>

      {detailOpen && selected ? (
        <div className="fixed inset-0 z-[100000] flex items-center justify-center bg-slate-950/50 p-3 sm:p-6">
          <section className="flex max-h-[calc(100dvh-1.5rem)] min-h-0 w-full max-w-6xl flex-col overflow-hidden rounded-lg border border-[#0799c9] bg-white shadow-xl dark:border-[#0799c9] dark:bg-slate-900 sm:max-h-[calc(100dvh-3rem)]">
            <div className="flex shrink-0 items-center justify-between gap-3 bg-[#0799c9] px-4 py-3 text-white">
              <div className="min-w-0">
                <h2 className="break-words text-sm font-bold text-white">Control {selected.order_number}</h2>
                <p className="mt-0.5 break-words text-xs font-semibold text-cyan-50">{selected.lot_no || "-"}</p>
              </div>
              <button className="flex h-10 w-10 shrink-0 items-center justify-center rounded-md text-sm font-bold text-white/80 hover:bg-white/15 hover:text-white" onClick={() => setDetailOpen(false)} type="button" aria-label="Close detail">
                X
              </button>
            </div>

            <div className="min-h-0 space-y-4 overflow-y-auto overscroll-contain p-4 sm:p-5">
            <div className={`rounded-md px-4 py-4 text-center ring-1 ring-inset ${statusStyles[selected.status]}`}>
              <p className="text-xl font-black uppercase sm:text-2xl">{statusText(selected.status)}</p>
            </div>

            <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-[1.25fr_1fr]">
            <div className="rounded-md border border-slate-200 p-4 dark:border-slate-700">
              <p className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Detail Work Order</p>
              <div className="mt-4 grid gap-4 text-sm sm:grid-cols-2 xl:grid-cols-3">
                <div>
                  <p className="text-xs text-slate-400 dark:text-slate-300">Order Number</p>
                  <p className="mt-1 font-black text-slate-900 dark:text-white">{selected.order_number}</p>
                </div>
                <div>
                  <p className="text-xs text-slate-400 dark:text-slate-300">Line</p>
                  <p className="mt-1 font-black text-slate-900 dark:text-white">{selected.line_code}</p>
                </div>
                <div>
                  <p className="text-xs text-slate-400 dark:text-slate-300">Area</p>
                  <p className="mt-1 font-black text-slate-900 dark:text-white">{selected.parent_line_name || "Line belum diisi"} / {selected.line_name || "-"}</p>
                </div>
                <div><p className="text-xs text-slate-400 dark:text-slate-300">Group</p><p className="mt-1 font-black text-slate-900 dark:text-white">{selected.group_code || "-"}</p></div>
                <div>
                  <p className="text-xs text-slate-400 dark:text-slate-300">Work Shift</p>
                  <p className="mt-1 font-black text-slate-900 dark:text-white">{[selected.work_shift_name, selected.work_shift_type].filter(Boolean).join(" / ") || "-"}</p>
                </div>
                <div>
                  <p className="text-xs text-slate-400 dark:text-slate-300">Total Operators</p>
                  <p className="mt-1 font-black text-slate-900 dark:text-white">{selectedOperators.length} operator</p>
                </div>
                <div>
                  <p className="text-xs text-slate-400 dark:text-slate-300">Actual</p>
                  <p className="mt-1 font-black text-slate-900 dark:text-white">{actualText(selected)}</p>
                </div>
              </div>
            </div>

            <div className="rounded-md border border-slate-200 p-4 dark:border-slate-700">
              <p className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Assigned Operators</p>
              <div className="mt-3 space-y-2">
                {selectedOperators.length ? selectedOperators.map((operator) => (
                  <div className="rounded-md bg-slate-50 px-3 py-2 dark:bg-slate-800" key={operator.id}>
                    <div className="flex items-center justify-between gap-3">
                      <p className="truncate text-sm font-black text-slate-900 dark:text-white">{operator.full_name}</p>
                      <span className="shrink-0 rounded-md bg-white px-2 py-1 text-[11px] font-bold text-[#087ea4] dark:bg-slate-900 dark:text-cyan-300">{operator.shift}</span>
                    </div>
                    <p className="mt-1 text-xs text-slate-500 dark:text-slate-300">{operator.employee_no} / {operator.department}</p>
                    <p className="mt-1 text-xs text-slate-400 dark:text-slate-300">Scan {formatDateTime(operator.scanned_at)}</p>
                  </div>
                )) : (
                  <p className="rounded-md bg-slate-50 px-3 py-4 text-sm font-semibold text-slate-400 dark:bg-slate-800 dark:text-slate-200">No assigned operators.</p>
                )}
              </div>
            </div>
          </div>

            <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-[1fr_1fr_1.2fr]">
          <div className="rounded-md border border-slate-200 p-4 dark:border-slate-700">
            <p className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Active Operator</p>
            <div className="mt-3 space-y-2">
              {activeOperators.length ? activeOperators.map((operator) => (
                <div className="flex items-center justify-between gap-3 rounded-md bg-slate-50 px-3 py-2 dark:bg-slate-800" key={operator.id}>
                  <div className="min-w-0">
                    <p className="truncate text-sm font-black text-slate-900 dark:text-white">{operator.full_name}</p>
                    <p className="mt-0.5 text-xs text-slate-500 dark:text-slate-300">{operator.employee_no} / {operator.shift_type || operator.operator_shift || "-"}</p>
                  </div>
                  <button
                    className="h-8 shrink-0 rounded-md border border-rose-200 px-2 text-xs font-bold text-rose-600 hover:bg-rose-50 disabled:opacity-40 dark:border-rose-500/30 dark:text-rose-300"
                    disabled={busy}
                    onClick={() => setOperatorPendingRemove(operator)}
                    type="button"
                  >
                    Remove
                  </button>
                </div>
              )) : (
                <p className="rounded-md bg-slate-50 px-3 py-4 text-sm font-semibold text-slate-400 dark:bg-slate-800 dark:text-slate-200">No active operators.</p>
              )}
            </div>
          </div>

          <div className="space-y-4">
          <div className="rounded-md border border-slate-200 p-4 dark:border-slate-700">
            <p className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Timestamp</p>
            <div className="mt-4 grid gap-3 text-sm">
              <div className="rounded-md bg-slate-50 px-3 py-2 dark:bg-slate-800">
                <p className="text-xs text-slate-400 dark:text-slate-300">Started</p>
                <p className="mt-1 font-black text-slate-900 dark:text-white">{formatDateTime(selected?.started_at)}</p>
              </div>
              <div className="rounded-md bg-slate-50 px-3 py-2 dark:bg-slate-800">
                <p className="text-xs text-slate-400 dark:text-slate-300">Finished</p>
                <p className="mt-1 font-black text-slate-900 dark:text-white">{formatDateTime(selected?.completed_at)}</p>
              </div>
            </div>
          </div>

          <div className="rounded-md border border-slate-200 p-4 dark:border-slate-700">
            <p className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Action</p>
            <div className="mt-4 grid grid-cols-2 gap-3">
              <button
                aria-disabled={!canStart || busy}
                className={`col-span-2 h-10 rounded-md border text-xs font-bold transition ${canStart ? "border-[#2563EB] bg-[#2563EB] text-white hover:bg-[#1D4ED8]" : "cursor-not-allowed border-slate-300 bg-slate-100 text-slate-400 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-500"} disabled:opacity-100`}
                disabled={busy}
                onClick={() => {
                  if (showBlockedAction(startBlockedReason())) return;
                  void action("start", { line_master_id: Number(selectedAreaMasterId), group_id: Number(selectedGroupId) }, "Start timestamp saved.");
                }}
                type="button"
              >
                {selected?.status === "REMAINING" ? "Resume Order" : "Start Order"}
              </button>
              <button
                aria-disabled={!canFinish || busy}
                className={`h-10 rounded-md border text-xs font-bold transition ${canFinish ? "border-[#16A34A] bg-[#16A34A] text-white hover:bg-[#15803D]" : "cursor-not-allowed border-slate-300 bg-slate-100 text-slate-400 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-500"} disabled:opacity-100`}
                disabled={busy}
                onClick={() => {
                  if (showBlockedAction(canFinish ? null : finishBlockedReason())) return;
                  void action("finish", undefined, "Finish timestamp saved.");
                }}
                type="button"
              >
                Finish
              </button>
              <button
                aria-disabled={!canCancelFinish || busy}
                className={`h-10 rounded-md border text-xs font-bold transition ${canCancelFinish ? "border-[#CBD5E1] bg-white text-[#475569] hover:bg-[#F8FAFC] dark:border-slate-600 dark:bg-slate-900 dark:text-slate-200 dark:hover:bg-slate-800" : "cursor-not-allowed border-slate-300 bg-slate-100 text-slate-400 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-500"} disabled:opacity-100`}
                disabled={busy}
                onClick={() => {
                  if (showBlockedAction(cancelFinishBlockedReason())) return;
                  setCancelFinishModalOpen(true);
                }}
                type="button"
              >
                Cancel Finish
              </button>
              <button className="col-span-2 h-10 rounded-md bg-orange-600 text-xs font-bold text-white hover:bg-orange-700 disabled:cursor-not-allowed disabled:bg-slate-100 disabled:text-slate-400" disabled={busy || !canFinish} onClick={() => setRemainingModalOpen(true)} type="button">Remaining</button>
            </div>
          </div>
          </div>

          <RemainsHistoryPanel key={`${selected.id}:${selected.updated_at}`} workOrderId={selected.id} />
            </div>
            </div>
          </section>
        </div>
      ) : null}
    </div>
  );
}
