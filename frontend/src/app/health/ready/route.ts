import { checkAuthReadiness } from "../../../lib/auth/readiness";
export const dynamic = "force-dynamic";
export const runtime = "nodejs";
export async function GET(request: Request) {
  const ready = await checkAuthReadiness(
    process.env,
    undefined,
    undefined,
    request.signal,
  );
  return Response.json(
    { status: ready ? "ready" : "unavailable" },
    {
      status: ready ? 200 : 503,
      headers: { "cache-control": "no-store" },
    },
  );
}
