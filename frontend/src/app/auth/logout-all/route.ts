import { authLogoutAll } from "../../../lib/auth/handlers";
export const runtime = "nodejs";
export const dynamic = "force-dynamic";
export const POST = (request: Request) => authLogoutAll(request, process.env);
