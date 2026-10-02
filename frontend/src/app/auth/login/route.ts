import { authLogin } from "../../../lib/auth/handlers";
export const runtime = "nodejs";
export const dynamic = "force-dynamic";
export const GET = (request: Request) => authLogin(request, process.env);
