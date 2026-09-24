"use client";
import {
  createContext,
  useContext,
  useEffect,
  useState,
  useSyncExternalStore,
} from "react";
import type { ResolvedTheme, Theme } from "@/lib/theme";
import { resolveTheme } from "@/lib/theme";
const STORAGE_KEY = "expense-tracker-theme";
const ThemeContext = createContext<{
  theme: Theme;
  resolvedTheme: ResolvedTheme;
  mounted: boolean;
  setTheme: (theme: Theme) => void;
} | null>(null);
const subscribeToHydration = () => () => undefined;
const getClientSnapshot = () => true;
const getServerSnapshot = () => false;
const getSystemPreference = () =>
  typeof window !== "undefined" &&
  typeof window.matchMedia === "function" &&
  window.matchMedia("(prefers-color-scheme: dark)").matches;

export function ThemeProvider({ children }: { children: React.ReactNode }) {
  const [theme, setThemeState] = useState<Theme>(() => {
    if (typeof window === "undefined") return "system";
    const saved = localStorage.getItem(STORAGE_KEY);
    return saved === "light" || saved === "dark" ? saved : "system";
  });
  const [systemPrefersDark, setSystemPrefersDark] =
    useState(getSystemPreference);
  const mounted = useSyncExternalStore(
    subscribeToHydration,
    getClientSnapshot,
    getServerSnapshot,
  );
  const resolvedTheme: ResolvedTheme =
    theme === "system" ? resolveTheme(null, systemPrefersDark) : theme;

  function apply(resolved: ResolvedTheme) {
    document.documentElement.classList.remove("light", "dark");
    document.documentElement.classList.add(resolved);
  }

  useEffect(() => {
    apply(resolvedTheme);
  }, [resolvedTheme]);

  useEffect(() => {
    if (theme !== "system" || typeof window.matchMedia !== "function") return;
    const mediaQuery = window.matchMedia("(prefers-color-scheme: dark)");
    const syncSystemPreference = () => setSystemPrefersDark(mediaQuery.matches);
    mediaQuery.addEventListener("change", syncSystemPreference);
    return () => mediaQuery.removeEventListener("change", syncSystemPreference);
  }, [theme]);

  function setTheme(next: Theme) {
    setThemeState(next);
    localStorage.setItem(STORAGE_KEY, next);
    apply(next === "system" ? resolveTheme(null, systemPrefersDark) : next);
  }
  return (
    <ThemeContext.Provider value={{ theme, resolvedTheme, mounted, setTheme }}>
      {children}
    </ThemeContext.Provider>
  );
}
export function useTheme() {
  const value = useContext(ThemeContext);
  if (!value) throw new Error("useTheme must be used within ThemeProvider");
  return value;
}
