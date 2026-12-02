import type { Metadata } from "next";
import ProductionControlPage from "@/production/ProductionControlPage";

export const metadata: Metadata = { title: "Workstation | PT YKK AP Indonesia" };

export default function Page() {
  return <ProductionControlPage />;
}
