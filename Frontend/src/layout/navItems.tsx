import React from "react";

function MenuIcon({ children }: { children: React.ReactNode }) {
  return <svg width="24" height="24" className="block h-6 w-6 shrink-0" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{children}</svg>;
}

export type NavSubItem = {
  name: string;
  path: string;
  pageKey: string;
  pro?: boolean;
  new?: boolean;
};

export type NavItem = {
  name: string;
  icon: React.ReactNode;
  pageKey?: string;
  path?: string;
  subItems?: NavSubItem[];
};

export const navItems: NavItem[] = [
  {
    icon: <MenuIcon><rect x="3" y="3" width="7" height="7" rx="1.5" /><rect x="14" y="3" width="7" height="7" rx="1.5" /><rect x="3" y="14" width="7" height="7" rx="1.5" /><rect x="14" y="14" width="7" height="7" rx="1.5" /></MenuIcon>,
    name: "Dashboard",
    pageKey: "dashboard",
    path: "/",
  },
  {
    icon: (
      <MenuIcon>
        <rect x="3" y="4" width="18" height="12" rx="2" />
        <path d="M12 16v4M8 20h8M7 8h4M7 11h7" />
      </MenuIcon>
    ),
    name: "Workstation",
    pageKey: "production_control",
    path: "/production-control",
  },
  {
    icon: <MenuIcon><ellipse cx="12" cy="5" rx="8" ry="3" /><path d="M4 5v7c0 1.7 3.6 3 8 3s8-1.3 8-3V5M4 12v7c0 1.7 3.6 3 8 3s8-1.3 8-3v-7" /></MenuIcon>,
    name: "Master Data",
    subItems: [
      { name: "Shift", pageKey: "shift_master", path: "/shift-master" },
      { name: "Line", pageKey: "line_master", path: "/production-lines" },
      { name: "Area", pageKey: "line_master", path: "/line-master" },
      { name: "Group", pageKey: "group_master", path: "/group-master" },
      { name: "Operator List", pageKey: "operator_list", path: "/pic-cards" },
      { name: "Users", pageKey: "users", path: "/users" },
      { name: "Role Access", pageKey: "role_access", path: "/role-access" },
    ],
  },
  {
    icon: <MenuIcon><rect x="4" y="3" width="16" height="18" rx="2" /><path d="M8 8h8M8 12h2l1.5-2 2 4 1.5-2H17M8 17h8" /></MenuIcon>,
    name: "Activity Log",
    pageKey: "activity_log",
    path: "/log",
  },
  {
    icon: <MenuIcon><path d="M4 12a8 8 0 1 0 2.3-5.7L4 8.5" /><path d="M4 4v4.5h4.5M12 8v4.5l3 2" /></MenuIcon>,
    name: "Production History",
    subItems: [
      { name: "Production Activity", pageKey: "production_activity", path: "/production-history" },
      { name: "Work Order History", pageKey: "production_history", path: "/cutting-lists" },
      { name: "Remaining History", pageKey: "remaining_history", path: "/remaining-history" },
    ],
  },
  {
    icon: <MenuIcon><path d="M4 7h10m4 0h2M4 17h2m4 0h10" /><circle cx="16" cy="7" r="2" /><circle cx="8" cy="17" r="2" /></MenuIcon>,
    name: "Setting",
    pageKey: "setting",
    path: "/production-setting",
  },
];
