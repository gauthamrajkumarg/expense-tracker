import { act, render, screen } from "@testing-library/react";
import { beforeEach, afterEach, expect, it, vi } from "vitest";
import { installImports, job } from "./test-fixtures";
import { ImportJobStatus } from "./import-job-status";
beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});
it("bounds GET polling and stops on terminal state without taking outside focus", async () => {
  let count = 0;
  installImports(async (request) => {
    if (new URL(request.url).pathname.includes("/jobs/")) {
      count++;
      return Response.json({
        ...job,
        state: count === 3 ? "completed" : "running",
      });
    }
  });
  const update = vi.fn();
  render(
    <>
      <button>Outside work</button>
      <ImportJobStatus
        job={{ ...job, state: "pending" }}
        onUpdate={update}
        onError={vi.fn()}
        onRetry={vi.fn()}
        busy={false}
      />
    </>,
  );
  screen.getByRole("button", { name: "Outside work" }).focus();
  await act(() => vi.advanceTimersByTimeAsync(30_000));
  expect(count).toBe(3);
  expect(update.mock.calls.at(-1)?.[0].state).toBe("completed");
  expect(screen.getByRole("button", { name: "Outside work" })).toHaveFocus();
});
it("stops at 12 requests and exposes an explicit progress refresh", async () => {
  let count = 0;
  installImports(async () => {
    count++;
    return Response.json({ ...job, state: "running" });
  });
  render(
    <ImportJobStatus
      job={{ ...job, state: "running" }}
      onUpdate={vi.fn()}
      onError={vi.fn()}
      onRetry={vi.fn()}
      busy={false}
    />,
  );
  await act(() => vi.advanceTimersByTimeAsync(300_000));
  expect(count).toBe(12);
  expect(
    screen.getByRole("button", { name: "Check progress again" }),
  ).toBeVisible();
});
it("stops at 401 and aborts polling on unmount", async () => {
  let count = 0;
  installImports(async () => {
    count++;
    return Response.json({ status: 401 }, { status: 401 });
  });
  const onError = vi.fn();
  const view = render(
    <ImportJobStatus
      job={{ ...job, state: "running" }}
      onUpdate={vi.fn()}
      onError={onError}
      onRetry={vi.fn()}
      busy={false}
    />,
  );
  await act(() => vi.advanceTimersByTimeAsync(60_000));
  expect(count).toBe(1);
  expect(onError.mock.calls[0][0].status).toBe(401);
  view.unmount();
  await act(() => vi.advanceTimersByTimeAsync(60_000));
  expect(count).toBe(1);
});
it("aborts an in-flight GET and ignores its late result after unmount", async () => {
  let signal: AbortSignal | undefined;
  let resolve!: (response: Response) => void;
  installImports(async (request) => {
    signal = request.signal;
    return new Promise((done) => {
      resolve = done;
    });
  });
  const update = vi.fn();
  const view = render(
    <ImportJobStatus
      job={{ ...job, state: "running" }}
      onUpdate={update}
      onError={vi.fn()}
      onRetry={vi.fn()}
      busy={false}
    />,
  );
  await act(() => vi.advanceTimersByTimeAsync(1000));
  view.unmount();
  expect(signal?.aborted).toBe(true);
  await act(async () => resolve(Response.json(job)));
  expect(update).not.toHaveBeenCalled();
});
