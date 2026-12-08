# ucli gen: provider research note (Slice 9 research step)

Written 2026-12-08 for Slice 9 of `ucli-own-bridge-plan.md`. **The developer reviews this note before any provider
adapter is written.** Sources are the providers' official public docs, fetched on 2026-12-08 (URLs per section).
MCP for Unity @30d2207509 (`Editor/Services/AssetGen/`) was read only to learn which endpoints it calls and where it
keeps keys. No code was copied. No paid endpoint was called while writing this.

## 0. What ucli exposes today (20 commands) and what each needs

| Command(s) | Provider call? | Golden |
|---|---|---|
| `gen image-providers`, `audio-providers`, `model-providers`, `import-providers` | none (key existence only) | atlantis + dailycooking, identical |
| `gen image-status`, `audio-status`, `model-status`, `import-status` | none (job store) | `image-status` (unknown job, exit 1) |
| `gen image-cancel`, `audio-cancel`, `model-cancel`, `import-cancel` | none in MCP (local flag; MCP never calls a provider's cancel endpoint) | none (skipped: needs a paid job) |
| `gen image-remove-background` | none: MCP answers `remove_background is not implemented in this version.` | none |
| `gen import-file` | none (local file -> Assets/ -> import) | none (skipped: needs a sample model) |
| `gen image` | fal or openrouter (**paid**) | none |
| `gen audio` | fal (**paid**) | none |
| `gen model` | tripo or meshy (**paid**) | none |
| `gen import-search`, `gen import-preview` | sketchfab (free, key needed) | none |
| `gen import` | sketchfab download (free, licensed content) | none |

### Goldens under `tests/live/goldens/*/gen/`
Both projects have the same five, byte for byte (atlantis == dailycooking):
- `audio-providers`: `{"providers": [{"id": "fal", "kind": "audio", "configured": false, "capabilities": ["text", "music", "sfx"]}]}`
- `image-providers`: fal (`configured: false`) then openrouter (`configured: **true**`), capabilities `["text", "image"]`.
  So the developer's machine has an openrouter key stored (OS store or env) and no fal key. Phase 2 must compare on the
  same machine and must read the same store, or this golden fails on `configured`.
- `model-providers`: tripo then meshy, both `configured: false`, capabilities `["text", "image"]`.
- `import-providers`: sketchfab, `kind: "marketplace"`, `configured: false`, capabilities `["search", "import"]`.
- `image-status ucli-golden-no-such-job`: `error: No job found with ID 'ucli-golden-no-such-job'.` (text and `--json`
  alike), exit 1.
- Text form of the listings is the default YAML-ish formatter over `data` (`providers:` / `  -` / `    id: fal` ...).

### Reply shapes MCP uses (the `--json` contract; ucli keeps them)
- list: `data = {providers: [{id, kind, configured, capabilities}]}`, message `"<n> <kind> provider(s)."`
  (`"<n> provider(s)."` for import).
- generate / import start: pending, `data = {job_id, provider, status: "pending"}`; job ids are 32-hex GUIDs ("N").
- status: done -> `{state: "done", asset_path, asset_guid, progress: 1.0}`; failed -> tool error with
  `data = {state: "failed"}`; canceled -> `{state: "canceled"}`; running -> pending with
  `{job_id, state: queued|running|importing, progress}`. Poll interval image 2 s, audio/model/import 3 s.
- cancel: `"Cancel requested for job '<id>'."` / error `"No cancelable job found with ID '<id>'."`.
- search: `{provider: "sketchfab", results: <raw Sketchfab JSON>}`; preview: `{provider, uid, preview: <raw JSON>}`.
- import-file: `{asset_path, asset_guid}`.

## 1. Keys: where users already have them (decision 17)

| Source | Exact name | Notes |
|---|---|---|
| env (ucli) | `UCLI_<PROVIDER>_API_KEY` | new, checked first |
| env (MCP) | `MCPFORUNITY_<PROVIDER>_API_KEY` | MCP's override |
| Windows | Credential Manager, `CRED_TYPE_GENERIC`, target `MCPForUnity.AssetGen:<provider>`, blob = UTF-8 key | read with `CredReadW` + `CredFree` |
| macOS | Keychain generic password, service `MCPForUnity.AssetGen`, account `<provider>` | `/usr/bin/security find-generic-password -s … -a … -w` |
| Linux | libsecret, attributes `service MCPForUnity.AssetGen` `account <provider>` | `secret-tool lookup service … account …` |

Provider ids: `tripo`, `meshy`, `sketchfab`, `fal`, `openrouter` (one `fal` key serves image and audio).

**Gap to decide:** MCP falls back to an AES-encrypted file store (`%APPDATA%` or `~/.config` `/MCPForUnity/AssetGenKeys/
key_<provider>.bin`, master key `secret.bin` next to it) on Linux without `secret-tool` and on other platforms.
Decision 17 does not list it, so a key saved there shows as `configured: false` in ucli. Reading it would mean
re-implementing MCP's key derivation. Recommendation: leave it out and name the env var in the missing-key message.

## 2. Providers

### fal (image + audio)
Sources: https://fal.ai/docs/model-apis/model-endpoints/queue, https://fal.ai/docs/documentation/model-apis/request-errors.md,
https://fal.ai/docs/documentation/model-apis/media-expiration.md, https://fal.ai/models/fal-ai/flux-2/api,
https://fal.ai/models/fal-ai/flux-2/edit/api, https://fal.ai/models/fal-ai/stable-audio-25/text-to-audio/api
- **Auth:** `Authorization: Key <FAL_KEY>`.
- **Submit:** `POST https://queue.fal.run/<model-id>` (JSON body = model input). Answers `request_id`, `response_url`,
  `status_url`, `cancel_url`, `queue_position`. Sub-path models (`fal-ai/flux-2/edit`): status/result/cancel URLs use
  only owner/app (`fal-ai/flux-2/requests/<id>`); `fal-ai/flux/schnell/requests/...` answers 405. Use the URLs the
  submit returns.
- **Status:** `GET .../requests/<id>/status` -> `status` = `IN_QUEUE | IN_PROGRESS | COMPLETED`; `error`, `error_type`
  only when the request failed.
- **Result:** `GET .../requests/<id>` -> model output: images `images[].url` (+ `content_type`), audio `audio.url`.
- **Cancel:** `PUT .../requests/<id>/cancel` -> 200 `{"status":"OK"}`, 202 `CANCELLATION_REQUESTED`, 400
  `ALREADY_COMPLETED`, 404 `NOT_FOUND`. (MCP never calls it. A local cancel leaves the paid job running.)
- **Limits:** queue never rejects for concurrency (it holds the request); sync API answers 429 `concurrent_requests_limit`.
  New accounts get low concurrency (the FAQ says limits grow with spend, up to 40).
- **Errors:** `{"detail": "...", "error_type": "..."}`, header `X-Fal-Error-Type`; validation errors are a typed list
  (`detail: [...]`), not every endpoint migrated yet.
- **Media:** result URLs are public CDN links (`v3.fal.media`), kept for at least 7 days by default (per-request header
  `X-Fal-Object-Lifecycle-Preference: {"expiration_duration_seconds": N}`).
- Models MCP uses: image `fal-ai/flux-2` (`prompt`, `num_images`, `image_size` enum or `{width,height}` 512-2048),
  image edit `fal-ai/flux-2/edit` (`image_urls`, max 4; data URIs only documented for "file inputs" in general),
  audio `fal-ai/stable-audio-25/text-to-audio` (`seconds_total`, **default 190 s**), `cassetteai/sound-effects-generator`,
  `cassetteai/music-generator`, `fal-ai/lyria2` (each has its own duration field name).
- **Risk/cost:** paid per call. Stable Audio's own default is 190 s, so ucli must always send a duration (MCP sends 30 s
  when none is given). The local `image-path` goes up as a base64 data URI, which `image_urls` may not accept (the docs
  only promise URLs there). Verify that with one paid call under `UCLI_LIVE_GEN=1`.

### OpenRouter (image)
Sources: https://openrouter.ai/docs/guides/overview/multimodal/image-generation.md, https://openrouter.ai/docs/api/reference/limits
- **Auth:** `Authorization: Bearer <key>`.
- **What MCP calls:** `POST https://openrouter.ai/api/v1/chat/completions` with `modalities: ["image","text"]`, model
  `google/gemini-2.5-flash-image`; the image comes back inline as a base64 data URL in
  `choices[0].message.images[0].image_url.url`. Synchronous, so no status endpoint and no job id at the provider.
- **What the docs now document:** a dedicated `POST https://openrouter.ai/api/v1/images` (`model`, `prompt`,
  `response_format: "url"|"b64_json"`, `aspect_ratio`/`resolution`/`size`, `input_references` for image-to-image) that
  answers `data[].url` (signed, 24 h) or `data[].b64_json`. The guide says image-only models must use it. The chat
  path still works for text+image models such as Gemini, but the image guide no longer documents it.
- **Limits:** paid models have no platform request cap; `:free` models 20/min (50 or 1000/day). 402 = credits, 403 = key
  or workspace budget, 429 = rate limit, 502 = generation didn't complete (not billed).
- **Errors:** `{"error": {"code": <int>, "message": "...", "metadata": {...}}}`.
- **Risk/cost:** paid per image (`usage.cost` in the response). The call blocks until the image is generated (many
  seconds), so ucli must run it as a job off the main thread rather than awaiting it in the handler. Decide chat
  completions (MCP's behaviour) or `/api/v1/images` (the documented one).

### Meshy (3D model)
Sources: https://docs.meshy.ai/en/api/text-to-3d, https://docs.meshy.ai/en/api/image-to-3d, https://docs.meshy.ai/en/api/errors,
https://docs.meshy.ai/en/api/rate-limits
- **Auth:** `Authorization: Bearer <key>`.
- **What MCP calls:** text: `POST https://api.meshy.ai/openapi/v2/text-to-3d` `{mode: "preview", prompt, ai_model}`, then,
  if texture wanted, a second task `{mode: "refine", preview_task_id}`. Image: `POST https://api.meshy.ai/openapi/v1/image-to-3d`
  `{image_url, ai_model, should_texture}` (`image_url` accepts a public URL or a `data:` URI, JPG/PNG/WebP, max 20 MB).
  The response's `result` is the task id. Poll `GET <endpoint>/<id>`.
- **Docs now:** `preview`/`refine` are **deprecated and stop working 2027-03-15**. The recommended form is one call
  with no `mode` and `{prompt, ai_model, should_texture, texture_model}`. Task read: `GET /openapi/v2/tasks/{id}`
  (legacy per-type routes also work until 2027-03-15). Image-to-3D v2 is current; v1 is documented.
- **Status:** `PENDING | IN_PROGRESS | SUCCEEDED | FAILED | CANCELED`, `progress` 0-100, `model_urls.{glb,fbx,obj,usdz,stl}`
  (signed, `Expires=`); text-to-3D tasks are deleted 3 days after they finish.
- **Limits:** 20 req/s; concurrent tasks Pro 10, Premium 30, Studio 60, Ultra 100. 429 `Rate limit exceeded` with
  `Retry-After`, or `NoMorePendingTasks` without it.
- **Errors:** request errors `{"message": "..."}`; task errors `task_error {type, message, code?, doc_url?}`. 402 = no credits
  (most task creation on the Free plan), 401/403/404/409/422 as documented.
- **Risk/cost:** credits per task (sample tasks show 30-40 credits; textured = preview + refine). MCP's two-step flow
  bills twice and is on a sunset path. Recommendation: one-call v2 for text, v2 image-to-3D, `/openapi/v2/tasks/{id}` to poll.

### Tripo (3D model)
Sources: https://developers.tripo3d.com/assets/developer/tripo-v2-to-v3-migration/SKILL.md,
https://developers.tripo3d.com/en/docs/generation-text-to-model/standard.md, https://developers.tripo3d.com/en/docs/task-query,
https://developers.tripo3d.com/en/docs/error-handling.md, https://developers.tripo3d.com/en/docs/rate-limits.md
- **Auth:** `Authorization: Bearer <key>`.
- **What MCP calls:** the **v2** API: `POST https://api.tripo3d.ai/v2/openapi/task` `{type: "text_to_model"|"image_to_model",
  model_version: "v3.1-20260211", prompt | file:{type:"url", url}}` -> `data.task_id`; poll `GET .../task/<id>`; model URL
  from `output.pbr_model | model | base_model`. MCP refuses a local image for Tripo (needs a hosted URL).
- **Docs now:** "V2 is being shut down; V3 is the replacement" (no date given). v3 international base
  `https://openapi.tripo3d.ai/v3` (China `openapi.tripo3d.com`; keys don't cross regions):
  `POST /generation/text-to-model` `{prompt, model, texture, pbr}`, `POST /generation/image-to-model` `{input: <url|file_token>, model}`,
  upload `POST /v3/files` (multipart `file`) -> `file_token` (lets ucli send a local image), poll `GET /v3/tasks/{id}`.
  Output merged into `output.model_url`; `files_expire_at` (about 7-8 days), `files_expired`.
- **Status:** v3 `queued | running | success | failed | cancelled` (unknown -> treat as failed); `progress` 0-100;
  failure `error_code`, `error_message`. Model `v2.5-20250123` retired 2026-12-01 (400, code 2015).
- **Limits:** per-key request limits (numbers not published), 429 code 1007 with `X-RateLimit-*`; concurrency per
  category (H series 10, P series 5), 429 code 2000 with `Retry-After`. Docs poll every 2 s; jobs take 10-120 s.
- **Errors:** `{code, status: "error", message, suggestion, request_id}`; 401 code 2, 403 code 2010 (balance), 400 code 1004,
  404 code 2001. Don't retry 400/401/403. Retrying a create may double-bill.
- **Risk/cost:** paid (`credits_consumed`, example 100). Building on v2 would break when v2 is shut down.
  Recommendation: write the v3 adapter only.

### Sketchfab (marketplace search / preview / import)
Sources: https://docs.sketchfab.com/data-api/v3/swagger.json (official spec), https://sketchfab.com/developers/download-api/downloading-models,
https://sketchfab.com/developers/download-api/guidelines
- **Auth:** API token `Authorization: Token <token>`; OAuth2 `Authorization: Bearer <token>` (preferred by Sketchfab).
- **Search:** `GET https://api.sketchfab.com/v3/search?type=models&q=...&downloadable=true&categories=...&count=<=24&cursor=...`
  (public, no auth required). Answers `results[]`, `cursors.{next,previous}`, `next`, `previous`.
- **Preview:** `GET https://api.sketchfab.com/v3/models/{uid}` (public).
- **Download:** `GET https://api.sketchfab.com/v3/models/{uid}/download` (auth, `Token` accepted by the spec) ->
  `{"gltf": {"url", "size", "expires": 300}, "usdz": {...}}`. The URL carries its own short-lived token (about
  300 s, don't cache it). The glTF is a ZIP (`scene.gltf`, `scene.bin`, `textures/`). 400 = not downloadable, 401, 403,
  404, 429 (throttled, no published numbers).
- **Risk (licence/terms, not money):** the Download API guidelines require end-user login through Sketchfab OAuth
  ("contact us" for downloads without end-user authentication), and require showing each model's licence and author
  next to the model. MCP downloads with the developer's personal API token and records no attribution. ucli taking
  this over inherits that. Recommendation: keep the token flow (it is what users have stored), and have `gen import`
  write the model's licence + author (from `/v3/models/{uid}`) next to the imported asset.
- Extracting the ZIP needs zip-slip protection (MCP has a `SafeZipExtractor`).

### Local image path (not a provider)
`--mode image --image-path Assets/...` is MCP's "local image": the file must sit under `Assets/` (`.png .jpg .jpeg .webp .gif`),
and is read and sent to the provider as a `data:<mime>;base64,...` URI (fal `image_urls`, OpenRouter `image_url`,
Meshy `image_url`). There is no local generation. Tripo v2 refuses local images; Tripo v3 can take them through `POST /v3/files`.

## 3. Cross-cutting rules for the adapters (from MCP's behaviour + the docs)
- Keys travel only in the `Authorization` header and are read at submit time. They are never stored on a job, in
  SessionState, in logs or in replies.
- Pin each credentialed request to its provider's https host (fal `queue.fal.run`, OpenRouter `openrouter.ai`,
  Meshy `api.meshy.ai`, Tripo `openapi.tripo3d.ai`, Sketchfab `api.sketchfab.com`). A provider-supplied URL
  (`status_url`, `response_url`) with another host is refused before the key is attached.
- Download URLs come from untrusted responses. Allow only https, send no `Authorization` header, and check the
  extension against a per-kind allowlist (image/audio/model). A `.cs`/`.asmdef` in `Assets/` would be code execution.
- Every error text passes through `SecretScrubber` (known key values + `Bearer|Key|Token <value>` patterns).
- Results expire (fal ≥ 7 d, Meshy 3 d, Tripo ~7 d, Sketchfab 300 s, OpenRouter 24 h), so download as soon as a job
  succeeds.
- A job that spans a domain reload cannot resume (no key is persisted), so mark it failed ("interrupted by a reload").
  The provider-side job may still run and bill.

## 4. Decisions the developer needs to make before adapters are written
1. Tripo: v3 only (recommended) or keep MCP's v2.
2. Meshy: the one-call v2 text-to-3D (recommended; one bill) or MCP's preview + refine.
3. OpenRouter: chat completions (MCP) or `/api/v1/images` (documented).
4. Cancel: local only (MCP) or also call fal's `PUT .../cancel` (stops billing when still queued).
5. Sketchfab: add licence/author sidecar on import? (terms ask for attribution.)
6. MCP's encrypted-file key store: not read (recommended), or read it.
7. `UCLI_LIVE_GEN=1` paid smoke test: which provider and the cheapest model (e.g. fal `fal-ai/flux-2/flash`, CassetteAI SFX $0.01).

## 5. Decisions taken (developer, 2026-12-08) and where ucli now differs from MCP

The adapters are in `unity/Editor/Bridge/Tools/AssetGen/` (`FalProvider`, `OpenRouterProvider`, `MeshyProvider`,
`TripoProvider`, `SketchfabProvider`, driven by `GenJobRunner`; requests checked by `GenStartOps`). Every reply keeps
MCP's shapes and texts (start `{job_id, provider, status: "pending"}`, status `{state, asset_path, asset_guid, progress}`,
search `{provider, results}`, preview `{provider, uid, preview}`). Tests: `Tests/Editor/*ProviderTests.cs` and
`GenStartOpsTests.cs` against `FakeHttpTransport`; the one paid check is `tests/live/test_live_gen.py` under
`UCLI_LIVE=1 UCLI_LIVE_GEN=1` (written, never run in phase 1).

Decisions:
1. **Tripo: v3 only.** `https://openapi.tripo3d.ai/v3` (international; MCP's v2 host `api.tripo3d.ai` is international,
   so its keys belong there). `POST /generation/text-to-model | image-to-model {prompt|input, model, texture, pbr}`,
   poll `GET /tasks/{id}`, file `output.model_url`. The China base `openapi.tripo3d.com` is not selectable yet (the
   docs site shows `.com` in its examples; the migration guide says keys work in one region only).
2. **Meshy: one call.** `POST /openapi/v2/text-to-3d` and `/openapi/v2/image-to-3d` with `should_texture` and, when
   texturing, `texture_model: meshy-7` (required by Meshy); `target_formats: [<format>]`; poll `GET /openapi/v2/tasks/{id}`,
   file `output.model_urls[<format>]`. `ai_model` default stays MCP's `meshy-6`.
3. **Cancel calls the provider where it can.** fal: `PUT cancel_url` (also on the 600 s timeout). Meshy and Tripo
   document no cancel endpoint (Meshy's `DELETE /tasks/{id}` deletes, 409 while running), OpenRouter is one blocking
   call and Sketchfab is free: there a cancel aborts ucli's request only and the provider task may still bill.
4. **Sketchfab import writes `ATTRIBUTION.txt`** next to the imported model: title, author (+ username, profile URL),
   licence label + URL, source URL, uid, download date (from `GET /v3/models/{uid}`).
5. **MCP's encrypted key file is not read.**
6. **OpenRouter: `/api/v1/chat/completions` like MCP.**
7. **Paid live test:** one fal CassetteAI sound effect, 1 s (about $0.01), into `Assets/__ucli_live`, removed after.

Other deviations from MCP (behaviour, not reply shapes):
- Keys: MCP's message points to its own GUI; ucli's missing-key message names `UCLI_<P>_API_KEY`,
  `MCPFORUNITY_<P>_API_KEY` and the OS store entry. MCP's GUI-selected model (EditorPrefs) is not read: an omitted
  `--model` means the provider default (fal `fal-ai/flux-2` / `fal-ai/stable-audio-25/text-to-audio`, OpenRouter
  `google/gemini-2.5-flash-image`, Meshy `meshy-6`, Tripo `v3.1-20260211`).
- Tripo takes a local `--image-path` (uploaded with `POST /files`, .png/.jpg/.jpeg only); MCP refused it.
- Tripo answers .glb only, so `gen model --provider tripo --format fbx|obj` is refused up front (MCP wrote the .glb
  bytes under a .fbx name). `--format` is checked against glb/fbx/obj for every provider (MCP passed usdz/stl through).
- Result files: https only (MCP allowed http); extension allowlists are narrower (no usd/usdz/dae/ply/stl, which
  Unity does not import natively). The image extension comes from the result URL / data-URI type (MCP always wrote .png).
- fal: a `COMPLETED` status that carries `error` fails the job (MCP went on to fetch the
  result); the queue's own `status_url` / `cancel_url` are used when returned; model ids are checked to be
  URL-safe before they go into the URL.
- Ids from provider answers (fal request id, Meshy / Tripo task id) and the Sketchfab uid are checked to be letters,
  digits, `-`, `_` before they go into a URL path.
- Every HTTP error names the provider, step and status, adds a hint for 401 / 402 / 403 / 429 and is scrubbed of the
  key; Tripo errors also carry `code` and `suggestion`.
- `gen import-search` / `import-preview` are pending under their own wire type while the read is in flight (MCP's
  handler was async on its side); the answer is the same.
- `--mode` other than text/image is refused (MCP treated it as text without requiring a prompt).
- `--tier` is accepted and ignored, as in MCP.
