// Private same-owner resource/operation pointers only: never files or row data.
export type Recovery = {
  kind: "upload" | "draft" | "confirm" | "job" | "retry";
  resourceId: string;
  operationId?: string;
  version?: number | string;
  accountId?: string;
  sourceId?: string;
};
const key = (owner: string) => `expense-tracker:import-pointer:${owner}`;
const uuid = /^[\da-f]{8}(-[\da-f]{4}){3}-[\da-f]{12}$/i;
export function readRecovery(owner: string): Recovery | null {
  const raw = sessionStorage.getItem(key(owner));
  if (!raw) return null;
  const value = JSON.parse(raw) as Recovery;
  if (
    !value ||
    !["upload", "draft", "confirm", "job", "retry"].includes(value.kind) ||
    !uuid.test(value.resourceId) ||
    (value.operationId !== undefined && !uuid.test(value.operationId)) ||
    (value.version !== undefined && !/^\d+$/.test(String(value.version))) ||
    (["upload", "confirm", "retry"].includes(value.kind) && !value.operationId)
  )
    throw new Error("Recovery pointer unavailable");
  return {
    kind: value.kind,
    resourceId: value.resourceId,
    operationId: value.operationId,
    version: value.version,
    accountId: value.accountId,
    sourceId: value.sourceId,
  };
}
export function retainRecovery(owner: string, value: Recovery) {
  sessionStorage.setItem(key(owner), JSON.stringify(value));
}
export function clearRecovery(owner: string) {
  sessionStorage.removeItem(key(owner));
}
