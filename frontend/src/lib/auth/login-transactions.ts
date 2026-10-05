import "server-only";
import { createCipheriv, createDecipheriv, randomBytes } from "node:crypto";
import type { SessionRedis } from "./session-store";
import type { LoginTransaction } from "./oidc";
import { safeReturnTo } from "./csrf";

const SAVE = `if redis.call('EXISTS', KEYS[1]) == 1 then return 0 end
redis.call('SET', KEYS[1], ARGV[1], 'PXAT', ARGV[2]) return 1`;
const CONSUME = `local value = redis.call('GET', KEYS[1])
redis.call('DEL', KEYS[1]) return value`;
const LIMIT = `local count = tonumber(redis.call('GET', KEYS[1]) or '0')
if count >= 10 then return 0 end
local expires = tonumber(ARGV[1]) + 60000
if count > 0 then expires = tonumber(ARGV[1]) + redis.call('PTTL', KEYS[1]) end
redis.call('SET', KEYS[1], tostring(count + 1), 'PXAT', tostring(expires)) return 1`;
export interface LoginTransactions {
  save(transaction: LoginTransaction): Promise<string>;
  consume(handle: string): Promise<LoginTransaction | null>;
  allowLogin(): Promise<boolean>;
}
export class RedisLoginTransactions implements LoginTransactions {
  private readonly key: Buffer;
  constructor(
    private readonly redis: SessionRedis,
    private readonly realm: string,
    encryptionKey: string,
    private readonly now: () => number = Date.now,
  ) {
    if (!/^[\w-]+$/.test(realm) || !/^[a-f\d]{64}$/i.test(encryptionKey))
      throw new Error("Invalid login storage configuration");
    this.key = Buffer.from(encryptionKey, "hex");
  }
  private redisKey(handle: string) {
    return `auth:${this.realm}:login:${handle}`;
  }
  private async run(
    script: string,
    key: string,
    args: string[] = [],
  ): Promise<unknown> {
    try {
      return await this.redis.eval(script, { keys: [key], arguments: args });
    } catch {
      throw new Error("Authentication storage unavailable");
    }
  }
  async save(transaction: LoginTransaction): Promise<string> {
    for (let attempt = 0; attempt < 8; attempt++) {
      const handle = randomBytes(32).toString("base64url");
      const key = this.redisKey(handle);
      const iv = randomBytes(12);
      const cipher = createCipheriv("aes-256-gcm", this.key, iv);
      cipher.setAAD(Buffer.from(`login-v1:${key}`));
      const encrypted = Buffer.concat([
        cipher.update(JSON.stringify(transaction)),
        cipher.final(),
      ]);
      const payload = [
        "v1",
        iv.toString("base64url"),
        cipher.getAuthTag().toString("base64url"),
        encrypted.toString("base64url"),
      ].join(".");
      if (
        await this.run(SAVE, key, [
          payload,
          String(transaction.createdAt + 300_000),
        ])
      )
        return handle;
    }
    throw new Error("Authentication storage unavailable");
  }
  async consume(handle: string): Promise<LoginTransaction | null> {
    if (!/^[A-Za-z0-9_-]{43}$/.test(handle)) return null;
    const key = this.redisKey(handle);
    const raw = await this.run(CONSUME, key);
    if (typeof raw !== "string") return null;
    try {
      const [version, iv, tag, encrypted, extra] = raw.split(".");
      if (
        version !== "v1" ||
        extra !== undefined ||
        !iv ||
        !tag ||
        !encrypted ||
        Buffer.from(iv, "base64url").length !== 12 ||
        Buffer.from(tag, "base64url").length !== 16
      )
        return null;
      const decipher = createDecipheriv(
        "aes-256-gcm",
        this.key,
        Buffer.from(iv, "base64url"),
      );
      decipher.setAAD(Buffer.from(`login-v1:${key}`));
      decipher.setAuthTag(Buffer.from(tag, "base64url"));
      const tx: LoginTransaction = JSON.parse(
        Buffer.concat([
          decipher.update(Buffer.from(encrypted, "base64url")),
          decipher.final(),
        ]).toString(),
      );
      if (
        [tx.state, tx.nonce, tx.codeVerifier].some(
          (value) => typeof value !== "string" || !value,
        ) ||
        !Number.isSafeInteger(tx.createdAt) ||
        tx.createdAt > this.now() ||
        tx.createdAt + 300_000 <= this.now() ||
        typeof tx.returnTo !== "string" ||
        safeReturnTo(tx.returnTo) !== tx.returnTo
      )
        return null;
      return tx;
    } catch {
      return null;
    }
  }
  async allowLogin(): Promise<boolean> {
    // Request has no trusted peer IP and this deployment defines no forwarding
    // trust chain. All unidentified clients share ONE capped Redis partition.
    // Ten/minute for the entire realm trades availability for spoof resistance.
    return (
      Number(
        await this.run(LIMIT, `auth:${this.realm}:login-limit:unidentified`, [
          String(this.now()),
        ]),
      ) === 1
    );
  }
}
