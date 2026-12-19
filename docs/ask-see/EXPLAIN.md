# Ask SEE architecture reconnaissance (A-01)

## Inspection baseline and scope

**A-02 branch baseline.** The delivery branch starts at upstream `master` commit [b156a17c26](https://github.com/uni-bremen-agst/SEE/commit/b156a17c26e89355f8240dbac3dddd148c76cb53), which contains merge `4682d33`. The secretary sources, `TranscriptNetAction.cs` and `ActionNetwork.cs` are unchanged between those commits. References to the local baseline below describe the earlier audit at `10c32abbc2`. Other modules retain their original inspection dates and line references.

- Original inspection on **2026-12-03**, against the user-confirmed target branch **`master`**; upstream transcription/network review updated on **2026-12-12**.
- Inspected commit: **`10c32abbc24e9c98deb40c9a87a5585784c05ca9`** ([permanent tree](https://github.com/uni-bremen-agst/SEE/tree/10c32abbc24e9c98deb40c9a87a5585784c05ca9)); commit date: 2026-11-27.
- Read-only source and Git-history analysis; this report is the only intended change. No checkout, merge, runtime code change, Unity launch, graph export, or networking experiment was performed.
- The pre-existing untracked files `Assets/DefaultNetworkPrefabs.asset`, its `.meta`, `ProjectSettings/ScenePilotPro/`, and `SEE.slnx` are outside the evidence baseline and were left untouched. Tracked files were clean before the analysis. No tracked `AGENTS.md` was found.
- Unity is pinned to `6000.0.67f1` (`ProjectSettings/ProjectVersion.txt:1-2`). Package declarations include OpenAI Unity `8.8.9`, Netcode for GameObjects `2.13.3`, and UniTask `2.5.10` (`Packages/manifest.json:5,7,20`). These declarations do not establish that the packages are installed or that a build passes.

All `path:line` references below are repository-relative and refer to the original inspected commit, except the explicitly identified transcription/thesis branch references and the pinned upstream update in section 7.1. Line ranges identify the implementation to inspect, not runtime test results. The local checkout was rechecked on 2026-12-12 and was then at `10c32abbc24e9c98deb40c9a87a5585784c05ca9`; no fetch, pull, checkout or merge was performed. The December 3 branch snapshots are historical evidence, not current remote heads. Section 7.1 uses GitHub file contents at the merge commit of PR #1052, not those stale local refs. This targeted update does not re-audit unrelated upstream graph or visualization changes.

## Architectural conclusion

SEE already supplies graph data structures, asynchronous graph loading, source-location attributes and indexing, file and Git source access, city rendering, highlighting, and code windows. Ask SEE should reuse these through separate **query/data** and **Unity presentation** adapters. It should not use the rendered scene as its only source of graph facts.

The main constraints are city-scoped identity, the difference between loaded and visible graphs, asynchronous lifecycle changes, source revision/path resolution, and Unity's player-loop dependencies. Secretary transcription is now merged upstream through #1051/#1052, including Koschke's review changes, and is available on the A-02 branch. A general host networking fix must not be inferred from these merges; #1050 remains open. `GraphWriter` exists at the local baseline, but is a GXL exporter with a source-attribute mutation hazard, not a JSON query API.

## 1. Graph loading and queryable data

| Existing component | Evidence | Reuse and constraint |
| --- | --- | --- |
| Graph model | `Assets/SEE/Graphs/Core/Graph.cs:145-178,365-382,558-637`; `Assets/SEE/Graphs/Core/Node.cs:37-63` | Enumerate nodes/edges, look up IDs with `TryGetNode`, inspect attributes, and traverse hierarchy/dependencies without constructing GameObjects. A node ID must be unique within its graph. |
| Provider contract | `Assets/SEE/GraphProviders/GraphProvider.cs:28-42` | `ProvideAsync` takes input data, an `AbstractSEECity`, progress, and cancellation. The provider layer is not a scene-independent interface as currently defined. |
| GXL provider and reader | `Assets/SEE/GraphProviders/GXLGraphProvider.cs:37-42`; `Assets/SEE/Graphs/IO/GXL/GraphReader.cs:35-60,82-124` | The provider gets hierarchy edge types and source base path from the city. The lower-level reader accepts these values directly and exposes a stream-loading overload. Prefer that seam for data-only loading. |
| City load lifecycle | `Assets/SEE/Game/City/SEECity.cs:96-121,326-331,347-386` | `LoadDataAsync` sets `LoadedGraph` via the pipeline; it also uses loading UI, notifications, and cancellation. Do not equate an instantiated city with a ready graph. |
| Loaded versus rendered graph | `Assets/SEE/Game/City/SEECity.cs:150-168,199-225,441-476`; `Assets/SEE/Game/City/AbstractSEECity.cs:623-635` | `VisualizedSubGraph` is filtered by relevant node types. A valid query result in `LoadedGraph` need not have a rendered object. Return visibility separately from existence. |
| Rendering/layout | `Assets/SEE/Game/CityRendering/GraphRenderer.cs:333-364`; `Assets/SEE/Game/City/SEECity.cs:463-476` | Reuse the renderer through the city's normal lifecycle. Drawing creates objects and may add an artificial root; it is not a read-only query operation. |

**Proposed query contract:** enumerate available city/graph contexts explicitly, resolve one context, and read a consistent graph snapshot. Return structured states such as `city_not_found`, `graph_loading`, `graph_unavailable`, and `node_not_found`. Treat `LoadedGraph` as the default knowledge scope; make a visible-only scope explicit. Capture a graph generation/revision with results and reject stale presentation commands after reload, redraw, deletion, or an evolution step. This generation contract is proposed, not already implemented.

## 2. Identity and multiple cities

| Identifier | Stability and actual meaning |
| --- | --- |
| `Node.ID` | Graph-level key, immutable after insertion (`Assets/SEE/Graphs/Core/Node.cs:23-47`). For GXL, `GraphReader.EndNode` prefers `Linkage.Name`, then `Source.Name`; the XML node ID is only used to resolve GXL references (`Assets/SEE/Graphs/IO/GXL/GraphReader.cs:185-251`). Suitable as a persisted graph key **when the producer preserves it**, not a universal symbol identity across projects or revisions. |
| `Source.Name` | Display/source name and fallback import key, not guaranteed unique across cities or revisions (`Assets/SEE/Graphs/Core/Node.cs:54-63`; `Assets/SEE/Graphs/IO/GXL/GraphReader.cs:231-251`). Do not resolve ambiguous short names by taking the first match. |
| Generated node GUID | Nodes added interactively can receive GUIDs (`Assets/SEE/SceneManipulation/GameNodeAdder.cs:25,68-71`). These identify created entities and may be retained by persistence, but cannot be reconstructed from a symbol name. LSP imports can also append GUIDs to resolve clashes (`Assets/SEE/Tools/LSP/LSPImporter.cs:657`). |
| GXL `N0`, `N1`, etc. | Export-local numbering, regenerated by enumeration (`Assets/SEE/Graphs/IO/GXL/GraphWriter.cs:136-150`). Never use as a durable Ask SEE identifier. |
| Table/city runtime key | `CitiesHolder.Cities` maps table names to city GameObjects (`Assets/SEE/Cities/CitiesHolder.cs:8-35`). Table names are random by default; `Respawn` can reuse a supplied name (`Assets/SEE/Game/Tables/GameTableManager.cs:45-48,186-191`). Useful in the current session, not inherently a persistent project identity. |
| GameObject name/reference/instance ID | A rendered node's name is assigned `node.ID` and its `NodeRef.Value` holds the node (`Assets/SEE/Game/CityRendering/NodeRenderer.cs:32-35`). Object references and Unity instance IDs belong to runtime objects; matching names do not prove the city or graph generation matches. |
| Attribute version GUID | `Attributable` generates a version GUID (`Assets/SEE/Graphs/Core/Attributable.cs:63-77`). This is change/version metadata, not a stable entity or project identifier. |

Multiple cities are already supported: each table registers a city after the local player becomes available (`Assets/SEE/Cities/CitySelectionManager.cs:48-60`), and zoom state is kept per city root (`Assets/SEE/Controls/CodeCityActions/ZoomAction.cs:157-173`). `CitySelectionManager` selects the city type to attach to a table; it is not an Ask SEE query-context selector.

**Mapping hazard:** `GraphElementIDMap` is a static, process-wide `Dictionary<string, GameObject>` keyed only by object name (`Assets/SEE/GraphElementRefs/GraphElementIDMap.cs:20,56-71,150-155`). `GraphElement.GameObject()` delegates to it using only `element.ID` (`Assets/SEE/Utils/GraphElementExtensions.cs:72-81`). The city's registration skips a name already present (`Assets/SEE/Game/City/AbstractSEECity.cs:436-444`), while direct map insertion rejects duplicates. Two cities loading identical IDs can therefore resolve ambiguously; city isolation cannot be inferred from this map.

**Proposal:** use `(cityContextId, graphGeneration, nodeId)` for live requests, and a separate persisted `(project/dataset identity, revision, nodeId)` where needed. Resolve inside the chosen city's hierarchy and verify `NodeRef.Value`/owning graph before presenting. Do not assume the global map is sufficient. Keep display names separate from keys and expose ambiguity to the caller. A persistent city identity scheme remains an A-02 decision.

## 3. Source locations and source reading

- `GraphElement` exposes `Source.File`, `Source.Path`, nullable line/column information, and `SourceRange`; if only `SourceLine` exists it constructs a one-line fallback range (`Assets/SEE/Graphs/Core/GraphElement.cs:90-133,141-168,216-250`). Not all nodes have source locations: synthetic roots and architecture nodes must be handled without a fabricated path.
- Relative paths and absolute platform paths are separate operations. `AbsolutePlatformPath()` combines the graph's `BasePath`, directory, and filename (`Assets/SEE/Graphs/Core/GraphElement.cs:184-208`). The city assigns `SourceCodeDirectory.Path` to the graph base path (`Assets/SEE/Game/City/SEECity.cs:118-121`). Paths are machine-dependent and cannot be copied to another client as portable file identities.
- `SourceRangeIndex` maps a supplied path and line to a containing node (`Assets/SEE/Graphs/GraphIndex/SourceRangeIndex.cs:28-43,99-119`). Reuse it for source-to-graph navigation, with a consistent path normalization policy and index invalidation after graph changes.
- `Range` has inclusive starts and exclusive ends (`Assets/SEE/Graphs/Core/Range.cs:8-18`). `FileIO.Read(fileName, fromLine, toLine)` reads **one-based, inclusive** line bounds through a UTF-8 `StreamReader`, returning a truncated/empty result at EOF (`Assets/SEE/Utils/FileIO.cs:14-52`). Adapt these conventions explicitly; an exclusive end with a nonzero character offset may include part of the end line. `FileIO.Read` is internal and uses a Unity assertion, so a separate assembly needs an adapter or an extracted implementation.
- Existing source display handles filesystem and repository history separately: `ShowCode` uses `GitVersionControl.Show` when commit metadata exists, otherwise `EnterFromFileAsync` (`Assets/SEE/Controls/ReversibleActions/ShowCodeAction.cs:275-305`). Ask SEE must preserve this distinction so it does not explain today's working-tree text for a node representing an older commit.
- Syntax-aware reading already exists in `AntlrToken.FromFileAsync`/`FromStream`/`FromString` (`Assets/SEE/Scanner/Antlr/AntlrToken.cs:57-93`). Code windows choose LSP semantic tokens when available and fall back to ANTLR (`Assets/SEE/UI/Window/CodeWindow/CodeWindowInput.cs:419-468`). A plain excerpt reader does not need the window or language-server stack.

**Proposal:** a bounded source-reader adapter returning repository-relative path, revision, line interval, and text. Canonicalize requested paths against the selected source root, reject out-of-root requests, and handle missing files, missing attributes, stale revisions, and invalid ranges explicitly. Preserve blank lines and source numbering. Do not make a UI window a prerequisite for reading source.

## 4. Presentation reuse: camera, highlighting, code windows

| Capability | Existing implementation | Constraint for Ask SEE |
| --- | --- | --- |
| Camera/player movement | `Assets/SEE/Controls/Players/DesktopPlayerMovement.cs:53-93,169-177,207-212,285-287` | The controller owns yaw/pitch, free/orbit state, the focused city plane, player transform, and camera rotation. A focus-node adapter must coordinate that state; directly moving `Camera.main` can be overwritten by input updates. No ready-made node-ID camera-focus API was identified in the inspected movement code. |
| City zoom | `Assets/SEE/Controls/CodeCityActions/ZoomAction.cs:157-198`; `Assets/SEE/Controls/CodeCityActions/ZoomActionDesktop.cs:125-135` | Zoom manipulates city geometry, and reset sends `ResizeNodeNetAction`. It is not equivalent to a local camera move; choose whether Ask SEE changes the shared city or only the requesting user's view. |
| Highlight | `Assets/SEE/Game/Highlighter.cs:28-45,66-90` | `SetHighlight`, glow outline, and overlay reuse Highlight Plus components on GameObjects. Scene/rendering required; define ownership and cleanup so Ask SEE does not clear another interaction's effect. |
| Blink | `Assets/SEE/Game/Operator/GraphElementOperator.cs:127-129`; `Assets/SEE/Controls/Interactables/InteractableGraphElement.cs:51-64` | Existing operators support blinking; hover also uses it. Temporary feedback must coexist with hover/selection and stop when objects disappear. |
| Code window | `Assets/SEE/Controls/ReversibleActions/ShowCodeAction.cs:78-90,248-305,328-339`; `Assets/SEE/UI/Window/CodeWindow/CodeWindow.cs:74,117-130,168-185` | Reuse `ShowCode`, then manage the local `WindowSpace`; the action demonstrates window registration. `ShowCodeForPath` filters for elements with GameObjects and can return null. Source-only results need a separate presentation path if no node is drawn. |
| File content and lifecycle | `Assets/SEE/UI/Window/CodeWindow/CodeWindowInput.cs:419-468`; `Assets/SEE/UI/Window/CodeWindow/CodeWindow.cs:276-323` | File entry is asynchronous; use its completion callback before line navigation/highlighting. Window value objects serialize either text or a file path; a path alone assumes source exists on the receiving machine. |

`master` already includes the code-window null-check fix from PR #1046 (merge `10c32abbc2`, implementation commit `28ee592b0e`). `CodeWindowInput.cs:445-448` guards access to the city-derived LSP handler. This does not remove other scene, prefab, TextMeshPro, or window-manager requirements.

## 5. JSON serialization and GraphWriter status

**Available JSON mechanisms:** network actions serialize through `JsonUtility`, with a type-name prefix, and deserialize via `Type.GetType` (`Assets/SEE/Net/Actions/AbstractNetAction.cs:81-128`). The action code explicitly warns against GameObjects/components in payloads. Graph attributes are dictionaries (`Assets/SEE/Graphs/Core/Attributable.cs:142,186,231`), while nodes/edges reference each other and their graph. Do not serialize the entire live graph as an Ask SEE response or reuse network action deserialization as a model-facing command dispatcher.

Newtonsoft.Json is already referenced by `SEE.Graphs` (`Assets/SEE/Graphs/SEE.Graphs.asmdef:11-17`) and used for application value objects (`Assets/SEE/Net/Util/BackendSyncUtil.cs:94,124-129`). Reuse it for a small, versioned DTO schema containing primitive values, explicit attribute maps, IDs, source locations, and bounded result lists. Use explicit command dispatch and validation; accepting arbitrary CLR type names is unnecessary. The DTO/schema is proposed work, not an existing Ask SEE API.

**GraphWriter is present and actively called:** `Assets/SEE/Graphs/IO/GXL/GraphWriter.cs:26-44` saves GXL/XML, optionally compressed through `Compressor` (`:57-65`). `SEECity.SaveData` calls it (`Assets/SEE/Game/City/SEECity.cs:403-421`). The last commit touching this file at the baseline is `8336645caa96e2dccf56012417da938e4f79462c`; availability is established by its presence at the inspected target, not a planned feature.

Limitations relevant to reuse:

1. XML node IDs are renumbered (`GraphWriter.cs:136-150`); graph attributes have an unresolved save TODO (`:124`). It is not a lossless, versioned JSON snapshot format.
2. Range conversion is intended to write Axivion-compatible start/length attributes and omit character detail (`:286-297`). **Observed code defect:** it copies `IntAttributes`, then removes the original source-range line keys from `attributable.IntAttributes` rather than from that copy (`:292-297`). Saving can mutate the live model and the copy still retains those original keys. Do not call it from a read-only query path. Review/fix separately or export a verified detached copy if export is required.
3. Existing GXL writer/readback tests are available (`Assets/SEETests/Graphs/IO/TestGraphIO.cs:120-142,217-224`), but were not executed here. Their existence is not evidence that the mutation issue or every round-trip case is covered.

## 6. Headless execution boundary

Distinguish a Unity process without a display from a standalone .NET process without Unity:

| Layer | Assessment from source |
| --- | --- |
| Graph traversal, attribute queries, `Range`, `SourceRangeIndex` | Scene-independent data algorithms; strong reuse candidates for data-only tests. See `Graphs/Core/Graph.cs:558-637`, `Graphs/Core/Range.cs:18`, and `Graphs/GraphIndex/SourceRangeIndex.cs:28-43`. This is not a verified standalone build of the whole graph assembly. |
| Graph assembly and GXL loading | `SEE.Graphs.asmdef:22` has `noEngineReferences: false`; report-import configuration files import Unity (`Assets/SEE/Graphs/IO/ReportImports/ParsingConfig.cs:8`). `GXLParser.LoadAsync` switches to the thread pool and **back to the Unity main thread in finally** (`Assets/SEE/Graphs/IO/GXL/GXLParser.cs:179-204,413-416`). No scene is intrinsically needed for graph parsing, but the current async entry point cannot be assumed to complete in an ordinary console app without an appropriate scheduler/refactoring. |
| Source excerpts / DTOs | File stream logic and explicit DTO transformation can run without a scene. Existing `FileIO.Read` still references Unity assertions (`Assets/SEE/Utils/FileIO.cs:29-38`); isolate that dependency for standalone execution. |
| Provider/city loading | `ProvideAsync` accepts a city and `SEECity.LoadDataAsync` uses UI (`Assets/SEE/GraphProviders/GraphProvider.cs:40`; `Assets/SEE/Game/City/SEECity.cs:353-381`). Avoid this route for a standalone query service. |
| City registry, mappings, camera, highlighting, windows | Require instantiated Unity objects, local player, rendering/window infrastructure, and main-thread calls. `CitiesHolder` registration even waits for `LocalPlayer.Instance` (`Assets/SEE/Cities/CitySelectionManager.cs:53-59`). These are optional capabilities for the query layer, not headless prerequisites. |
| Dedicated server | `Network` recognizes `--launch-as-server` and calls `StartServer` (`Assets/SEE/Net/Network.cs:253,317-386,598-619`). This establishes a Unity server mode, not a graph-query service that loads city graphs or owns a player UI. |
| Existing CI | `.github/workflows/main.yml:147` selects EditMode and explicitly notes that PlayMode tests get stuck in batch mode. Do not promise unattended visual or multiplayer verification from the current CI configuration. |

**Recommendation:** begin with graph/source/DTO tests using supplied fixtures and an adapter without scene dependencies. In Unity, construct query snapshots on the main thread and pass detached data to background work. Keep scene actions on the main thread. A-02 must decide whether “headless” means Unity batch mode or an independent .NET service; the latter needs a dependency and scheduling extraction, not just a build flag.

## 7. Secretary transcription: original local baseline (2026-12-03)

**Local `master` at `10c32abbc2`: absent.** `git ls-tree`/source searches find no `MeetingSecretary`, `TranscriptNetAction`, or thesis `DissonancePipeline` implementation at the inspected commit; `Packages/manifest.json` has no Whisper dependency. `git merge-base --is-ancestor <ref> HEAD` returned 1 for each of the three branch tips below during the original audit. These versions were not integrated into that local baseline. They are superseded upstream by the merges documented in section 7.1.

| Inspected local remote-tracking ref | Exact commit | What is present there, not on target |
| --- | --- | --- |
| `origin/1048-meeting-secretary-transcript` | `ee33709303db540b9cbaca0a81c8858305803d6a` | Meeting secretary controller, Dissonance audio abstraction, buffering/segmentation, resampling, Whisper transcription, transcript entries/log, and transcript network action. Whisper Unity is pinned to Git tag `1.4.0` (`Packages/manifest.json:35`). |
| `origin/1048-meeting-secretary-ui` | `2aaacf2ae41804c85a1e7a3cc8a86a8c0ace7c06` | Includes transcription plus UI/state integration. Compared with the transcript snapshot, changes under the secretary directory include controller lifecycle/state handling and `TranscriptionState.cs`. This is a separate inspected version, not a dependency installed on master. |
| `origin/817-bachelor-thesis-conversational-interface` | `748575c9b97ac43966897850052a1651fe54e4cf` | Earlier conversational-interface work. Its `Packages/manifest.json:32` points Whisper to an author's absolute local filesystem path; it is not a reproducible package setup to adopt unchanged. |

The useful integration seam in the transcript snapshot is [`TranscriptLog.Entries` and `OnEntryAdded`](https://github.com/uni-bremen-agst/SEE/blob/ee33709303db540b9cbaca0a81c8858305803d6a/Assets/SEE/Tools/MeetingSecretary/TranscriptLog.cs#L46-L66). Its contract says all members run on Unity's main thread and storage is memory-only (`:11-14`); reset clears subscriptions (`:79-90`). A future Ask SEE adapter should subscribe/unsubscribe with session lifecycle and filter speech versus start/stop notices. It should not start a second microphone capture pipeline.

[`TranscriptNetAction`](https://github.com/uni-bremen-agst/SEE/blob/ee33709303db540b9cbaca0a81c8858305803d6a/Assets/SEE/Net/Actions/TranscriptNetAction.cs#L36-L89) excludes late-join replay, encodes timestamps as UTC ticks, and includes its own host-side delivery workaround. Both inspected #1048 branches contain that workaround. `git diff HEAD <ref> -- Assets/SEE/Net/ActionNetwork.cs` is empty for both: neither snapshot supplies a general transport fix.

The existing master speech path is different: Windows `DictationRecognizer` (`Assets/SEE/Controls/SpeechInputs/DictationInput.cs:1-35,84-90`) and a MonoBehaviour personal assistant using OpenAI (`Assets/SEE/Game/Avatars/PersonalAssistantSpeechInput.cs:22-65`). It is not the secretary's per-speaker Whisper transcript integration.

[Issue #1048](https://github.com/uni-bremen-agst/SEE/issues/1048) was open/reopened at the original inspection; it was closed as completed on 2026-12-09 by the upstream integration. Closure does not establish that all platforms or all changed behavior were tested. For the unchanged local checkout, text input remains the available baseline; an upstream-based implementation can now reuse the merged transcriber through an optional adapter, with the constraints below.

## 7.1. Upstream update after Koschke's review (2026-12-12)

The relevant work by `kozdailyy` is **two PRs for #1048**, which change the dependency findings of this architecture ticket #1057. They are not an approval of the Ask SEE contract or of #1057's report.

| PR | Integration evidence | Availability |
| --- | --- | --- |
| [#1051: live transcription](https://github.com/uni-bremen-agst/SEE/pull/1051) | Merged into upstream `master` on 2026-12-09, merge `85dfc9a053fe993d4d85401b3f5c5920f6e6d18b`; PR head `7ed8ce846fb9cd9d7933e7f88dbd6247e00546dc` | Transcription core, sender completion hook, lifecycle events, speech-start timing and review fixes |
| [#1052: settings/status/test protocol](https://github.com/uni-bremen-agst/SEE/pull/1052) | Merged on 2026-12-09, merge **`4682d33155210250f5056dac79aaa763dca5ef05`**; PR head `ec76abab03409e6ddea99a713ee3b8a055d0bbab` | Settings, status indicator and four-state lifecycle; includes the #1051 integration |
| Local target | `master`, `10c32abbc24e9c98deb40c9a87a5585784c05ca9`, rechecked 2026-12-12 | Neither integration was present at this historical commit |

**Evidence scope:** every source reference in this subsection is at [upstream merge `4682d33155210250f5056dac79aaa763dca5ef05`](https://github.com/uni-bremen-agst/SEE/tree/4682d33155210250f5056dac79aaa763dca5ef05). Koschke's [#1051 review summary](https://github.com/uni-bremen-agst/SEE/pull/1051#pullrequestreview-6255751319) describes the fixes and says he will approve; that entry is recorded as `COMMENTED`, not a formal `APPROVED` review. His [#1052 review](https://github.com/uni-bremen-agst/SEE/pull/1052#pullrequestreview-6260669360) is explicitly `APPROVED`. Merged status and inspected code, rather than a review label alone, establish integration.

### Review changes and their consequences for Ask SEE

| Reviewed change | Pinned implementation evidence | Consequence |
| --- | --- | --- |
| Controller is now `VoiceChatTranscriber`; use one state-changing entry point | `Assets/SEE/Tools/MeetingSecretary/VoiceChatTranscriber.cs:85-92,173-224`; `TranscriptionState.cs:6-30` in the same directory | Use `SetActive(bool)` and `OnStateChanged`. Handle **Off, Starting, Stopping, On**; a request rejected while stopping can emit the unchanged state to restore a checkbox. Do not retain the old `MeetingSecretaryController` name or a three-state assumption. |
| Start cancellation is explicit | `Assets/SEE/Tools/MeetingSecretary/VoiceChatTranscriber.cs:259-301,307-329` | Download cancellation is immediate; native model loading must finish before the model is discarded. `Stopping` means no transcription and no restart yet, not an active recording. Destroy cancellation and observer cleanup remain necessary. |
| Real sender completes transcript actions on the server | `Assets/SEE/Net/Actions/TranscriptNetAction.cs:60-110`; `Assets/SEE/Net/Actions/AbstractNetAction.cs:79-95`; `Assets/SEE/Net/ActionNetwork.cs:103-119,143-155,215-280` | `CompleteOnServer(ulong)` runs before execution/forwarding and can return Unchanged, Changed or Rejected. Transcript actions replace both `Speaker` and `Requester` from the actual sender's player; clients without a player are rejected. The corrected payload is serialized again; fragmented delivery preserves the original sender instead of using a self-RPC. |
| Transport remains independent of application cleanup | `Assets/SEE/Net/Network.cs:35-57,871-904`; `Assets/SEE/Tools/MeetingSecretary/TranscriptLog.cs:55-70,92-109` | Subscribe at the application layer to `OnSessionStarting`/`OnSessionEnded`. `TranscriptLog` registers `Clear` itself; `Network` should not depend on secretary or Ask SEE classes. Session cleanup clears entries, whereas Play-mode `Reset` also clears `OnEntryAdded` subscribers. |
| Speech-start timing replaces transcription-completion timing | `Assets/SEE/Tools/MeetingSecretary/SpeechStartClock.cs:7-20,44-81`; `Assets/SEE/Tools/MeetingSecretary/VoiceChatTranscriber.cs:441,519-539` | Sample offsets recover the beginning of speech. **The anchor is still client `DateTime.UtcNow`**, not Netcode synchronized server time. Do not claim a globally authoritative meeting order; part B still needs a clock/order policy. |
| Key binding and VR attachment corrected | `Assets/Resources/SEEKeyboardActions.inputactions` (`ToggleTranscription`, `<Keyboard>/end`); `Assets/SEE/Game/Avatars/AvatarAdapter.cs:89` | The shortcut is End; the transcriber is attached to local VR players too. This does not imply a VR settings/status UI or completed VR tests. The review also restored the displaced `AskSee` documentation comment. |
| Detection and model acceptance strengthened | #1051 review commits `7a4b922e78`, `567178a68b`, `7057e3e6f4`; `Assets/SEE/Tools/MeetingSecretary/WhisperModelStore.cs:50-82,101-128` | Noise tracking uses every frame and a sliding two-second minimum to recover from louder background noise. Unknown-checksum models are rejected, rather than loaded unverified. Reuse the model store and cancellation path. |
| Mute feedback and filtering trade-offs documented | #1051 review commits `e278796629`, `f560de68a7`; `Assets/SEE/Tools/MeetingSecretary/HallucinationFilter.cs` | Users are told to unmute. The filter can discard genuine short utterances such as a standalone thank-you; transcript text is not a complete or authoritative meeting record. |

The sender-completion change was also inspected as Koschke-authored commit [`d12cc651487b4983d6c178cf5bc491395917f813`](https://github.com/uni-bremen-agst/SEE/commit/d12cc651487b4983d6c178cf5bc491395917f813). His [architectural review](https://github.com/uni-bremen-agst/SEE/pull/1051#discussion_r4852959259) explicitly rejects a dependency from lower-level `Network` onto upper-layer secretary classes. His [namespace remark](https://github.com/uni-bremen-agst/SEE/pull/1051#discussion_r4853143500) cautions against adding unrelated concepts to `SEE.Tools`; it was advice for future work, not a requested namespace migration in this PR. Apply that guidance to the future Ask SEE adapter without relocating existing modules in this documentation task.

### Reusable seam and remaining part B gaps

Use [`TranscriptLog.Entries` / `OnEntryAdded`](https://github.com/uni-bremen-agst/SEE/blob/4682d33155210250f5056dac79aaa763dca5ef05/Assets/SEE/Tools/MeetingSecretary/TranscriptLog.cs#L48-L86), on the Unity main thread, and filter `TranscriptEntryKind.Speech` from start/stop notices. The producer adds its own entry locally before sending; remote entries arrive through the server (`VoiceChatTranscriber.cs:534-552`). A local subscription therefore is not itself proof that every entry went through server validation.

`TranscriptEntry` still contains only `Speaker`, `Text`, `Time`, and `Kind` (`Assets/SEE/Tools/MeetingSecretary/TranscriptEntry.cs:19-53`). It has **no persistent meeting ID, entry ID, authenticated human principal, decision version, or approval receipt**. Server-derived player names are still display names, and duplicate names are possible. The decision/approval schema in `contract.md` remains a proposal awaiting part B agreement; it cannot be populated by treating `Speaker` as approval authority.

`TranscriptNetAction.ExecuteOnServer` adds to the log only on a host with a player, for a remote requester (`Assets/SEE/Net/Actions/TranscriptNetAction.cs:141-148`). A dedicated server forwards these entries but does not accumulate them in `TranscriptLog`; hooking `TranscriptLog.OnEntryAdded` there alone will not implement shared minutes. Part B needs an application-level server ingestion mechanism that preserves transport/application separation and explicit retention/approval rules. Late joiners still do not receive transcript history (`:45`).

Whisper Unity remains pinned to `1.4.0` (`Packages/manifest.json:35`). Dissonance is the implemented audio source; LiveKit returns an unavailable notification (`VoiceChatTranscriber.cs:381-395`). [#1093](https://github.com/uni-bremen-agst/SEE/issues/1093), opened by Koschke and still open on 2026-12-12, tracks the LiveKit adapter, microphone lifetime handling, channel mixing and proper 44.1 kHz resampling. `AudioResampler.MixToMono` remains a follow-up concern; it is not evidence that LiveKit support already exists.

### Validation evidence and its limits

The merged manual protocol is `Documentation/Testing/Issue-1048.md` at the pinned upstream merge. It reports **60 cases: 40 Passed, 1 Failed, 19 Not tested** in its summary (`:382-408`), although its introduction still says 59 (`:13`). The failed case is the general host problem #1050 (`:276`). The protocol explicitly says the recorded results predate the December 9 changes (`:24-28,393-408`); Windows, Linux and VR are not covered by that run. Do not convert merge approval or old test results into a claim that the reviewed version passes those tests. The PR descriptions also retain older three-state/desktop-only wording in places; the merged source and test limitations above take precedence.

This update inspected PR metadata, review discussions, patches, the sender-completion commit, and source files at the pinned upstream merge. No Unity tests, transcription/audio runs, multiplayer sessions, or source updates were performed locally.

## 8. Host networking issue #1050

[Issue #1050](https://github.com/uni-bremen-agst/SEE/issues/1050) was **open** at inspection. The target still contains the reported execution path:

1. `BroadcastActionServerRpc` receives a client action and calls `ExecuteOnServer` (`Assets/SEE/Net/ActionNetwork.cs:91-113`). The base implementation is empty (`Assets/SEE/Net/Actions/AbstractNetAction.cs:70-73`).
2. Client delivery uses `SendTo.NotServer`; the skip guard excludes host/server (`Assets/SEE/Net/ActionNetwork.cs:268-273,372-383`). Thus an action whose effect exists only in `ExecuteOnClient` does not apply that effect to the host's player state.
3. `AddNodeNetAction` implements the client effect (`Assets/SEE/Net/Actions/GraphElement/AddNodeNetAction.cs:52-55`), illustrating the issue. Fragmented delivery has its own server/client paths (`Assets/SEE/Net/ActionNetwork.cs:157-176,395-436`) and must also be considered by a general fix.

**Status:** no general host fix is available on the inspected local target. The #1048 workaround calls `TranscriptLog.Add` on a host only for a remote requester (`TranscriptNetAction.cs:83-89` at the branch commits above); that workaround itself is also absent from the local `master` baseline.

**Upstream recheck, 2026-12-12:** #1050 is still open. At merge `4682d33155210250f5056dac79aaa763dca5ef05`, the per-transcript workaround is present (`Assets/SEE/Net/Actions/TranscriptNetAction.cs:141-148`), but host/server exclusion remains in `Assets/SEE/Net/ActionNetwork.cs:363-370,467-479,491-497`. The new `CompleteOnServer` hook corrects transcript identity; it is not a general host-side execution fix. [#1094](https://github.com/uni-bremen-agst/SEE/issues/1094) separately tracks validating `Requester` for every action and is still open. The default completion hook leaves other actions unchanged (`Assets/SEE/Net/Actions/AbstractNetAction.cs:92-95`; `Assets/SEE/Net/ActionNetwork.cs:143-147`). Shared Ask SEE commands must account for **both** delivery (#1050) and authoritative sender identity (#1094), including window-sharing/selection effects. These findings do not alter the original local GraphWriter analysis.

The [issue discussion](https://github.com/uni-bremen-agst/SEE/issues/1050#issuecomment-7307997953) leaves the intended level of host support open and warns that drawable actions maintain server state, so blindly calling every client effect on the host can execute actions twice. Explicit recipients, fragmented payloads, and late-join synchronization also require review. Dedicated-server operation has no player on the server and is a distinct topology; this source analysis does not certify its full behavior.

**Ask SEE consequence:** local graph queries can proceed independently. Shared highlighting, code-window synchronization, or future collaborative commands cannot assume host/client equivalence. Decide whether A-02 is local-only, dedicated-server-supported, or explicitly dependent on a validated #1050 fix. Do not patch this transport incidentally in the Ask SEE adapter.

## 9. Proposed component diagram

Dashed arrows are optional integrations. Boxes marked **new** are proposals, not existing classes. The data core consumes detached graph/source context; only the Unity adapter owns scene references.

```mermaid
flowchart TD
    Text["Text request UI — new"] --> Core
    Transcript["Secretary TranscriptLog — merged upstream #1051/#1052; available on A-02 branch"] -. optional input .-> Input["Transcript adapter — new"]
    Lifecycle["Upstream Network session events"] -. application subscribes .-> Input
    Input --> Core["Ask SEE coordinator and validated query/tool DTOs — new"]
    Core --> Query["Graph query and source service — new; no scene references"]
    Registry["City context adapter — new"] --> Snapshot["Versioned graph snapshot / ID resolver — new"]
    Cities["Existing CitiesHolder and AbstractSEECity.LoadedGraph"] --> Registry
    Snapshot --> Query
    Reader["Existing GraphReader and graph algorithms"] --> Snapshot
    Query --> Source["Source adapter — new"]
    Source --> Files["Existing FileIO / GitVersionControl; optional tokenizers"]
    Core --> Result["Answer + source citations + bounded DTO results — new"]
    Core -. validated presentation request .-> Presentation["Unity main-thread presentation adapter — new"]
    Presentation --> Scoped["City-scoped NodeRef / GameObject resolver — new"]
    Scoped --> Effects["Existing Highlighter / operators / ShowCodeAction"]
    Presentation --> Camera["Desktop movement / XR-specific focus policy"]
    Presentation -. optional shared effects .-> Network["NetActions / ActionNetwork; #1050 and #1094 unresolved"]
```

Queries should return evidence-bearing DTOs before presentation. A headless adapter may report `presentation_unavailable` while still returning an answer. Do not silently drop valid graph results merely because rendering, camera, or code windows are unavailable.

## 10. Review before A-02: open decisions and implementation risks

This is the source-based architectural review; product/team decisions below remain open. No external design approval is implied.

| Decision / risk | Proposed direction | Evidence / verification needed before implementation relies on it |
| --- | --- | --- |
| Query scope and identity | Explicit city selection; loaded graph by default; generation-qualified node keys | Same graph loaded in two cities, identical short names, filtered-out nodes, deleted/reloaded city. Resolve ambiguity without selecting another city's object. |
| Graph consistency | Capture detached query data; invalidate cached indexes/results on changes | Exercise graph mutations and evolution transitions during a request; verify no stale GameObject or graph references. |
| Headless definition | Choose Unity batch or standalone .NET explicitly | Minimal graph-load/query fixture without a scene; verify completion of the UniTask main-thread return. Standalone extraction must inventory non-core graph imports. |
| Source semantics | Preserve revision, paths, line bases, half-open ranges, and blank lines | Missing source attributes/files, historical Git content, Windows/Unix paths, out-of-root requests, EOF and partial-line ranges. |
| Output schema | Small versioned DTOs, bounded results and excerpts, explicit errors | Round-trip dictionaries/null ranges without serializing cycles or Unity objects; define maximum output size and pagination. |
| GraphWriter mutation | Keep export out of query execution; separate corrective work if needed | Compare all source attributes before/after export and verify round-trip meaning on a detached fixture. |
| Visual side effects | Local presentation by default; coordinate camera and highlight ownership | Hover/selection coexistence, delayed code-window content, absent rendering, desktop versus XR focus behavior. |
| Transcription dependency | Reuse upstream `VoiceChatTranscriber`/`TranscriptLog` on the A-02 branch; keep a text-input fallback | Merges recorded in section 7.1. Verify all four states, cancellation, session events, local versus server-validated entries and platforms. LiveKit remains #1093. |
| Secretary evidence/approval | Part B supplies persistent session/entry identity and explicit human approval | Neither display names nor client UTC speech-start timestamps establish human authority or global ordering. Dedicated-server transcript accumulation is not implemented by the host-only log hook. |
| Multiplayer scope | Explicit topology decision; no implicit #1050 or #1094 fix assumption | If shared actions are included: host + client and dedicated server + two clients; real sender completion, de-duplication, recipients, fragmented messages, drawable effects, and late join. |
| External model/backend use | Keep provider configuration and command validation outside graph model | Decide what source/transcript data may leave the client, cancellation/error behavior, and whether responses can request local presentation. No transport/provider choice is established by this reconnaissance. |

## Validation and handoff

Evidence collected: clean tracked-file baseline, target commit and branch, numbered source inspection, Git history and ancestry checks, comparison of both #1048 transport implementations with the target, and live issue bodies/comments for #1048/#1050. This establishes implementation availability and architectural constraints only. Existing tests were located but no Unity, headless, GXL round-trip, transcription, or multiplayer tests were run for this documentation-only ticket.

A-02 can build on existing graph/source functionality once its city identity, query scope, headless target, and presentation/network boundary are decided. The December 12 update establishes that transcription and UI were merged upstream, with Koschke's reviewed changes, at the commits in section 7.1. Both merges are included in the A-02 branch baseline. The general host fix (#1050), general sender validation (#1094), LiveKit transcription (#1093), and part B approval/meeting-evidence integration remain separate open work. Neither these PR approvals nor this source review approves the proposed Ask SEE contract.
