import { apiGet, apiPost, apiPut, apiRequest } from "@/lib/api";
import type { AreaMaster, ProductionLine } from "../types";

export type GroupOperator = { id: number; full_name: string; employee_no: string; is_active: boolean };
export type Group = { parent_line_id?: number | null; parent_line_name?: string | null; id: number; group_code: string; group_name: string; area_master_id: number; area_name: string; workstation: string | null; is_active: boolean; members: { id: number; name: string; employee_no: string }[] };
export type GroupForm = { group_code: string; group_name: string; area_master_id: string; workstation: string; is_active: boolean; member_ids: number[] };

export async function loadGroupMaster() {
  const [groups, firstAreas, operators, lines] = await Promise.all([
    apiGet<Group[]>("/api/production/groups"),
    apiGet<AreaMaster[]>("/api/production/line-master?page=1&pageSize=100"),
    apiGet<GroupOperator[]>("/api/production/pic-cards"),
    apiGet<ProductionLine[]>("/api/production/production-lines"),
  ]);
  const areas = [...firstAreas];
  let lastPage = firstAreas;
  let page = 2;
  while (lastPage.length === 100) {
    lastPage = await apiGet<AreaMaster[]>(`/api/production/line-master?page=${page}&pageSize=100`);
    areas.push(...lastPage);
    page += 1;
  }
  return { groups, areas, lines, operators: operators.filter((operator) => operator.is_active) };
}

export async function saveGroup(form: GroupForm, id: number | null) {
  const body = { ...form, area_master_id: Number(form.area_master_id) };
  if (id !== null) return apiPut(`/api/production/groups/${id}`, body);
  return apiPost("/api/production/groups", body);
}

export function deleteGroup(id: number) {
  return apiRequest(`/api/production/groups/${id}`, { method: "DELETE" });
}
