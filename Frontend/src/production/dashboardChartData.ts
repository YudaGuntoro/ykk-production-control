import type { ProductionDashboardShiftOutput } from "./types";

// Keep the chart readable and responsive for long date ranges while retaining all totals.
export function groupShiftOutputs(items: ProductionDashboardShiftOutput[]): { items: ProductionDashboardShiftOutput[]; daysPerBar: number } {
  if (items.length <= 45) return { items, daysPerBar: 1 };
  const daysPerBar = Math.ceil(items.length / 45);
  const grouped: ProductionDashboardShiftOutput[] = [];
  for (let i = 0; i < items.length; i += daysPerBar) {
    const slice = items.slice(i, i + daysPerBar);
    const first = slice[0];
    const last = slice[slice.length - 1];
    grouped.push({
      date: first.date,
      date_label: slice.length === 1 ? first.date_label : `${first.date_label} - ${last.date_label}`,
      shift_1_count: slice.reduce((sum, item) => sum + item.shift_1_count, 0),
      shift_2_count: slice.reduce((sum, item) => sum + item.shift_2_count, 0),
      shift_3_count: slice.reduce((sum, item) => sum + item.shift_3_count, 0),
      total_count: slice.reduce((sum, item) => sum + item.total_count, 0),
      shift_1_weight: slice.reduce((sum, item) => sum + item.shift_1_weight, 0),
      shift_2_weight: slice.reduce((sum, item) => sum + item.shift_2_weight, 0),
      shift_3_weight: slice.reduce((sum, item) => sum + item.shift_3_weight, 0),
      total_weight: slice.reduce((sum, item) => sum + item.total_weight, 0),
    });
  }
  return { items: grouped, daysPerBar };
}
