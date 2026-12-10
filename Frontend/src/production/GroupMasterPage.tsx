"use client";

import PaginatedTable from "./PaginatedTable";

import UpdateActionButton from "./UpdateActionButton";
import AdminDeleteButton from "./AdminDeleteButton";

import { FormEvent, useCallback, useEffect, useState } from "react";
import type { AreaMaster, ProductionLine } from "./types";
import { loadGroupMaster, saveGroup, type Group, type GroupForm, type GroupOperator } from "./groups/groupService";

const empty: GroupForm = { group_code: "", group_name: "", area_master_id: "", workstation: "", is_active: true, member_ids: [] };
const input = "mt-2 h-11 w-full rounded-lg border border-slate-300 bg-white px-3 text-sm text-slate-900 dark:border-slate-700 dark:bg-slate-950 dark:text-white";

export default function GroupMasterPage() {
  const [lines, setLines] = useState<ProductionLine[]>([]);
  const [lineFilter, setLineFilter] = useState("");
  const [listLineFilter, setListLineFilter] = useState("");
  const [listAreaFilter, setListAreaFilter] = useState("");
  const [groups, setGroups] = useState<Group[]>([]);
  const [areas, setAreas] = useState<AreaMaster[]>([]);
  const [operators, setOperators] = useState<GroupOperator[]>([]);
  const [form, setForm] = useState<GroupForm>(empty);
  const [operatorSearch, setOperatorSearch] = useState("");
  const [operatorGroupFilter, setOperatorGroupFilter] = useState("");
  const [editing, setEditing] = useState<number | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const load = useCallback(async () => {
    try {
      const data = await loadGroupMaster();
      setLines(data.lines); setGroups(data.groups); setAreas(data.areas); setOperators(data.operators);
      setOperatorGroupFilter((current) => !current || data.groups.some((group) => String(group.id) === current) ? current : "");
    } catch (err) { setError(err instanceof Error ? err.message : "Failed to load group master."); }
  }, []);
  useEffect(() => { void load(); }, [load]);
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setError("");
    try {
      await saveGroup(form, editing);
      setForm(empty); setEditing(null); await load();
    } catch (err) { setError(err instanceof Error ? err.message : "Failed to save group."); } finally { setBusy(false); }
  }
  const selectedGroup = groups.find((group) => String(group.id) === operatorGroupFilter);
  const listAreas = areas.filter((area) => !listLineFilter || (listLineFilter === "unassigned" ? area.parent_line_id == null : String(area.parent_line_id) === listLineFilter));
  const filteredGroups = groups.filter((group) => (!listLineFilter || (listLineFilter === "unassigned" ? group.parent_line_id == null : String(group.parent_line_id) === listLineFilter)) && (!listAreaFilter || String(group.area_master_id) === listAreaFilter));
  const filteredOperators = operators.filter((operator) =>
    `${operator.employee_no} ${operator.full_name}`.toLowerCase().includes(operatorSearch.trim().toLowerCase()) &&
    (!operatorGroupFilter || selectedGroup?.members.some((member) => member.id === operator.id))
  );

  return <div className="space-y-6"><div><p className="text-xs font-bold uppercase tracking-[0.2em] text-[#0799c9]">Master Data</p><h1 className="mt-2 text-2xl font-black text-slate-900 dark:text-white">Group Master</h1></div>
    {error && <p className="rounded-lg bg-rose-50 p-4 text-sm text-rose-700" role="alert">{error}</p>}
    <form onSubmit={(event) => void save(event)} className="space-y-4 rounded-lg border border-slate-200 bg-white p-5 shadow-sm dark:border-slate-800 dark:bg-slate-900">
      <h2 className="font-bold text-slate-900 dark:text-white">{editing ? "Edit Group" : "Add Group"}</h2>
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <label className="text-xs font-bold text-slate-600 dark:text-slate-300">Group Code<input required maxLength={50} className={input} value={form.group_code} onChange={(e) => setForm({ ...form, group_code: e.target.value })} /></label>
        <label className="text-xs font-bold text-slate-600 dark:text-slate-300">Group Name <span className="font-normal text-slate-400">(optional)</span><input maxLength={150} className={input} value={form.group_name} onChange={(e) => setForm({ ...form, group_name: e.target.value })} /></label>
        <label className="text-xs font-bold text-slate-600 dark:text-slate-300">Line<select className={input} value={lineFilter} onChange={(e) => { setLineFilter(e.target.value); setForm({ ...form, area_master_id: "" }); }}><option value="">All Lines</option><option value="unassigned">Line belum diisi</option>{lines.map((line) => <option key={line.id} value={line.id}>{line.name}</option>)}</select></label>
        <label className="text-xs font-bold text-slate-600 dark:text-slate-300">Area<select required className={input} value={form.area_master_id} onChange={(e) => setForm({ ...form, area_master_id: e.target.value })}><option value="">Select area</option>{areas.filter((area) => (area.is_active || String(area.id) === form.area_master_id) && (!lineFilter || (lineFilter === "unassigned" ? !area.parent_line_id : String(area.parent_line_id) === lineFilter))).map((area) => <option value={area.id} key={area.id}>{area.parent_line_name || "Line belum diisi"} / {area.line_name || area.line_no}</option>)}</select></label>
        <label className="text-xs font-bold text-slate-600 dark:text-slate-300">Workstation <span className="font-normal text-slate-400">(optional)</span><input maxLength={150} className={input} value={form.workstation} onChange={(e) => setForm({ ...form, workstation: e.target.value })} /></label>
      </div>
      <div className="rounded-xl border border-slate-200 bg-slate-50/70 p-4 dark:border-slate-700 dark:bg-slate-950/30">
        <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div>
            <div className="flex items-center gap-2"><p className="text-sm font-bold text-slate-800 dark:text-white">Default Operators</p><span className="rounded-full bg-cyan-100 px-2 py-0.5 text-[11px] font-bold text-cyan-700 dark:bg-cyan-500/15 dark:text-cyan-300">{form.member_ids.length} selected</span></div>
            <p className="mt-1 text-xs text-slate-500 dark:text-slate-400">Select the default members for this group.</p>
          </div>
          <div className="flex w-full flex-col gap-2 sm:w-auto sm:flex-row">
          <select aria-label="Filter operators by group" className="h-10 w-full rounded-lg border border-slate-300 bg-white px-3 text-sm text-slate-900 outline-none focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 dark:border-slate-700 dark:bg-slate-900 dark:text-white sm:w-64" value={operatorGroupFilter} onChange={(event) => setOperatorGroupFilter(event.target.value)}>
            <option value="">All Groups</option>
            {groups.map((group) => <option key={group.id} value={group.id}>{group.group_code}{group.group_name ? ` - ${group.group_name}` : ""} ({group.area_name}){group.is_active ? "" : " - Inactive"}</option>)}
          </select>
          <div className="relative w-full sm:w-64">
            <svg className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="m16 16 4 4" /></svg>
            <input id="group-operator-search" aria-label="Search operators by name or employee number" type="search" className="h-10 w-full rounded-lg border border-slate-300 bg-white pl-9 pr-3 text-sm text-slate-900 outline-none focus:border-[#0799c9] focus:ring-2 focus:ring-cyan-500/10 dark:border-slate-700 dark:bg-slate-900 dark:text-white" value={operatorSearch} onChange={(e) => setOperatorSearch(e.target.value)} placeholder="Search name or employee no" />
          </div>
          </div>
        </div>
        <div className="mt-4 grid max-h-64 gap-2 overflow-auto sm:grid-cols-2 xl:grid-cols-3">
          {filteredOperators.map((operator) => {
            const selected = form.member_ids.includes(operator.id);
            return <label key={operator.id} className={`flex cursor-pointer items-center gap-3 rounded-lg border px-3 py-2.5 transition ${selected ? "border-cyan-300 bg-cyan-50 dark:border-cyan-700 dark:bg-cyan-950/40" : "border-slate-200 bg-white hover:border-cyan-200 dark:border-slate-700 dark:bg-slate-900 dark:hover:border-cyan-700"}`}>
              <input className="h-4 w-4 shrink-0 rounded border-slate-300 text-[#0799c9] focus:ring-[#0799c9]" type="checkbox" checked={selected} onChange={(e) => setForm({ ...form, member_ids: e.target.checked ? [...form.member_ids, operator.id] : form.member_ids.filter((id) => id !== operator.id) })} />
              <span className="min-w-0"><span className="block truncate text-sm font-semibold text-slate-800 dark:text-slate-100">{operator.full_name}</span><span className="block truncate text-xs text-slate-500 dark:text-slate-400">{operator.employee_no}</span></span>
            </label>;
          })}
          {!filteredOperators.length && <p className="col-span-full rounded-lg bg-white px-4 py-6 text-center text-sm text-slate-400 dark:bg-slate-900">No operators found.</p>}
        </div>
      </div>
      <div className="flex gap-3"><button disabled={busy} className="rounded-lg bg-[#0799c9] px-5 py-2.5 text-sm font-bold text-white disabled:opacity-50" type="submit">{editing ? "Save Changes" : "Add Group"}</button>{editing && <button type="button" onClick={() => { setEditing(null); setForm(empty); }} className="rounded-lg border px-5 py-2.5 text-sm dark:text-white">Cancel</button>}</div>
    </form>
    <div className="overflow-x-auto rounded-lg border border-slate-200 bg-white p-5 dark:border-slate-800 dark:bg-slate-900">
      <PaginatedTable toolbar={<div className="grid w-full max-w-2xl gap-4 sm:grid-cols-2">
        <label className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Filter Line<select className={input} value={listLineFilter} onChange={(event) => { setListLineFilter(event.target.value); setListAreaFilter(""); }}><option value="">Semua Line</option><option value="unassigned">Line belum diisi</option>{lines.map(line => <option key={line.id} value={line.id}>{line.name}</option>)}</select></label>
        <label className="text-xs font-bold uppercase tracking-wider text-slate-500 dark:text-slate-300">Filter Area<select className={input} value={listAreaFilter} onChange={(event) => setListAreaFilter(event.target.value)}><option value="">Semua Area</option>{listAreas.map(area => <option key={area.id} value={area.id}>{area.parent_line_name || "Line belum diisi"} / {area.line_name || area.line_no}</option>)}</select></label>
      </div>}><table className="production-table w-full min-w-[700px] border-separate border-spacing-0 text-left text-sm"><thead className="bg-[#0799c9] text-xs uppercase text-white"><tr>{["Code", "Group", "Line", "Area", "Workstation", "Operators", "Status", "Action"].map((label, i) => <th key={i} className="px-4 py-4 text-center first:rounded-tl-[4px] last:rounded-tr-[4px]">{label}</th>)}</tr></thead><tbody className="[&_td]:border-b [&_td]:border-slate-200 dark:[&_td]:border-slate-700">{filteredGroups.map((group) => <tr key={group.id} className="text-slate-700 dark:text-slate-200"><td className="px-4 py-4">{group.group_code}</td><td className="px-4 py-4">{group.group_name}</td><td className="px-4 py-4">{group.parent_line_name || "Line belum diisi"}</td><td className="px-4 py-4">{group.area_name}</td><td className="px-4 py-4">{group.workstation || "-"}</td><td className="px-4 py-4">{group.members.map((member) => member.name).join(", ") || "-"}</td><td className="px-4 py-4">{group.is_active ? "Active" : "Inactive"}</td><td className="px-4 py-4"><div className="flex items-center justify-center gap-2"><UpdateActionButton disabled={busy} label={`Update ${group.group_code}`} onClick={() => { setEditing(group.id); setLineFilter(group.parent_line_id?.toString() ?? "unassigned"); setForm({ group_code: group.group_code, group_name: group.group_name, area_master_id: String(group.area_master_id), workstation: group.workstation || "", is_active: group.is_active, member_ids: group.members.map((member) => member.id) }); window.scrollTo({ top: 0, behavior: "smooth" }); }} /><AdminDeleteButton label={`Group ${group.group_code}`} path={`/api/production/groups/${group.id}`} onDeleted={load} disabled={busy} /></div></td></tr>)}</tbody></table></PaginatedTable>
      {!filteredGroups.length && <p className="px-5 py-8 text-center text-sm text-slate-400 dark:text-slate-200">Tidak ada group untuk filter yang dipilih.</p>}
    </div>
  </div>;
}
