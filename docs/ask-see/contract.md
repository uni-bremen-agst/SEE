# Ask SEE v1 contract (A-02 / #1060)

Status: **review-ready proposal, not approved by part B and not implemented**.
Prepared 2026-12-03 against `master` at `10c32abbc24e9c98deb40c9a87a5585784c05ca9`.
Contract identifier: `ask-see/1.0-draft.3`. The `/v1` namespace is reserved by this proposal.

Updated 2026-12-12 after the upstream review documented in EXPLAIN.md; wire schema version remains 1.0.

## Changes for part B review

Draft 3 adopts the requested persistent key (project, revision, nodeId) and the v1 error `not_supported_yet`. Draft 2 clients must update their error handling and historical node references. A runtime graph token cannot be migrated without a verified mapping to a durable project revision.

Part B has confirmed the architecture update and described its planned server-side decision metadata. The complete decision schema still awaits review. In this proposal, `MeetingId` maps to `meeting_id`, and the server-assigned `EntryId` maps to `entry_id` on the decision itself. These are independent of optional transcript evidence. The server records the approval time in `approval.approved_at` and resolves the approving user's stable ID in `approval.approved_by` via `CompleteOnServer` on the approval action. Never derive it from the speaker, a display name or a client-supplied ID. The current transcript hook alone does not implement approval. Please confirm whether the server time refers to approval or entry creation, whether EntryId identifies the decision or a transcript entry, and how receipts bind approved versions.

## Baseline and review record

The dependency is [#1057](https://github.com/uni-bremen-agst/SEE/issues/1057), implemented locally as [EXPLAIN.md](EXPLAIN.md). The user clarified that the ticket's “PDF” means that Markdown report; no separate PDF was used. The matching contract ticket is [#1060](https://github.com/uni-bremen-agst/SEE/issues/1060), not the duplicate #1059 with a different dependency.

The architecture report establishes graph loading, scene/global-map limitations, GXL export side effects, source-reading conventions, and the absence of integrated secretary work/general #1050 fix on this baseline. This document defines new interfaces; it does not claim the endpoints already exist.

| Review item | Proposed resolution | Approval evidence |
| --- | --- | --- |
| `open_code` scope | Local-only in v1, including after shared focus/path support is added | Defined here; part B review pending |
| Shared focus/path/clear | Reserved `everyone` scope; capability-gated, rejected in initial profile | Part B review pending |
| Decision ownership | Part B owns drafts and human approval; Ask SEE indexes only verified approved records | Part B review pending |
| Approval format | Immutable decision version plus authoritative approval receipt binding that version's content | Part B review pending |
| Reviewer | Confirm the part B owner; `kozdailyy` is the secretary implementer visible in [#1048 discussion](https://github.com/uni-bremen-agst/SEE/issues/1048#issuecomment-7226374694), not a recorded reviewer of this contract | Reviewer: unconfirmed; date: null; reviewed contract commit: null; review link: null |

Part B feedback has been received. Formal agreement on draft 3 is pending. Do not mark those acceptance criteria complete until the owner records agreement against a specific version/commit. The schema below is concrete for review, not an assertion of team agreement. The secretary discussion supports human confirmation before saving minutes, but does not approve this wire format.

## 1. Transport and ownership

SEE implements graph/source/presentation semantics. The Python bridge exposes exactly the same arguments and results as MCP tools; it must not resolve display names, alter ranges, downgrade scopes, or silently retry effects. Part B supplies approved decision records through a separate authenticated ingestion route.

All tool routes use **POST**, `Content-Type: application/json`, a JSON object body, and JSON responses. Read-only calls also use POST to keep HTTP and MCP argument objects identical. Tool names are case-sensitive. Unknown fields, duplicate JSON keys, non-finite numbers, unknown enum values, null required fields, and wrong JSON types are rejected; there is no string-to-number coercion. No GET-body convention is used.

| MCP name | HTTP route | Effect |
| --- | --- | --- |
| `find_nodes` | `/v1/find_nodes` | Read graph |
| `get_node` | `/v1/get_node` | Read graph |
| `neighbors` | `/v1/neighbors` | Read graph |
| `read_source` | `/v1/read_source` | Read source |
| `focus` | `/v1/focus` | Local presentation |
| `clear` | `/v1/clear` | Remove owned presentation effects |
| `show_path` | `/v1/show_path` | Local presentation of an explicit directed path |
| `open_code` | `/v1/open_code` | Local code window |
| `city_status` | `/v1/city_status` | Discover instances, revisions, capabilities |
| `decisions` | `/v1/decisions` | Read approved decisions |
| Not exposed to the model | `/v1/decisions/approved` | Part B ingestion with verified human approval |

Successful tool calls return HTTP 200, including empty search/list results and a no-op `clear`. Ingestion returns 201 for a new immutable version, 200 for an identical retry. Envelope:

```json
{"api_version":"1.0","request_id":"req-001","data":{},"error":null}
```

Failure envelope (non-2xx HTTP status):

```json
{"api_version":"1.0","request_id":"req-002","data":null,"error":{"code":"not_supported_yet","message":"open_code supports local scope only.","retryable":false,"details":{"tool":"open_code","requested_scope":"everyone","supported_scopes":["local"]}}}
```

`request_id` is an opaque server-issued diagnostic identifier, not an idempotency key. The bridge preserves it. Errors never contain stack traces, credentials, or absolute source-root paths. Clients branch on `code`, not English messages.

For MCP, `tools/call.params.name` selects the tool and `arguments` is the HTTP body. Return the envelope unchanged in `structuredContent`, with a `content` text item containing its serialized JSON and `isError` equal to `error != null`. Domain/argument failures are tool results; unknown tool names or malformed JSON-RPC requests are protocol errors. This mapping follows the [MCP tools specification](https://github.com/modelcontextprotocol/modelcontextprotocol/blob/main/docs/specification/2025-11-25/server/tools.mdx); the bridge negotiates its supported MCP protocol version separately from Ask SEE's API version. Discovery publishes input/output schemas reflecting this contract, with read-only hints for the six data tools and non-read-only hints for the four presentation tools.

HTTP authentication binds a caller to a user and local SEE instance. The bridge forwards that authenticated identity; `actor_id`, ownership, and authorization cannot be supplied through model arguments. Remote deployments require authenticated encrypted transport. Missing authentication is 401, insufficient access 403. No authentication mechanism or running service is introduced by this documentation ticket.

## 2. Identity, context, and revisions

| Field | Meaning and lifetime |
| --- | --- |
| `city_id` | Persistent dataset/project namespace, assigned once in stored city configuration/manifest and preserved on reload. It is not a table name, local directory, display name, or Unity ID. Copying a dataset as a new independent project creates a new ID. |
| `node_id` | Persistent node key within `city_id`. Adapter maintains a persisted mapping to the producer's node ID. Preserve an ID only where the producer/mapping establishes continuity; a rename without continuity gets a new ID. Never reuse deleted IDs for unrelated entities. |
| `instance_id` | Opaque identifier of one loaded city instance, regenerated on unloading/re-instantiation. Two simultaneous views of the same city have different IDs. This is not a Unity `GetInstanceID()` exposed as a durable identity. |
| `project_revision` | Immutable, nonempty project snapshot ID (up to 256 characters) from the project manifest or version history. It survives reload of the same snapshot. Return null in discovery when no durable binding exists. Do not persist a node reference until one is available. |
| `graph_revision` | Opaque equality token for a graph snapshot, changed on reload or any query-visible graph/source-binding mutation. Not a timestamp, graph-object hash, approval version, or Git commit. Geometry-only changes need not change it; presentation revalidates object availability at execution. |
| `source_revision` | Opaque immutable source snapshot identifier; may represent a Git revision or a content snapshot. A working-tree change must not silently reuse the token. |
| `decision_id` + `version` | Persistent decision identity plus positive integer immutable content version. Independent of graph revisions and runtime instances. |

Persist a node reference as `{city_id,project_revision,node_id}`, corresponding to (project, revision, nodeId). For example, `{"city_id":"city-demo","project_revision":"project-r1","node_id":"svc-a"}`. The pair `{city_id,node_id}` groups related versions for lookup. Resolve an exact historical reference only against the matching durable snapshot. Neither `instance_id` nor `graph_revision` belongs in the persisted key. Current graph/presentation requests require:

```json
{"context":{"city_id":"city-demo","instance_id":"instance-a","graph_revision":"graph-r1"}}
```

All three strings are required in `context`, exact/case-sensitive, nonempty, at most 256 Unicode characters. Use an explicit persisted adapter mapping: existing `Node.ID` and randomized table names alone do not fulfill the persistence guarantee (see A-01). Unknown city/instance is 404; an instance belonging to a different city is 409 `context_mismatch`; revision mismatch is 409 `stale_graph`. Validate again immediately before effects are applied. Never pick the first loaded city or substitute a current revision. `city_status` bootstraps discovery and does not require `context`.

Queries include **all nodes in LoadedGraph**, not only rendered nodes. `visible` is informational runtime state. No query has `scope`; supplying it is `invalid_argument`. `scope` controls presentation audience, not graph filtering or source permissions.

## 3. Shared data types, pagination, and limits

`Node` has exactly `node_id`, `name` (string, may be empty), `type` (string), `parent_id` (string or null), `visible` (boolean), `source` (SourceLocation or null), and `attributes` (object with `strings`, `integers`, `floats`, `toggles`). Attribute maps contain string keys and values of the named scalar type; toggles is a unique array of strings. JSON integers must be in the interoperable range `[-9007199254740991,9007199254740991]`; floats are finite. `get_node` returns this object, not nested child objects/cyclic graph references.

`SourceLocation` has exactly `path`, `source_revision`, `start_line`, `end_line`. Paths are normalized repository-relative POSIX paths, never absolute paths or `..` traversal. Both line bounds are **one-based and inclusive**, positive integers, `start_line <= end_line`. Public v1 has no character offsets. Convert SEE's half-open range at the adapter: subtract one from an exclusive end line with no included end-line characters; include the end line when its character endpoint is greater than zero. Reject/return absent unusable or empty ranges, never manufacture line zero. Internal `FileIO.Read` already uses inclusive bounds.

`Edge` is `{edge_id,source_id,target_id,type}`. IDs are unique within the graph revision and `city_id`; persistent edge continuity is not promised. Hierarchy is parent-to-child, normalized by the adapter even if imported GXL nesting edges point child-to-parent. Dependency edges retain their original direction. Synthetic hierarchy edge IDs use the same opaque ID rules and cannot collide with dependency IDs.

Paged inputs have optional `limit` (default 50, integer 1..100) and `cursor` (opaque string, max 2048 characters). Outputs have `items` and `next_cursor` (string or null), not a guessed total. `find_nodes` sorts by ordinal `node_id`; neighbors by ordinal `edge_id`; city status by `(city_id,instance_id)`; decisions by `(decision_id,version)` with numeric version ordering. Matching is deterministic: name exact/contains is case-sensitive, no fuzzy matching or locale folding in v1.

A cursor binds caller, tool, normalized filters, limit, context and snapshot; caller repeats the same non-cursor arguments. Servers keep/reconstruct a consistent snapshot for 5 minutes. Unknown/tampered cursor: 400 `invalid_cursor`; changed filters: 400 `invalid_cursor`; expired cursor: 410 `cursor_expired`; changed graph revision: 409 `stale_graph`. City discovery/decision list snapshot changes yield 409 `stale_cursor`. Restart pagination explicitly; never skip/duplicate results silently. Example cursor tokens are fixture tokens, not a production encoding.

Global hard limits: 64 KiB UTF-8 request body, 1 MiB UTF-8 encoded response envelope, 256 characters per identifier, 256 characters per search string, 20 filter types, 100 items/page. Source text: at most 200 lines and 32 KiB UTF-8 per call. Decision content: title 200 characters, statement 4000, rationale 8000, at most 50 node refs and 100 evidence refs. Presentation: at most 50 nodes for focus, 100 edges/101 nodes for a path, 100 operation IDs for clear. `limit_exceeded` rejects excess; never silently truncate a node, decision, source line, or effect request. A list can stop earlier than `limit` to fit the response byte cap and issue a cursor; if even one item cannot fit, return `limit_exceeded`.

Server deadline is 10 seconds for data calls and 5 seconds for presentation/ingestion. `timeout` is 504; the bridge does not blindly repeat effects. No asynchronous job API or 202 acceptance is defined. A 200 effect means it was applied, not merely queued. Disconnect/timeouts can leave effect outcome unknown: use the same idempotency key to recover.

## 4. Scope, effect ownership, and retries

Presentation tools accept `scope: "local" | "everyone"`, default `local`. Initial profile supports only `local` for **all four** tools. Syntactically valid `everyone` produces **422 `not_supported_yet` before any side effect**, with `requested_scope`, `supported_scopes`, and `tool` in details. Unknown scope strings produce 400 `invalid_argument`. Do not fall back to local while reporting shared success.

**Resolved v1 policy: `open_code` remains local-only.** A-01 identifies machine-local source paths/window state and no validated shared-window behavior. Sharing source windows needs a separate reviewed contract change; it is not enabled just because focus/path sharing later works. `focus`, `show_path`, and `clear` reserve `everyone` for a future capability update with server-authoritative recipients and delivery/failure semantics. Such a future update must define those semantics before advertising support; #1050 remains a prerequisite risk for host mode.

`city_status` reports `supported_scopes` per effect and `available` booleans. A headless profile can support graph/source tools but reports presentation unavailable. `local` then yields 503 `presentation_unavailable`. Unsupported scopes are checked before scene availability (after syntax/authentication checks).

Every presentation call requires `idempotency_key` (nonempty string, <=128 characters). Results are cached for 24 hours per authenticated caller + route + instance; normalized arguments including revision/scope are bound to the key. An identical retry returns the original result, with no second effect, even if the graph subsequently changed. Different arguments under the same key return 409 `idempotency_conflict`. Reauthorize before returning a cached result. Effect IDs are server-issued, opaque, scoped to an instance and caller; unload destroys the effects. Do not automatically retry after the cache retention period.

Validate the whole operation before changes; no partial success is allowed in v1. Unexpected failures after application require rollback or an `internal_error` with `details.outcome="unknown"`; the idempotency record must preserve the outcome. Focus/path highlights belong to Ask SEE and do not replace user hover/selection effects. Clear removes only the caller's Ask SEE overlays, not other users' state, graph data, camera pose, or code windows. `open_code` returns a window ID but is not part of overlay clearing.

## 5. Tool definitions

All fields below are required unless a default or “optional” is stated. Common authentication, context, pagination, byte limits, and error rules also apply. Full HTTP requests/responses for every tool and MCP mapping examples are in [examples/exchanges.json](examples/exchanges.json). Field names in braces describe JSON objects, not arbitrary extension points.

### `city_status`

- Input: optional `city_id`, optional `instance_id` (requires `city_id`), and pagination. `{}` discovers all authorized instances; neither selector is a display name.
- Output: `{items:[{city_id,instance_id,name,project_revision,graph_revision,state,node_count,edge_count,capabilities}],next_cursor}`. `state` is `loading|ready|failed`; both revisions and counts are null unless ready. Counts describe loaded nodes/dependency edges. Capabilities is `{query,read_source,decisions,presentation:{focus,clear,show_path,open_code}}`, where the first three are booleans and each effect is `{available,supported_scopes}`.
- Errors: unknown explicit selectors `city_not_found`/`instance_not_found`; unavailable discovery service `service_unavailable`. An empty unfiltered list is success, not 404. Loading/failed cities are status entries, not errors. Cursor errors as above.
- Limits: max 100 instances/page. Example: `{ "city_id":"city-demo" }` returns both fixture instances; select `instance-a` before querying.

### `find_nodes`

- Input: `context`, `query` (string, 1..256 characters), optional `match: exact|contains` (default `contains`), optional `types` (unique nonempty type names; omitted means all), pagination.
- Output: `{context,items:[Node],next_cursor}`. Match against `name` only; use `get_node` for exact IDs. Unknown type filters produce an empty result.
- Errors: context/graph readiness errors; `invalid_argument` for empty query/bad match. Multiple matching nodes are a normal list, not an error. Empty result is success.
- Limits: 20 types and max 100 nodes/page. Fixture query `Process`, `match=exact` returns `svc-a` and `svc-b`; the caller must disambiguate by ID/source/parent before effects.

### `get_node`

- Input: `context`, `node_id`. Display-name selectors are deliberately unsupported.
- Output: `{context,node:Node}`. Hierarchy is `parent_id`; child/dependency enumeration is through `neighbors`.
- Errors: `node_not_found`; `invalid_argument` if a `name` field is supplied. No first-match fallback and no implicit source fetch.
- Limits: one node; global envelope cap. Example: `node_id="svc-a"` returns the alpha `Process` node and its source location.

### `neighbors`

- Input: `context`, `node_id`, optional `relation: dependencies|hierarchy` (default `dependencies`), optional `direction: in|out|both` (default `out`), optional `edge_types` (unique names; dependency mode only), pagination.
- Output: `{context,items:[{edge:Edge,node:Node}],next_cursor}`. Each item is one incident edge with the opposite endpoint; parallel edges remain separate; a self-loop appears once even for `both`. No recursion or transitive closure. In hierarchy mode, `out` yields children and `in` yields the parent.
- Errors: `node_not_found`; `invalid_argument` for `edge_types` with hierarchy. Empty neighborhood is success.
- Limits: one hop, 20 edge types, 100 edges/page. Fixture `svc-a/out/dependencies` returns `svc-b` via `calls-ab`; the reverse is not implied.

### `read_source`

- Input: `context`, `node_id`, optional pair `start_line,end_line` (both or neither), optional `source_revision` (must match the bound snapshot). No arbitrary path input. Omitted lines select the node's full declared range, subject to the same hard limits. Explicit lines may select any lines of the node's bound file.
- Output: `{context,node_id,path,source_revision,start_line,end_line,text}`. `text` uses LF separators, preserves blank lines, and has no added trailing separator. Explicit requests past EOF are rejected, not clamped; content is from the exact declared snapshot.
- Errors: `source_unavailable` for absent location, `source_not_found` for bound file absent, `source_revision_unavailable` for inaccessible historical snapshot, `stale_source` for supplied/bound token mismatch or changed working content, `invalid_range` for invalid bounds or past EOF, `limit_exceeded` for oversized text/range. Never silently substitute the working tree for historical source.
- Limits: 200 lines/32 KiB text; one file. Fixture `svc-a`, lines 1..4 preserves the blank second line; `arch` has no source, while `missing` has a location whose file does not exist.

### `focus`

- Input: `context`, `node_ids` (unique nonempty list), optional `scope`, optional `move_camera` (boolean, default true), `idempotency_key`.
- Output: `{context,operation_id,scope,focused_node_ids,camera_moved}`. Highlight all requested nodes; when requested, frame their combined bounds through the active local camera adapter. `camera_moved=false` only when `move_camera=false`; lack of a requested camera capability is an error. Effects persist until clear or instance unload.
- Errors: `node_not_found`, `node_not_visible` if any target lacks a current rendered object, `camera_unavailable`, `presentation_unavailable`, `not_supported_yet`, idempotency errors. All-or-nothing, including mixed visible/hidden targets.
- Limits: 1..50 nodes. Fixture focus `svc-a` moves the local camera and creates `op-focus`; attempting `everyone` creates nothing.

### `clear`

- Input: `context`, optional `operation_ids` (unique nonempty list; omitted means all owned focus/path overlays in this instance), optional `scope`, `idempotency_key`.
- Output: `{context,scope,cleared_operation_ids}` sorted by ID. Already cleared/unknown IDs are ignored and produce an empty success if none remain; do not reveal another caller's IDs.
- Errors: context, scope, presentation and idempotency errors; `invalid_argument` for an empty explicit list. Ownership cannot be widened through arguments.
- Limits: 100 IDs; no IDs means clear all owned overlays, with `limit_exceeded` and no changes if the result cannot fit the response cap. Example clears fixture `op-focus`. Code windows stay open and camera position is unchanged.

### `show_path`

- Input: `context`, ordered `node_ids`, ordered `edge_ids`, optional `scope`, `idempotency_key`. Explicit dependency path only; no path search or hierarchy inference in this tool.
- Output: `{context,operation_id,scope,node_ids,edge_ids}`. Display these edges/nodes as a local overlay, without moving the camera. Require `len(edge_ids)=len(node_ids)-1` and each edge's source/target to equal consecutive nodes. Parallel edges require their exact IDs. Repeated nodes/edges are rejected in v1 (simple paths).
- Errors: `node_not_found`, `edge_not_found`, `invalid_path` for direction/order/connectivity/repetition, `node_not_visible`, `edge_not_visible`, presentation/scope/idempotency errors. A reverse path is not synthesized.
- Limits: 2..101 nodes, 1..100 edges. Fixture `svc-a -> svc-b` with `calls-ab` succeeds; `svc-b -> svc-a` with that edge is `invalid_path`.

### `open_code`

- Input: `context`, `node_id`, optional pair `start_line,end_line`, optional `source_revision`, optional `scope` (only local supported), `idempotency_key`.
- Output: `{context,scope,window_id,node_id,path,source_revision,start_line,end_line,reused}`. Reuse an Ask SEE window for the same caller/instance/file/revision, otherwise create one. Complete only after content is loaded and the inclusive range is selected/scrolled into view. It reads but never edits source. A valid source binding can open without a rendered node; the implementation must provide a source-only window path instead of relying exclusively on `ShowCodeForPath`.
- Errors: source errors from `read_source`, `presentation_unavailable`, `not_supported_yet`, idempotency errors. `node_not_visible` is not an error for this tool. No source transfer to other clients.
- Limits: selected range <=200 lines; complete file <=2 MiB UTF-8 and <=50,000 lines; reject above that instead of loading an unbounded UI document. Example opens `svc-a` lines 1..4 locally; shared scope is always rejected in v1.

### `decisions`

- Input union: `{operation:"list",city_id,node_id?,limit?,cursor?}` or `{operation:"get",city_id,decision_id,version?}`. Optional `node_id` filters records containing that persistent node reference. Omitted version returns the highest approved version; list returns only the highest approved version per decision. `context`, instance ID, graph revision and `scope` are not accepted: persisted decisions can be read when no city is loaded.
- Output: list `{city_id,items:[ApprovedDecision],next_cursor}`; get `{city_id,decision:ApprovedDecision}`. Historical graph/source refs are preserved and may be stale; reading a decision never rebinds them to current nodes.
- Errors: `decision_not_found`, `city_not_found` (persistent namespace unknown), `decisions_unavailable`, cursor errors, and `invalid_argument` for writes/approval operations. No model-callable approve/save/update operation exists. Missing node filters return empty lists, including references to deleted nodes.
- Limits: 100 records/page; record limits in section 3. Example gets `decision-1` version 1. The reusable fixture's “approved” object is synthetic and provides no real approval evidence.

## 6. Error registry

All tool sections inherit this registry where applicable. Validation order: transport/body bounds, authentication/authorization, argument schema, scope capability, idempotency replay/conflict, context and revision/readiness, semantic checks, execution. Retries reuse their original arguments/key. Do not leak context existence before authorization.

| HTTP | Codes | Meaning / retry policy |
| --- | --- | --- |
| 400 | `invalid_argument`, `invalid_cursor`, `invalid_range`, `invalid_path` | Correct arguments; not retryable unchanged |
| 401 | `unauthenticated` | Authenticate; false |
| 403 | `forbidden`, `approval_unverified` | Caller lacks access, or approval cannot be verified; false |
| 404 | `city_not_found`, `instance_not_found`, `node_not_found`, `edge_not_found`, `source_unavailable`, `source_not_found`, `source_revision_unavailable`, `decision_not_found` | Required entity/source is absent; false |
| 409 | `context_mismatch`, `stale_graph`, `stale_source`, `stale_cursor`, `idempotency_conflict`, `decision_conflict` | Refresh context/restart pagination or use correct content; false |
| 413 | `limit_exceeded` | Lower bounds/page/request size; false |
| 422 | `not_supported_yet`, `node_not_visible`, `edge_not_visible`, `camera_unavailable` | Explicitly change requested operation/capability; false |
| 429 | `rate_limited` | Retry after `details.retry_after_ms` and HTTP `Retry-After`; true |
| 503 | `graph_loading`, `graph_unavailable`, `service_unavailable`, `presentation_unavailable`, `decisions_unavailable` | `graph_loading`/`service_unavailable` retryable true; unavailable capabilities/failed graph false |
| 504 | `timeout` | Retryable true for reads; false for effects whose outcome may be unknown (recover with same key) |
| 500 | `internal_error` | Retryable false; inspect request ID, recover effects with same key |

Graph states: data calls against loading -> `graph_loading`; failed/no usable graph -> `graph_unavailable`. A valid explicit `instance_id` with wrong `graph_revision` -> `stale_graph` when a current revision exists. Headless is not itself a graph-query failure.

## 7. Approved decisions and part B boundary

Part B owns draft creation, editing, transcript/session ordering, authorized-human approval UI, and approval verification. Ask SEE accepts **only immutable approved versions**. A transcript utterance, model output, boolean `approved=true`, or user name inside tool arguments is not approval. Approval of a meeting summary is not automatically approval of every later extracted/edited decision: the authoritative receipt must bind each exact decision content/version or an explicit manifest containing it.

`ApprovedDecision` has these exact required fields (see [examples/approved-decision.json](examples/approved-decision.json) and the reusable [JSON Schema](examples/approved-decision.schema.json)). Schema validation covers structure; receipt authority, matching IDs, timestamp ordering and version progression also require service validation:

| Field | Type / semantics |
| --- | --- |
| `schema_version` | Literal `1.0` |
| `decision_id`, `city_id`, `meeting_id` | Nonempty IDs <=256 characters; one city per record |
| `entry_id` | Server-assigned entry ID, 1..256 characters, unique within the meeting. Its binding to a decision version awaits part B confirmation. |
| `version` | Integer 1..2147483647; strictly next version for an existing decision |
| `title`, `statement`, `rationale` | Strings within section 3 limits; title/statement nonempty; rationale may be empty |
| `node_refs` | Unique `{city_id,project_revision,node_id}` array, 0..50, all matching record city; preserve historical revisions |
| `evidence` | 0..100 unique `{meeting_id,entry_id}` objects matching record meeting; no raw audio or transcript text |
| `created_at` | UTC RFC3339 timestamp ending `Z`, assigned by authoritative part B service |
| `approval` | `{status:"approved",approved_by,approved_at,receipt_id}`; IDs nonempty <=256; `approved_at` UTC RFC3339, >=created_at; `approved_by` is a stable authenticated human principal, not a display name |

Part B ingestion: `POST /v1/decisions/approved`, body `{decision:ApprovedDecision}`. Authenticate as the part B service; verify the receipt against its authoritative approval store over the exact semantic record **excluding the approval object**, plus the stated approver/time/decision version. Object-key order is irrelevant; all values and array order are significant. Receipt is an opaque lookup ID, not a bearer grant. Do not accept client-asserted approval merely because JSON has the correct shape. If verification/store connectivity is unavailable, fail closed with `decisions_unavailable`; unknown or mismatched receipt -> `approval_unverified`.

The exact service identity, receipt-store API and reviewer-authority policy remain **part B review gates**. Production ingestion stays disabled until these are agreed. No hash/signature canonicalization algorithm is implicitly invented here; an implementation choosing signed receipts must add its precise algorithm/encoding to the reviewed contract.

Validate, verify, then atomically persist record and idempotency identity `(city_id,decision_id,version)`. First version is 1, each next version increments by 1. Identical semantic record including approval is an idempotent retry (200); different content under an existing version or a version gap -> 409 `decision_conflict`. No in-place editing, silent replacement or downgrade. A changed statement/evidence/ref set requires a new version and a new human approval receipt. Output `{city_id,decision_id,version,stored:true}`. All constraints apply before persistence; schema violations -> `invalid_argument`, excess -> `limit_exceeded`.

No decision revocation/deletion API is defined in this draft; the owner must explicitly accept immutable approved history or specify revocation semantics before production retention begins. An approved historical node ref may no longer resolve, so ingestion must not require a live city/GameObject. Persistent city registration must still exist. Records with no graph-linked nodes use an empty `node_refs` array.

The December 12 architecture update records merged PRs #1051/#1052 at `4682d33155210250f5056dac79aaa763dca5ef05`. Reuse `VoiceChatTranscriber` and the main-thread `TranscriptLog` seam through an application adapter, with all four lifecycle states and generic network session events. These merges do not supply meeting/entry IDs, approval receipts, authenticated human identity, globally ordered timestamps, or dedicated-server transcript accumulation. Client UTC speech-start time and server-derived player display names are insufficient approval evidence. General host delivery (#1050), general sender validation (#1094), and LiveKit transcription (#1093) remain open findings; all `everyone` examples continue to fail explicitly. This update does not record part B approval.

## 8. Reusable fixture and conformance handoff

[examples/graph.json](examples/graph.json) defines a small transport-neutral fixture (not a GXL exporter or a new runtime format):

- `svc-a` and `svc-b` share name `Process` but have different IDs/files.
- `arch` has no source location; `missing` references a missing file; `hidden` has valid source but no rendered object.
- `root` is parent of all other nodes; directed dependencies include `svc-a -> svc-b -> missing`. No reverse edges are implied.
- `instance-a` and `instance-b` share persistent `city-demo` and `graph-r1`; this tests runtime instance separation without changing persistent identity.
- Source files are embedded as arrays of lines with an empty line, so ranges/blank-line preservation are testable without platform-specific paths.

[examples/exchanges.json](examples/exchanges.json) contains independent request/response cases plus a documented effect sequence (focus, clear). Synthetic request IDs, receipt IDs, window IDs and cursor tokens are test values. [examples/approved-decision.json](examples/approved-decision.json) is a proposed approved-record example, **not an approval of this contract**. [examples/mcp.json](examples/mcp.json) shows successful and failing `tools/call` mappings.

[exemples.json](exemples.json) is a consolidated review bundle of the fixture, exchanges, MCP examples, proposed decision/schema, and integration constraints. It is documentation, not a new endpoint or SEE serialization format. Added rejection cases cover raw transcript ingestion, display names asserted as approval identity, and an unavailable approval verifier.

Run `python docs/ask-see/examples/validate.py` to check JSON consistency, node/edge references, fixture ranges, pagination expectations, directed-path examples, coverage of every tool, and HTTP/MCP envelope parity. This validates documentation fixtures; it does not exercise endpoints, Unity, networking, MCP negotiation, or human approval verification.

Before accepting A-02, the part B owner must record reviewer identity, date, exact contract commit/version and review link in the table above, and confirm: approval granularity/receipt authority; immutable-version and retention policy; session/entry IDs; local code-window policy; reserved sharing scopes; persistence of city/node IDs; source line convention; and fixture compatibility with SEE/Python. Any requested changes must update examples and this document together. Until then, the documentation deliverables are ready, but owner review and schema agreement acceptance criteria remain pending.
