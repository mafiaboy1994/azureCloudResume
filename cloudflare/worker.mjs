const publicApiPath = "/api/getResumeCounter";
const originApiPath = "/api/GetResumeCounter";
const noStore = { "Cache-Control": "no-store" };

export default {
  async fetch(request, env) {
    const { pathname } = new URL(request.url);
    if (pathname !== publicApiPath) {
      if (pathname === "/api" || pathname.startsWith("/api/")) {
        return Response.json({ error: "Not found" }, { status: 404, headers: noStore });
      }
      return env.ASSETS.fetch(request);
    }

    if (request.method !== "GET") {
      return Response.json({ error: "Method not allowed" }, {
        status: 405,
        headers: { ...noStore, Allow: "GET" },
      });
    }

    const origin = URL.parse(env.AZURE_FUNCTION_ORIGIN ?? "");
    if (!origin || !/^https:\/\/[a-z0-9-]+\.azurewebsites\.net\/$/.test(origin.href) || !env.RESUME_COUNTER_ORIGIN_SECRET) {
      return upstreamUnavailable();
    }

    try {
      const headers = new Headers({
        Accept: "application/json",
        "X-Origin-Secret": env.RESUME_COUNTER_ORIGIN_SECRET,
      });
      const visitorCookie = request.headers.get("Cookie")?.split(";")
        .map(cookie => cookie.trim()).find(cookie => cookie.startsWith("visitorId="));
      if (visitorCookie) headers.set("Cookie", visitorCookie);

      // Cloudflare supplies this on the inbound request. Azure trusts our replacement
      // header only on the route authenticated by X-Origin-Secret.
      const visitorIp = request.headers.get("CF-Connecting-IP");
      if (visitorIp) headers.set("X-Resume-Visitor-Ip", visitorIp);

      const response = await fetch(new URL(originApiPath, origin), {
        method: "GET",
        headers,
        redirect: "manual",
        cache: "no-store",
        signal: AbortSignal.timeout(5000),
      });
      if (!response.ok) return upstreamUnavailable();

      const { id, partitionKey, count } = await response.json();
      if (typeof id !== "string" || typeof partitionKey !== "string" || !Number.isSafeInteger(count) || count < 0) {
        return upstreamUnavailable();
      }
      return Response.json({ id, partitionKey, count }, { headers: noStore });
    } catch {
      return upstreamUnavailable();
    }
  },
};

function upstreamUnavailable() {
  return Response.json({ error: "Counter unavailable" }, { status: 502, headers: noStore });
}
