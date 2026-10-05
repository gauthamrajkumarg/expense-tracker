import "server-only";
import { randomBytes } from "node:crypto";
import { createClient } from "redis";
import { readAuthConfig } from "../../config/server";
import {
  decryptSession,
  encryptSession,
  isAuthSession,
} from "./session-crypto";
import type { AuthSession, SessionStore } from "./types";

const DAY = 86_400_000;
const INACTIVITY = 7 * DAY;
const ABSOLUTE = 30 * DAY;
const IDENTIFIER = /^[A-Za-z0-9_-]{43}$/;

export interface SessionRedis {
  get(key: string): Promise<string | null>;
  eval(
    script: string,
    options: { keys: string[]; arguments: string[] },
  ): Promise<unknown>;
}

// All mutations are single Lua operations on the approved standalone Redis.
// CAS compares the authenticated ciphertext, including the version and tokens,
// so both a new refresh and deletion invalidate any pending stale write.
const CREATE = `
  if redis.call('EXISTS', KEYS[1]) == 1 then return 0 end
  redis.call('SET', KEYS[1], ARGV[1], 'PXAT', ARGV[2])
  redis.call('SADD', KEYS[2], ARGV[3])
  if redis.call('PTTL', KEYS[2]) == -1 then
    redis.call('PEXPIREAT', KEYS[2], ARGV[4])
  else
    redis.call('PEXPIREAT', KEYS[2], ARGV[4], 'GT')
  end
  return 1
`;
const UPDATE = `
  local current = redis.call('GET', KEYS[1])
  if not current or current ~= ARGV[1] then return 0 end
  if #KEYS > 1 and redis.call('GET', KEYS[2]) ~= ARGV[4] then return 0 end
  redis.call('SET', KEYS[1], ARGV[2], 'PXAT', ARGV[3])
  return 1
`;
const REFRESH_CLAIM = `
  if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
  if redis.call('EXISTS', KEYS[2]) == 1 then return 0 end
  redis.call('SET', KEYS[2], ARGV[2], 'PXAT', ARGV[3]) return 1
`;
const REFRESH_RELEASE = `
  if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
  redis.call('DEL', KEYS[1]) return 1
`;
const DELETE_VERSION = `
  local current = redis.call('GET', KEYS[1])
  if not current or current ~= ARGV[1] then return 0 end
  if redis.call('GET', KEYS[3]) ~= ARGV[3] then return 0 end
  redis.call('DEL', KEYS[1])
  redis.call('SREM', KEYS[2], ARGV[2])
  redis.call('DEL', KEYS[3]) return 1
`;
const ROTATE = `
  local current = redis.call('GET', KEYS[1])
  if not current or current ~= ARGV[1] then return 0 end
  if redis.call('EXISTS', KEYS[2]) == 1 then return 0 end
  redis.call('SET', KEYS[2], ARGV[2], 'PXAT', ARGV[3])
  redis.call('DEL', KEYS[1])
  redis.call('SREM', KEYS[3], ARGV[4])
  redis.call('SADD', KEYS[3], ARGV[5])
  if redis.call('PTTL', KEYS[3]) == -1 then
    redis.call('PEXPIREAT', KEYS[3], ARGV[6])
  else
    redis.call('PEXPIREAT', KEYS[3], ARGV[6], 'GT')
  end
  return 1
`;
const DELETE = `
  local current = redis.call('GET', KEYS[1])
  if not current or current ~= ARGV[1] then return 0 end
  redis.call('DEL', KEYS[1])
  if #KEYS > 1 then redis.call('SREM', KEYS[2], ARGV[2]) end
  return 1
`;
const DELETE_ALL = `
  local sessions = redis.call('SMEMBERS', KEYS[1])
  for _, session in ipairs(sessions) do
    redis.call('DEL', ARGV[1] .. session)
  end
  redis.call('DEL', KEYS[1])
  return #sessions
`;

export class SessionConflictError extends Error {
  constructor() {
    super("Session changed or expired");
    this.name = "SessionConflictError";
  }
}

interface StoreOptions {
  realm: string;
  encryptionKey: string;
  now?: () => number;
}

export class RedisSessionStore implements SessionStore {
  private readonly now: () => number;
  constructor(
    private readonly redis: SessionRedis,
    private readonly options: StoreOptions,
  ) {
    if (!/^[\w-]+$/.test(options.realm))
      throw new Error("Invalid session identity");
    if (!/^[a-f\d]{64}$/i.test(options.encryptionKey))
      throw new Error("Invalid SESSION_ENCRYPTION_KEY");
    this.now = options.now ?? Date.now;
  }
  private sessionKey(id: string): string {
    return `auth:${this.options.realm}:session:${id}`;
  }
  private userKey(subject: string): string {
    return `auth:${this.options.realm}:user:${subject}:sessions`;
  }
  private refreshKey(id: string): string {
    return `${this.sessionKey(id)}:refresh`;
  }
  private validate(session: AuthSession): void {
    if (
      !isAuthSession(session) ||
      session.realm !== this.options.realm ||
      !session.subject.trim()
    ) {
      throw new Error("Invalid session identity or contents");
    }
  }
  private expiresAt(session: AuthSession): number {
    return Math.min(session.lastSeenAt + INACTIVITY, session.absoluteExpiresAt);
  }
  private async get(id: string): Promise<string | null> {
    try {
      return await this.redis.get(this.sessionKey(id));
    } catch {
      throw new Error("Session storage unavailable");
    }
  }
  private async run(
    script: string,
    keys: string[],
    args: string[],
  ): Promise<number> {
    try {
      return Number(await this.redis.eval(script, { keys, arguments: args }));
    } catch {
      throw new Error("Session storage unavailable");
    }
  }
  private decode(raw: string, id: string): AuthSession | null {
    const session = decryptSession(
      raw,
      this.options.encryptionKey,
      this.sessionKey(id),
    );
    if (
      !session ||
      session.realm !== this.options.realm ||
      session.lastSeenAt < session.createdAt ||
      session.absoluteExpiresAt > session.createdAt + ABSOLUTE ||
      this.expiresAt(session) <= this.now()
    )
      return null;
    return session;
  }
  async create(session: AuthSession): Promise<string> {
    this.validate(session);
    const now = this.now();
    const record = {
      ...session,
      version: 1,
      createdAt: now,
      lastSeenAt: now,
      absoluteExpiresAt: now + ABSOLUTE,
    };
    for (let attempt = 0; attempt < 8; attempt++) {
      const id = randomBytes(32).toString("base64url");
      if (
        await this.run(
          CREATE,
          [this.sessionKey(id), this.userKey(record.subject)],
          [
            encryptSession(
              record,
              this.options.encryptionKey,
              this.sessionKey(id),
            ),
            String(this.expiresAt(record)),
            id,
            String(record.absoluteExpiresAt),
          ],
        )
      )
        return id;
    }
    throw new Error("Session storage unavailable");
  }
  async read(id: string): Promise<AuthSession | null> {
    if (!IDENTIFIER.test(id)) return null;
    for (let attempt = 0; attempt < 8; attempt++) {
      const raw = await this.get(id);
      if (!raw) return null;
      const session = this.decode(raw, id);
      if (!session) {
        await this.run(DELETE, [this.sessionKey(id)], [raw, id]);
        return null;
      }
      const record = {
        ...session,
        lastSeenAt: Math.max(session.lastSeenAt, this.now()),
      };
      if (
        await this.run(
          UPDATE,
          [this.sessionKey(id)],
          [
            raw,
            encryptSession(
              record,
              this.options.encryptionKey,
              this.sessionKey(id),
            ),
            String(this.expiresAt(record)),
          ],
        )
      )
        return record;
    }
    // Heavy contention must fail closed, rather than return a stale token.
    throw new SessionConflictError();
  }
  private async replacement(
    id: string,
    expectedVersion: number,
    session: AuthSession,
  ): Promise<{ raw: string; record: AuthSession }> {
    this.validate(session);
    if (
      !IDENTIFIER.test(id) ||
      !Number.isSafeInteger(expectedVersion) ||
      expectedVersion < 1
    )
      throw new SessionConflictError();
    const raw = await this.get(id);
    const current = raw && this.decode(raw, id);
    if (!raw || !current || current.version !== expectedVersion)
      throw new SessionConflictError();
    if (
      session.realm !== current.realm ||
      session.issuer !== current.issuer ||
      session.subject !== current.subject
    )
      throw new Error("Cannot change session identity");
    return {
      raw,
      record: {
        ...session,
        version: current.version + 1,
        createdAt: current.createdAt,
        absoluteExpiresAt: current.absoluteExpiresAt,
        lastSeenAt: Math.max(current.lastSeenAt, this.now()),
      },
    };
  }
  async update(
    id: string,
    expectedVersion: number,
    session: AuthSession,
    refreshOwner?: string,
  ): Promise<AuthSession> {
    if (refreshOwner !== undefined && !IDENTIFIER.test(refreshOwner))
      throw new SessionConflictError();
    const { raw, record } = await this.replacement(
      id,
      expectedVersion,
      session,
    );
    if (
      !(await this.run(
        UPDATE,
        refreshOwner
          ? [this.sessionKey(id), this.refreshKey(id)]
          : [this.sessionKey(id)],
        [
          raw,
          encryptSession(
            record,
            this.options.encryptionKey,
            this.sessionKey(id),
          ),
          String(this.expiresAt(record)),
          ...(refreshOwner ? [refreshOwner] : []),
        ],
      ))
    )
      throw new SessionConflictError();
    return record;
  }
  async acquireRefresh(
    id: string,
    expectedVersion: number,
  ): Promise<string | null> {
    if (
      !IDENTIFIER.test(id) ||
      !Number.isSafeInteger(expectedVersion) ||
      expectedVersion < 1
    )
      return null;
    const raw = await this.get(id);
    const current = raw && this.decode(raw, id);
    if (!raw || !current || current.version !== expectedVersion) return null;
    const owner = randomBytes(32).toString("base64url");
    return (await this.run(
      REFRESH_CLAIM,
      [this.sessionKey(id), this.refreshKey(id)],
      [
        raw,
        owner,
        String(Math.min(this.now() + 30_000, this.expiresAt(current))),
      ],
    ))
      ? owner
      : null;
  }
  async releaseRefresh(id: string, owner: string): Promise<void> {
    if (!IDENTIFIER.test(id) || !IDENTIFIER.test(owner)) return;
    await this.run(REFRESH_RELEASE, [this.refreshKey(id)], [owner]);
  }
  async deleteIfVersion(
    id: string,
    expectedVersion: number,
    owner: string,
  ): Promise<boolean> {
    if (!IDENTIFIER.test(id) || !IDENTIFIER.test(owner)) return false;
    const raw = await this.get(id);
    const current = raw && this.decode(raw, id);
    if (!raw || !current || current.version !== expectedVersion) return false;
    return Boolean(
      await this.run(
        DELETE_VERSION,
        [
          this.sessionKey(id),
          this.userKey(current.subject),
          this.refreshKey(id),
        ],
        [raw, id, owner],
      ),
    );
  }
  async rotate(
    id: string,
    expectedVersion: number,
    session: AuthSession,
  ): Promise<string> {
    const { raw, record } = await this.replacement(
      id,
      expectedVersion,
      session,
    );
    const nextId = randomBytes(32).toString("base64url");
    if (
      !(await this.run(
        ROTATE,
        [
          this.sessionKey(id),
          this.sessionKey(nextId),
          this.userKey(record.subject),
        ],
        [
          raw,
          encryptSession(
            record,
            this.options.encryptionKey,
            this.sessionKey(nextId),
          ),
          String(this.expiresAt(record)),
          id,
          nextId,
          String(record.absoluteExpiresAt),
        ],
      ))
    )
      throw new SessionConflictError();
    return nextId;
  }
  async delete(id: string): Promise<void> {
    if (!IDENTIFIER.test(id)) return;
    // Retry a concurrent touch/refresh so explicit logout completes deletion.
    for (let attempt = 0; attempt < 8; attempt++) {
      const raw = await this.get(id);
      if (!raw) return;
      const session = decryptSession(
        raw,
        this.options.encryptionKey,
        this.sessionKey(id),
      );
      const keys = [this.sessionKey(id)];
      if (session?.realm === this.options.realm)
        keys.push(this.userKey(session.subject));
      if (await this.run(DELETE, keys, [raw, id])) return;
    }
    throw new SessionConflictError();
  }
  async deleteAllForUser(realm: string, subject: string): Promise<void> {
    if (realm !== this.options.realm || !subject.trim())
      throw new Error("Invalid session identity");
    await this.run(
      DELETE_ALL,
      [this.userKey(subject)],
      [`auth:${realm}:session:`],
    );
  }
}

export function createAuthRedis(env: NodeJS.ProcessEnv): SessionRedis {
  const config = readAuthConfig(env);
  const client = createClient({
    url: config.redisUrl,
    disableOfflineQueue: true,
    socket: { connectTimeout: 5_000, reconnectStrategy: false },
  });
  // node-redis requires an error listener. Raw connection errors can contain secrets.
  client.on("error", () => {});
  let connecting: Promise<unknown> | undefined;
  const connect = async () => {
    // connectTimeout covers TCP only. Destroy also rejects pending HELLO/AUTH
    // and client metadata commands, settling the shared initialization promise.
    const deadline = setTimeout(() => client.destroy(), 5_000);
    try {
      await client.connect();
    } finally {
      clearTimeout(deadline);
    }
  };
  const connected = async () => {
    if (!client.isReady) {
      connecting ??= connect().finally(() => {
        connecting = undefined;
      });
      await connecting;
    }
    return client;
  };
  return {
    get: async (key) =>
      (await connected()).withAbortSignal(AbortSignal.timeout(5_000)).get(key),
    eval: async (script, options) =>
      (await connected())
        .withAbortSignal(AbortSignal.timeout(5_000))
        .eval(script, options),
  };
}

export function createSessionStore(env: NodeJS.ProcessEnv): SessionStore {
  const config = readAuthConfig(env);
  return new RedisSessionStore(createAuthRedis(env), {
    realm: config.realm,
    encryptionKey: config.encryptionKey,
  });
}
