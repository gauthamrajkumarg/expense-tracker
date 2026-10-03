import { AppShell } from "@/components/shell/app-shell";
import { AccountMenu } from "@/components/auth/account-menu";
export default function Home() {
  return <AppShell accountControls={<AccountMenu />} />;
}
