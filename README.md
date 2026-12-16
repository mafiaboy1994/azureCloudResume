# Azure Resume Counter with Cloudflare Workers

A Cloudflare Worker serves the resume site and its public counter API. Azure Functions (.NET 8 isolated) and Cosmos DB increment the counter at most once per visitor per throttle window.

---

## 🧠 How the Worker forwards the counter request

The Worker forwards `GET /api/getResumeCounter` to the Function’s `GET /api/GetResumeCounter` route. It sends the origin secret in `X-Origin-Secret` and forwards the visitor cookie and client IP when available. The counter response uses `Cache-Control: no-store`.

The Function returns `403` for a missing or incorrect origin secret. It reads Cosmos DB and applies the visitor throttle after authentication.

---

## 🧩 How the Function works

### 1) Token validation (origin protection)

The Function route is tokenized:

```text
/api/GetResumeCounter/{token}
```

At runtime the function compares `{token}` to the configured secret:

- If invalid → returns **401**
- If valid → continues to throttle/counter logic

> This prevents direct calls to the Function origin unless the caller has the correct token.

---

## 🛡️ Throttle logic (abuse reduction)

Without throttling, a counter endpoint can be inflated by repeated requests.

The throttle changes behavior to:

> **“Increment at most once per visitor per time window.”**

### Visitor identity

For each request the function derives a “visitor key”:

1. **Cookie-based ID** (`visitorId`) if present (best)
2. Otherwise falls back to the **client IP** supplied by the Worker in `X-Resume-Visitor-Ip`

The function hashes this value using a server-side salt:

```text
hash = SHA256(HASH_SALT + ":" + visitorKey)
```

Only the hash is stored — not the raw IP/cookie value.

### Create-or-conflict gate

Cosmos DB stores a short-lived “marker” document per visitor:

- **Container:** `resumeCounterThrottle`
- **Partition key:** `/pk`
- **TTL:** enabled (marker auto-expires)

Flow per request:

1. Function tries to `CreateItem` `{ id: <hash>, pk: <hash>, ttl: <N seconds> }`
2. If **Create succeeds** → this visitor hasn’t been counted recently → **increment**
3. If **Create returns 409 Conflict** → already counted within the window → **do not increment**

This makes “spam refresh” and simple scripting much less effective.

---

## 🗄️ Cosmos DB containers

### `Counter` container
Stores the counter document (example shape):

```json
{
  "id": "1",
  "partitionKey": "1",
  "count": 420
}
```

### `resumeCounterThrottle` container
Stores short-lived throttle markers:

```json
{
  "id": "<visitor_hash>",
  "pk": "<visitor_hash>",
  "createdUtc": "2025-12-18T12:00:00Z",
  "ttl": 600
}
```

✅ **TTL must be enabled** on this container so markers expire automatically.

---

## ⚙️ Configuration (Environment Variables)

Set these in the Function App **Configuration** (or local settings for development).

| Name | Purpose | Example (safe placeholder) |
|---|---|---|
| `AzureResumeConnectionString` | Cosmos DB connection string used by bindings/SDK | *(do not commit)* |
| `RESUME_COUNTER_ORIGIN_SECRET` | Secret the Function expects in `X-Origin-Secret` | `***` |
| `THROTTLE_WINDOW_SECONDS` | Throttle window length (seconds) | `600` |
| `HASH_SALT` | Salt for hashing visitor keys | `random-long-string` |

Set the Worker’s `AZURE_FUNCTION_ORIGIN` to the Function App’s HTTPS origin. Set the Worker secret `RESUME_COUNTER_ORIGIN_SECRET` to the same value as the Function App setting.

> Never commit real secrets to the repository.

---

## ✅ Testing the throttle

### 1) Same client, multiple calls (should not keep increasing)
```bash
curl -s https://<RESUME_HOST>/api/getResumeCounter
curl -s https://<RESUME_HOST>/api/getResumeCounter
```

Expected: the second response returns the **same** count.

### 2) Stable cookie-based visitor key (recommended test)
```bash
curl -s -H "Cookie: visitorId=test-visitor-123" https://<RESUME_HOST>/api/getResumeCounter
curl -s -H "Cookie: visitorId=test-visitor-123" https://<RESUME_HOST>/api/getResumeCounter
```

Expected: increments once, then stays constant within the window.

### 3) Different cookie should increment once
```bash
curl -s -H "Cookie: visitorId=test-visitor-999" https://<RESUME_HOST>/api/getResumeCounter
```

Expected: increments once (new visitor key).

---

## 🔒 Security notes (public endpoint reality)

The counter endpoint is public and requires no sign-in.

The project reduces abuse by:

- **Origin protection** (the Function requires the Worker’s origin secret)
- **Throttle** (repeat calls from same visitor won’t inflate the counter)
- **No-cache headers** (prevents caching stale values)

If you want stronger controls (rate limits / WAF), consider putting the API behind a service that supports rate-limiting rules.

---

## 🧰 Troubleshooting

### Counter doesn’t increment at all
- Check `THROTTLE_WINDOW_SECONDS` isn’t extremely large.
- Ensure `resumeCounterThrottle` has **TTL enabled**.
- Confirm your Function has access to Cosmos DB and can write to `resumeCounterThrottle`.

### Counter increments on every request
- Verify `resumeCounterThrottle` partition key is `/pk`.
- Confirm throttle item creation returns **409 Conflict** on repeat.
- Ensure you are computing a stable visitor key (cookie preferred).

### The public counter returns 404
- Confirm the resume hostname is bound to the production Worker.
- Check that the browser sends `GET /api/getResumeCounter` to that hostname.

---

## 📄 License
Personal project — use/adapt as you like.
