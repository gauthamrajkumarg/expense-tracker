import { authLogout } from "../../../lib/auth/handlers";
export const runtime = "nodejs";
export const dynamic = "force-dynamic";
export const POST = (request: Request) => authLogout(request, process.env);
