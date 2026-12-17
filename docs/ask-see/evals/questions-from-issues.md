# Ask SEE evaluation: questions from closed issues (DRAFT)

Questions and answers by Alper (trial set of 12 questions from closed SEE issues). Line numbers were re-checked against branch `master`, commit `e02da6bbd6`; the original numbers were taken at commit `2da470b01c`. Line numbers are only valid for that commit. Re-check them before use.
AI disclosure: line numbers re-checked with Claude by a search in the repository; the author must re-verify before submitting.

How to read this file
- Questions come from closed SEE issues. Code identifiers that would point straight at the fixed code were left out of the wording; user-facing names from the issues (Property Window, UserSettings, EchoFace, HelpMenu) were kept.
- Answers are the classes and methods changed by the fixing PR (C# under `Assets/SEE` only).
- **Bold** = primary location (the core of the fix). A "top-5" hit means a primary location is among the answer's first 5 locations.
- "re-check" = the original line number no longer matches `master` and no new number was confirmed.
- Do not show the answers to description writers or answer agents.
- Scoring: this set was first scored with the top-5 hit rule. Decide one scoring rule for all question files before the first run (see questions-draft.md).

---

## Q1: #965 (fixed by PR #966)
**Question:** The callback-registering methods (OnComplete, OnKill, ...) of the combined operation callback do not chain callbacks, so nodes moved during a transition are not re-parented. Where is this handled, and why does it happen?

**Answer:**
- **`Assets/SEE/Game/Operator/AndCombinedOperationCallback.cs:145` OnComplete; :159 OnKill; :104 HandleSingleCallback** (also OnPlay/OnPause/OnRewind/OnStart/OnUpdate, lines 173-229)
- `Assets/SEE/Game/Operator/IOperationCallback.cs:11` (contract doc)
- `Assets/SEE/Game/CityRendering/TransitionRenderer.cs` MoveAsync and AnimateNodeMoveByLevelAsync (re-check: old lines :900 and :806)
- Also `DummyOperationCallback.cs`, `TweenOperationCallback.cs` (same chaining change)
- Why: OnComplete/OnKill replaced the stored callback instead of adding to it.

## Q2: #952 (fixed by PR #953)
**Question:** Why does the transition renderer have problems with edges that it creates on demand during a transition?

**Answer:**
- **`Assets/SEE/Game/CityRendering/TransitionRenderer.cs:742` AddNewEdges** (inverted if-condition); :640 ApplyLayout
- **`Assets/SEE/Components/GameEdges/SEESpline.cs:602` CreateOrUpdateMesh; :758 UpdateMaterial** (assumed the grandparent is the code city)

## Q3: #931 (fixed by PR #932)
**Question:** In an evolution city, why does the tooltip show outdated data for a node after moving on to the next version?

**Answer:**
- **`Assets/SEE/Game/Operator/NodeOperator.cs:81` Node property** (cached graph node, never refreshed); :659 OnEnable
- Why: the cached graph node goes stale; it should come from the game node's NodeRef.

## Q4: #904 (fixed by PR #905)
**Question:** Why does the Property Window throw an InvalidCastException when inspecting a node from CodeFacts.gxl.xz?

**Answer:**
- **`Assets/SEE/UI/Window/PropertyWindow/PropertyWindow.cs:400` AddNestedAttribute; :456 CreateNestedGroups; :383 SplitInAttributeGroup**; DisplayGroup (re-check: old line :565, calls now at :471 and :572)
- Why: a metric path is used both as a leaf value and as the parent of another metric.

## Q5: #898 (fixed by PR #900)
**Question:** Why are the UserSettings not saved properly when the built application quits (the file ends after `gameScene`)?

**Answer:**
- **`Assets/SEE/UserSettings/UserSetting.cs:160` OnApplicationQuit; :170 OnEnable; :179 OnDisable; :282 Save; :369 Save(ConfigWriter)**
- `Assets/SEE/Net/Network.cs:911` Save (the old answer named AddressInfo.Save at :911 and Restore at :939; Restore not re-checked)
- Why: on quit, Network.ServerPort reads the NetworkManager.Singleton, which has already been destroyed.
- Note: the PR changed UserSettings.cs, but that code has since moved to UserSetting.cs.

## Q6: #880 (fixed by PR #881)
**Question:** Why does animating the avatars' hand movements with MediaPipe cause a NullPointerException in multiplayer?

**Answer:**
- **`Assets/SEE/Game/Avatars/AvatarHandAnimationsSync.cs:186` LateUpdate; :230 CaptureFromHandsAnimator; :175 Awake; :387 ToggleHandAnimatios**
- `Assets/SEE/Game/Avatars/HandsAnimator.cs:272` Initialize
- `Assets/SEE/Game/Avatars/BodyAnimator.cs:284` LateUpdate; :476 ToggleHandAnimations
- Why: HandsAnimator is initialised only on keypress, but the sync script uses its values before then.

## Q7: #857 (fixed by PR #858)
**Question:** Why can source code not be shown ("InvalidOperationException: Unknown token type: /NUMBER" in the lexer)?

**Answer:**
- **`Assets/SEE/Scanner/Antlr/AntlrTokenType.cs:21` FromAntlrType**
- **`Assets/SEE/Scanner/Antlr/AntlrLanguage.cs:68` Ignored; :594 FromFileExtension**
- `Assets/SEE/Scanner/TokenType.cs:8` (not re-checked)
- Why: the token type (e.g. /NUMBER) is not mapped for the language, so FromAntlrType throws.

## Q8: #778 (fixed by PR #814)
**Question:** Why does centering the city after zooming in (key R) not work, and why does zooming into a hovered object (key G) not work?

**Answer:**
- **`Assets/SEE/Controls/CodeCityActions/ZoomActionDesktop.cs:24` Update** (R = reset, G = zoom into; checks cursor focus)
- `Assets/SEE/Controls/CodeCityActions/ZoomAction.cs:150` PushResetCommand; :130 PushZoomCommand
- **`Assets/SEE/Gizmos/CityCursor.cs:90` AnyHoverIn** (hover to focus); :37 Start
- `Assets/SEE/Gizmos/Cursor3D.cs:160` AddFocus; :140 HasFocus
- `Assets/SEE/Controls/KeyActions/KeyBindings.cs:200` Reset (R); :202 ZoomInto (G)

## Q9: #791 (fixed by PR #796)
**Question:** Why is there a MissingReferenceException for the VideoPlayer in the HelpMenu when a second video starts?

**Answer:**
- **`Assets/SEE/UI/HelpSystem/HelpSystemEntry.cs:285` ShowEntry; :153 StartDesktop; :379 Close; :47 IsPlaying; :172 SetUpHelpSystemEntryAndSpace**
- Old numbers were :280, :148, :342, :47, :167.

## Q10: #606 (fixed by PR #609)
**Question:** While nodes are being moved, the sound plays continuously. Where is this sound triggered?

**Answer:**
- **`Assets/SEE/Controls/ReversibleActions/MoveAction.cs:114` Update** (pickup sound at :167, drop sound at :275)
- `Assets/SEE/Controls/Interactables/InteractableObject.cs:489` SetGrab
- Note: when the PR was merged the file was Controls/Actions/MoveAction.cs and the code was in GrabbedObject.

## Q11: #1003 (fixed by PR #1004)
**Question:** Where is the shortcut for the EchoFace animations defined (it clashes with the Unity Recorder's F10)?

**Answer:**
- **`Assets/SEE/Controls/KeyActions/KeyBindings.cs:277` Register(KeyAction.ToggleEchoFace, ...)**

## Q12: #694 (fixed by PR #713)
**Question:** Where is player movement handled, and how can the player leave the office scene through walls or the floor?

**Answer:**
- **`Assets/SEE/Controls/Players/DesktopPlayerMovement.cs:98` Start** (sets up CharacterController collider, excludeLayers at :107); **:170 Update** (moves the player via controller.Move at :301)
- Note: this file has since moved from Controls/ to Controls/Players/.

---

## Dropped from the set
- #709 JaCoCo path prefix: JaCoCoImporter no longer exists in master.
- #827 CC4 eyes: the C# diff was incidental; the fix was in assets.
- #926 Rectangle packing hang: the PR touched 26 files with refactoring mixed in, so there is no clean ground truth.
