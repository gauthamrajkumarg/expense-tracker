"use client";

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import {
  LedgerError,
  ledgerApi,
  type Account,
  type Category,
  type Profile,
} from "@/features/onboarding/adapter";

type WorkspaceData = {
  profile: Profile;
  accounts: Account[];
  categories: Category[];
};

export type WorkspaceState = WorkspaceData & {
  revision: number;
  incrementRevision: () => void;
  setProfile: (profile: Profile) => void;
  setAccounts: (accounts: Account[]) => void;
  addAccount: (account: Account) => void;
  updateAccount: (account: Account) => void;
  refreshCategories: () => Promise<void>;
};

type WorkspaceContextValue = {
  data: WorkspaceData | null;
  error: LedgerError | null;
  loading: boolean;
  refresh: () => Promise<void>;
  workspace: WorkspaceState | null;
};

const WorkspaceContext = createContext<WorkspaceContextValue | null>(null);

async function loadWorkspaceData(): Promise<WorkspaceData> {
  const [profile, accounts, categories] = await Promise.all([
    ledgerApi.profile(),
    ledgerApi.accounts(true),
    ledgerApi.categories(),
  ]);
  return { profile, accounts, categories };
}

export function WorkspaceProvider({ children }: { children: ReactNode }) {
  const [data, setData] = useState<WorkspaceData | null>(null);
  const [error, setError] = useState<LedgerError | null>(null);
  const [loading, setLoading] = useState(true);
  const [revision, setRevision] = useState(0);

  const refresh = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setData(await loadWorkspaceData());
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    let live = true;
    loadWorkspaceData()
      .then((loaded) => {
        if (live) setData(loaded);
      })
      .catch((error) => {
        if (live) setError(error as LedgerError);
      })
      .finally(() => {
        if (live) setLoading(false);
      });
    return () => {
      live = false;
    };
  }, []);

  const workspace = useMemo<WorkspaceState | null>(() => {
    if (!data) return null;
    return {
      ...data,
      revision,
      incrementRevision: () => setRevision((value) => value + 1),
      setProfile: (profile) =>
        setData((current) => (current ? { ...current, profile } : current)),
      setAccounts: (accounts) =>
        setData((current) => (current ? { ...current, accounts } : current)),
      addAccount: (account) =>
        setData((current) =>
          current
            ? { ...current, accounts: [...current.accounts, account] }
            : current,
        ),
      updateAccount: (account) =>
        setData((current) =>
          current
            ? {
                ...current,
                accounts: current.accounts.map((item) =>
                  item.id === account.id ? account : item,
                ),
              }
            : current,
        ),
      refreshCategories: async () => {
        const categories = await ledgerApi.categories();
        setData((current) => (current ? { ...current, categories } : current));
      },
    };
  }, [data, revision]);

  return (
    <WorkspaceContext.Provider
      value={{ data, error, loading, refresh, workspace }}
    >
      {children}
    </WorkspaceContext.Provider>
  );
}

export function useWorkspaceBoundary() {
  const value = useContext(WorkspaceContext);
  if (!value) throw new Error("WorkspaceProvider is required");
  return value;
}

export function useWorkspace(): WorkspaceState {
  const { workspace } = useWorkspaceBoundary();
  if (!workspace) throw new Error("Workspace is not ready");
  return workspace;
}
