export interface AuthSession {
  version: number;
  realm: string;
  issuer: string;
  subject: string;
  accessToken: string;
  refreshToken: string;
  idToken: string;
  // All timestamps are Unix milliseconds.
  accessTokenExpiresAt: number;
  createdAt: number;
  lastSeenAt: number;
  absoluteExpiresAt: number;
}

export interface SessionStore {
  create(session: AuthSession): Promise<string>;
  read(sessionId: string): Promise<AuthSession | null>;
  update(
    sessionId: string,
    expectedVersion: number,
    session: AuthSession,
    refreshOwner?: string,
  ): Promise<AuthSession>;
  acquireRefresh(
    sessionId: string,
    expectedVersion: number,
  ): Promise<string | null>;
  releaseRefresh(sessionId: string, owner: string): Promise<void>;
  deleteIfVersion(
    sessionId: string,
    expectedVersion: number,
    owner: string,
  ): Promise<boolean>;
  rotate(
    sessionId: string,
    expectedVersion: number,
    session: AuthSession,
  ): Promise<string>;
  delete(sessionId: string): Promise<void>;
  deleteAllForUser(realm: string, subject: string): Promise<void>;
}
