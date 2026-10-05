export class SafeRequestError extends Error {
  constructor(public readonly status = 0) {
    super("API request could not be completed.");
  }
}

// The deadline covers body consumption too; native fetch cancellation alone does
// not settle every platform transport, so the promise is independently bounded.
export async function bounded<T>(
  operation: (signal: AbortSignal) => Promise<T>,
  timeout: number,
  parent?: AbortSignal | null,
): Promise<T> {
  const controller = new AbortController();
  let rejectWait!: (error: Error) => void;
  const wait = new Promise<never>((_, reject) => {
    rejectWait = reject;
  });
  const cancel = () => {
    controller.abort();
    rejectWait(new SafeRequestError());
  };
  const timer = setTimeout(cancel, timeout);
  parent?.addEventListener("abort", cancel, { once: true });
  if (parent?.aborted) cancel();
  try {
    return await Promise.race([
      Promise.resolve().then(() => operation(controller.signal)),
      wait,
    ]);
  } finally {
    clearTimeout(timer);
    parent?.removeEventListener("abort", cancel);
    controller.abort();
  }
}

export function validCredential(value: unknown): value is string {
  return (
    typeof value === "string" &&
    value.length > 0 &&
    value.length <= 16384 &&
    /^[A-Za-z0-9._~-]+$/.test(value)
  );
}

export async function readJson(
  response: Response,
): Promise<Record<string, unknown>> {
  const body = await response.text();
  if (body.length > 65536) throw new SafeRequestError();
  const value: unknown = JSON.parse(body);
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new SafeRequestError();
  return value as Record<string, unknown>;
}
