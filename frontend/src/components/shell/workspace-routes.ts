import {
  Download,
  FileUp,
  LayoutDashboard,
  List,
  Settings2,
  Tags,
  UserRound,
  WalletCards,
  Repeat2,
  type LucideIcon,
} from "lucide-react";

export type WorkspacePermission = "authenticated";

export type WorkspaceRoute = {
  path: string;
  label: string;
  breadcrumbs: readonly string[];
  permission: WorkspacePermission;
  Icon: LucideIcon;
};

export const workspaceRoutes = [
  {
    path: "/dashboard",
    label: "Dashboard",
    breadcrumbs: ["Home", "Dashboard"],
    permission: "authenticated",
    Icon: LayoutDashboard,
  },
  {
    path: "/transactions",
    label: "Transactions",
    breadcrumbs: ["Home", "Transactions"],
    permission: "authenticated",
    Icon: List,
  },
  {
    path: "/imports",
    label: "Imports",
    breadcrumbs: ["Home", "Imports"],
    permission: "authenticated",
    Icon: FileUp,
  },
  {
    path: "/accounts",
    label: "Accounts",
    breadcrumbs: ["Home", "Accounts"],
    permission: "authenticated",
    Icon: WalletCards,
  },
  {
    path: "/categories",
    label: "Categories",
    breadcrumbs: ["Home", "Categories"],
    permission: "authenticated",
    Icon: Tags,
  },
  {
    path: "/recurring",
    label: "Recurring",
    breadcrumbs: ["Home", "Recurring"],
    permission: "authenticated",
    Icon: Repeat2,
  },
  {
    path: "/rules",
    label: "Rules",
    breadcrumbs: ["Home", "Rules"],
    permission: "authenticated",
    Icon: Settings2,
  },
  {
    path: "/exports",
    label: "Exports",
    breadcrumbs: ["Home", "Exports"],
    permission: "authenticated",
    Icon: Download,
  },
  {
    path: "/settings/profile",
    label: "Profile",
    breadcrumbs: ["Home", "Settings", "Profile"],
    permission: "authenticated",
    Icon: UserRound,
  },
] as const satisfies readonly WorkspaceRoute[];

export function findWorkspaceRoute(pathname: string): WorkspaceRoute | null {
  return workspaceRoutes.find((route) => route.path === pathname) ?? null;
}
