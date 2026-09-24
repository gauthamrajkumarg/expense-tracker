"use client";
import { Moon, Sun } from "lucide-react";
import { useTheme } from "./theme-provider";
import { Button } from "@/components/ui/button";
export function ThemeToggle() {
  const { resolvedTheme, mounted, setTheme } = useTheme();
  const dark = mounted && resolvedTheme === "dark";
  return (
    <Button
      variant="ghost"
      size="icon"
      aria-label={
        mounted
          ? dark
            ? "Use light theme"
            : "Use dark theme"
          : "Change color theme"
      }
      disabled={!mounted}
      onClick={() => setTheme(dark ? "light" : "dark")}
    >
      {dark ? <Sun aria-hidden="true" /> : <Moon aria-hidden="true" />}
    </Button>
  );
}
