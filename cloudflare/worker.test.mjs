import assert from "node:assert/strict";
import test from "node:test";
import worker from "./worker.mjs";

const publicUrl = "https://resume.example.com";
const apiPath = "/api/getResumeCounter";
const azureOrigin = "https://example-function.azurewebsites.net";
const env = {
  AZURE_FUNCTION_ORIGIN: azureOrigin,
  RESUME_COUNTER_ORIGIN_SECRET: "test-origin-secret",
};

test("delegates non-API misses to the static asset binding", async () => {
  const request = new Request(publicUrl + "/missing.png");
  const assets = { fetch: async input => {
    assert.equal(input, request);
    return new Response("asset 404", { status: 404 });
  } };
  const result = await worker.fetch(request, { ...env, ASSETS: assets });
  assert.equal(result.status, 404);
  assert.equal(await result.text(), "asset 404");
});

test("rejects unknown API paths and unsupported methods before calling the origin", async t => {
  const origin = t.mock.method(globalThis, "fetch");

  for (const path of ["/api", "/api/", "/api/getResumeCounter/extra"]) {
    const response = await worker.fetch(new Request(publicUrl + path), env);
    assert.equal(response.status, 404);
  }
  for (const method of ["POST", "HEAD", "OPTIONS", "PUT", "PATCH", "DELETE"]) {
    const response = await worker.fetch(new Request(publicUrl + apiPath, { method }), env);
    assert.equal(response.status, 405);
    assert.equal(response.headers.get("Allow"), "GET");
    assert.equal(response.headers.get("Cache-Control"), "no-store");
  }
  assert.equal(origin.mock.callCount(), 0);
});

test("forwards only the visitor cookie, Cloudflare visitor IP and configured origin credentials", async t => {
  const origin = t.mock.method(globalThis, "fetch", async () =>
    Response.json({ id: "1", partitionKey: "1", count: 42, extra: "not for the browser" }, {
      headers: { "X-Origin-Detail": azureOrigin, "Set-Cookie": "unrelated=1", "Cache-Control": "max-age=600" },
    }));
  const request = new Request(publicUrl + apiPath + "?token=ignored", {
    headers: {
      Cookie: "session=private; visitorId=test-visitor; other=unused",
      "CF-Connecting-IP": "192.0.2.12",
      "X-Resume-Visitor-Ip": "192.0.2.77",
      "X-Forwarded-For": "192.0.2.99",
      "X-Origin-Secret": "fake-secret",
      Authorization: "Bearer unused",
    },
  });

  const result = await worker.fetch(request, env);
  assert.equal(origin.mock.callCount(), 1);
  const [url, options] = origin.mock.calls[0].arguments;
  assert.equal(url.href, azureOrigin + "/api/GetResumeCounter");
  assert.equal(options.redirect, "manual");
  assert.equal(options.cache, "no-store");
  assert.ok(options.signal instanceof AbortSignal);
  assert.deepEqual(Object.fromEntries(options.headers), {
    accept: "application/json",
    cookie: "visitorId=test-visitor",
    "x-origin-secret": "test-origin-secret",
    "x-resume-visitor-ip": "192.0.2.12",
  });
  assert.equal(result.status, 200);
  assert.equal(result.headers.get("Cache-Control"), "no-store");
  assert.equal(result.headers.get("X-Origin-Detail"), null);
  assert.equal(result.headers.get("Set-Cookie"), null);
  assert.deepEqual(await result.json(), { id: "1", partitionKey: "1", count: 42 });
});

test("ignores caller-supplied proxy headers when Cloudflare supplies no visitor IP", async t => {
  const origin = t.mock.method(globalThis, "fetch", async () =>
    Response.json({ id: "1", partitionKey: "1", count: 42 }));
  const result = await worker.fetch(new Request(publicUrl + apiPath, {
    headers: { "X-Resume-Visitor-Ip": "192.0.2.77", "X-Forwarded-For": "192.0.2.99", Cookie: "session=private" },
  }), env);

  assert.equal(result.status, 200);
  const [, { headers }] = origin.mock.calls[0].arguments;
  assert.equal(headers.get("X-Resume-Visitor-Ip"), null);
  assert.equal(headers.get("Cookie"), null);
});

test("rejects missing or invalid origin configuration without making a request", async t => {
  const origin = t.mock.method(globalThis, "fetch");
  const request = new Request(publicUrl + apiPath);

  for (const config of [
    {},
    { ...env, RESUME_COUNTER_ORIGIN_SECRET: "" },
    { ...env, AZURE_FUNCTION_ORIGIN: "https://example.com" },
    { ...env, AZURE_FUNCTION_ORIGIN: "http://example-function.azurewebsites.net" },
    { ...env, AZURE_FUNCTION_ORIGIN: azureOrigin + "/api/unexpected" },
  ]) {
    assert.equal((await worker.fetch(request, config)).status, 502);
  }
  assert.equal(origin.mock.callCount(), 0);
});

test("returns a generic non-cacheable 502 on upstream failures, redirects and malformed data", async t => {
  const responses = [
    () => new Response("private error", { status: 403 }),
    () => Response.redirect(azureOrigin + "/private"),
    () => new Response("not JSON"),
    () => Response.json({ id: "1", partitionKey: "1", count: "bad" }),
    () => { throw new DOMException("Origin timed out", "TimeoutError"); },
  ];
  const origin = t.mock.method(globalThis, "fetch", async () => responses.shift()());
  const request = new Request(publicUrl + apiPath);

  for (let i = 0; i < 5; i++) {
    const result = await worker.fetch(request, env);
    assert.equal(result.status, 502);
    assert.equal(result.headers.get("Cache-Control"), "no-store");
    assert.equal(result.headers.get("Location"), null);
    assert.deepEqual(await result.json(), { error: "Counter unavailable" });
  }
  assert.equal(origin.mock.callCount(), 5);
});
