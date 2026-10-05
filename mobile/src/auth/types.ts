import type { AuthConfig } from "../config/auth";
export interface Discovery {
  authorizationEndpoint: string;
  tokenEndpoint: string;
  endSessionEndpoint: string;
}
export interface BrowserRequest {
  state: string;
  codeVerifier?: string;
  codeChallenge?: string;
  codeChallengeMethod?: string;
  prompt(): Promise<{ type: string; url?: string }>;
  cancel(): void;
}
export interface BrowserAdapter {
  createRequest(
    options: {
      clientId: string;
      redirectUri: string;
      responseType: "code";
      usePKCE: true;
      codeChallengeMethod: "S256";
      scopes: string[];
    },
    discovery: Discovery,
  ): Promise<BrowserRequest>;
}
export interface CredentialStore {
  get(): Promise<string | null>;
  set(value: string): Promise<void>;
  remove(): Promise<void>;
}
export interface AuthSnapshot {
  signedIn: boolean;
  ready: boolean;
}
export interface AuthDependencies {
  storage: CredentialStore;
  browser: BrowserAdapter;
  network: typeof fetch;
  now(): number;
}
export interface AuthSession {
  initialize(): Promise<void>;
  signIn(): Promise<void>;
  signOut(): Promise<void>;
  signOutAll(): Promise<void>;
  getAccessToken(): Promise<string | null>;
  apiFetch(path: string, init?: RequestInit): Promise<Response>;
  getSnapshot(): AuthSnapshot;
  subscribe(listener: () => void): () => void;
}
export type SessionFactory = (
  config: AuthConfig,
  dependencies: AuthDependencies,
) => AuthSession;
