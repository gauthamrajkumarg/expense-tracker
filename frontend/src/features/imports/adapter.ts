import { apiClient } from "@/lib/api/client";
import type { components } from "@/lib/api/generated/schema";
import type { UploadRequest, PreviewRequest, OperationRequest } from "./types";
type S = components["schemas"];
export class ImportError extends Error {
  constructor(public status: number) {
    super(
      status === 401
        ? "Your session ended. Sign in again to continue."
        : status === 409
          ? "This information changed. Reload and review it before continuing."
          : status === 410
            ? "This draft or retry window expired. Start a new upload; previously accepted rows remain in your ledger."
            : status === 413
              ? "This statement or review is too large. Use a file up to 2 MiB and at most 5,000 records."
              : status === 429
                ? "Too many import requests. Wait a minute before trying again."
                : status === 400
                  ? "The server could not accept these values. Review the mapping, categories and row decisions."
                  : status === 404
                    ? "This import is unavailable for your account."
                    : "We could not establish the result of this request. Review the recovery options below.",
    );
  }
}
async function read<T>(
  request: Promise<{ data?: T; response: Response }>,
): Promise<T> {
  try {
    const result = await request;
    if (!result.response.ok) throw new ImportError(result.response.status);
    return result.data as T;
  } catch (error) {
    throw error instanceof ImportError ? error : new ImportError(0);
  }
}
const options = (signal?: AbortSignal) => ({
  cache: "no-store" as const,
  signal: signal
    ? AbortSignal.any([signal, AbortSignal.timeout(25_000)])
    : AbortSignal.timeout(25_000),
});
export const importApi = {
  sources: (accountId: string, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/imports/sources", {
        ...options(signal),
        params: { query: { accountId } },
      }),
    ),
  createSource: (body: S["ImportSourceRequest"]) =>
    read(apiClient.POST("/api/imports/sources", { ...options(), body })),
  updateSource: (body: S["ImportSourceRequest"]) =>
    read(
      apiClient.PATCH("/api/imports/sources/{id}", {
        ...options(),
        params: { path: { id: body.id } },
        body,
      }),
    ),
  deleteSource: (source: S["ImportSourceResponse"]) =>
    read(
      apiClient.DELETE("/api/imports/sources/{id}", {
        ...options(),
        params: { path: { id: source.id }, query: { version: source.version } },
      }),
    ),
  profiles: (sourceId: string, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/imports/sources/{sourceId}/profiles", {
        ...options(signal),
        params: { path: { sourceId } },
      }),
    ),
  createProfile: (body: S["ImportProfileRequest"]) =>
    read(
      apiClient.POST("/api/imports/sources/{sourceId}/profiles", {
        ...options(),
        params: { path: { sourceId: body.sourceId } },
        body,
      }),
    ),
  updateProfile: (body: S["ImportProfileRequest"]) =>
    read(
      apiClient.PATCH("/api/imports/profiles/{id}", {
        ...options(),
        params: { path: { id: body.id } },
        body,
      }),
    ),
  deleteProfile: (profile: S["ImportProfileResponse"]) =>
    read(
      apiClient.DELETE("/api/imports/profiles/{id}", {
        ...options(),
        params: {
          path: { id: profile.id },
          query: { sourceId: profile.sourceId, version: profile.version },
        },
      }),
    ),
  upload: (body: UploadRequest) =>
    read(apiClient.POST("/api/imports/uploads", { ...options(), body })),
  draft: (id: string, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/imports/drafts/{id}", {
        ...options(signal),
        params: { path: { id } },
      }),
    ),
  cancel: (draft: S["ImportDraftResponse"]) =>
    read(
      apiClient.DELETE("/api/imports/drafts/{id}", {
        ...options(),
        params: { path: { id: draft.id }, query: { version: draft.version } },
      }),
    ),
  preview: (id: string, body: PreviewRequest) =>
    read(
      apiClient.POST("/api/imports/drafts/{id}/preview", {
        ...options(),
        params: { path: { id } },
        body,
      }),
    ),
  rows: (id: string, cursor?: string, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/imports/drafts/{id}/rows", {
        ...options(signal),
        params: { path: { id }, query: { cursor, limit: 50 } },
      }),
    ),
  correct: (id: string, body: S["ImportCorrectionsRequest"]) =>
    read(
      apiClient.PATCH("/api/imports/drafts/{id}/rows", {
        ...options(),
        params: { path: { id } },
        body,
      }),
    ),
  confirm: (id: string, body: OperationRequest) =>
    read(
      apiClient.POST("/api/imports/drafts/{id}/confirm", {
        ...options(),
        params: { path: { id } },
        body,
      }),
    ),
  job: (id: string, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/imports/jobs/{id}", {
        ...options(signal),
        params: { path: { id } },
      }),
    ),
  results: (id: string, cursor?: string, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/imports/jobs/{id}/rows", {
        ...options(signal),
        params: { path: { id }, query: { cursor, limit: 50 } },
      }),
    ),
  retry: (id: string, body: OperationRequest) =>
    read(
      apiClient.POST("/api/imports/jobs/{id}/retry", {
        ...options(),
        params: { path: { id } },
        body,
      }),
    ),
};
