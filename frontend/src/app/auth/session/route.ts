import { authSession } from "../../../lib/auth/handlers";
export const runtime = "nodejs";
export const dynamic = "force-dynamic";
export const GET = (request: Request) => authSession(request, process.env);
