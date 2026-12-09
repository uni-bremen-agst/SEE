# Manual Test Protocol - Meeting Secretary: Live Transcript of the Voice Chat ([#1048](https://github.com/uni-bremen-agst/SEE/issues/1048))

## Purpose and Scope

This protocol documents the manual tests for the live transcript of the
voice chat in SEE ([#1048](https://github.com/uni-bremen-agst/SEE/issues/1048)).
It covers both parts of the work: the transcription itself (speech
recognition, transcript, network) and its user interface (state indicator
and audio settings).

Each player transcribes only their own microphone, locally, with Whisper.
Each recognized sentence is shown to all players with the name of the
speaker. This snapshot documents 60 test cases in seven groups.

Out of scope: the transcription with LiveKit as the voice chat (not
available yet) and VR. The transcription itself is also available in VR,
but the state indicator and the audio settings exist on the desktop only,
and no case of this protocol was executed in VR.

Automated test results are documented separately. A failed manual test is
not automatically a defect of this feature; existing issues of SEE are
recorded as such.

**Execution state:** Results recorded up to 02.12.2026; the expected
results were updated on 09.12.2026 to the current code. The 60 documented
cases include 40 Passed, 1 Failed, and 19 Not tested. All results predate
the merge of master on 09.12.2026 and must be confirmed on the current
head before the merge (see Deviations and Test Run Summary).

## Feature Description

- **Turning it on and off:** Press End (action "Toggle transcription"), or use
  the checkbox **Transcription** in the in-game Settings → Audio. Both do
  exactly the same.
- **Indicator:** A "CC" icon at the bottom left of the screen shows the
  state: grey when the transcription is off, yellow while it is starting
  (the speech model is being downloaded or loaded), green when it is on.
- **What the others see:** "*Name* started the transcription",
  "*Name* (voice): *text*" for each sentence, and "*Name* stopped the
  transcription" appear in the text chat of all players.
- **Language:** German, English, or Auto, chosen in Settings → Audio. The
  choice is saved. It is used the next time the transcription is started.
- **Speech model:** It is downloaded once, the first time the transcription
  is turned on. An internet connection is needed for that.
- **Giving up a start:** Turning the transcription off while it is starting
  cancels the start: no "started" notice is sent. A running download is
  aborted at once and nothing is kept. Loading a model that is already
  downloaded cannot be interrupted; the loaded model is discarded when the
  loading is over. Until then, the icon is grey and the checkbox unchecked,
  and the transcription cannot be turned on again: a notification asks the
  user to wait a moment.
- **Privacy:**
  - The transcription is off at every start. Whether it is on is never saved;
    each player turns it on for the current session.
  - While a player is muted in the voice chat, nothing is transcribed.
  - The audio is processed on the player's own computer and kept in memory
    only; it is never written to disk.
  - The recognized text is not written to the log.
  - Players who join later do not receive what was said before.

## Test Environment

- **Branches:**
  - 1048-meeting-secretary-transcript (transcription)
  - 1048-meeting-secretary-ui (user interface)
- **Commit:** 839205ade4ebfa57007abbb618242525cc7de817 (groups E and F; see the deviations below)
- **Merge commit:** a1dd509896cfc1823d909bdb1cd2a4d2338e9016 (merge of
  1048-meeting-secretary-transcript into 1048-meeting-secretary-ui; see the
  deviations below)
- **Unity version:** 6000.0.67f1
- **Whisper package:** com.whisper.unity 1.4.0
- **Speech model:** ggml-small-q5_1.bin (the default)
- **Voice chat:** Dissonance
- **Tester:** Steve Kazock
- **Platform:** macOS 27.2.1, Apple Silicon
- **Mode:** Unity Editor. For the tests with two players: a macOS build
  (Development Build) as the host and the Unity Editor as the client.
- **Input:** Mouse and keyboard
- **Dates:** Groups A to D on 27.11.2026 and 28.11.2026; groups E and F on
  30.11.2026; group G on 01.12.2026; second execution on the merge commit on
  02.12.2026.
- **Not yet tested:** any commit from 1dea76acbd (merge of master into
  1048-meeting-secretary-ui, 09.12.2026) on.

**Deviations from this environment:**

- Groups A to D were executed on the branch 1048-meeting-secretary-transcript,
  before the commits of the user interface. They were not executed again on
  the commit named above, with the exceptions listed here.
- Case 14 was executed again after annotations such as "[Klack]" were
  filtered out of the transcript.
- Groups E and F were executed on the commit named above.
- Case E-8 executed case 12 again on the commit named above.
- Group G was executed on the branch 1048-meeting-secretary-transcript, each
  case after the commit of the fix it verifies. Cases 7, 17, and 18 were
  executed together with G-6, G-1, and G-4, respectively.
- After 1048-meeting-secretary-transcript was merged into
  1048-meeting-secretary-ui (02.12.2026), groups E, F, and G as well as the
  cases 12, 13, and 24 to 27 were executed again on the merge commit
  a1dd509896cfc1823d909bdb1cd2a4d2338e9016, with the same results.
- On 09.12.2026, master was merged into 1048-meeting-secretary-ui
  (ddfc4d6516, 1dea76acbd). It brought the final version of the
  transcription: the controller was renamed to VoiceChatTranscriber, the
  shortcut moved from J to End (J now opens Ask SEE), giving up a start now
  aborts a running download, and the transcription is also available in VR.
  None of the results in this protocol was recorded on this state. The
  expected results were updated; the cases whose expected behavior changed
  (E-6, E-6b, F-6) were reset to Not tested, and case F-10 was added for
  the new state "stopping". Before the merge into master,
  at least groups E, F, and G must be executed again on the current head.
- The results recorded before 09.12.2026 were obtained with the key J, which
  was bound to the transcription at that time.
- On macOS, the in-game Settings were opened with the comma key (key
  binding modified in the local configuration). The default key is Pause/Break.

## Preparation

1. Verify the actual branch and commit with `git branch --show-current`
   and `git rev-parse HEAD`.
2. Open SEEStart.unity and enter Play Mode.
3. In the start menu, open **Settings** and select **Dissonance** as the
   **Voice Chat**, unless a test case says otherwise. Then choose Desktop
   input and start a Host (or a Client, for the tests with two players).
4. Focus the Game view and close all menus before using shortcuts.

The access paths below use the default bindings from KeyBindings.cs.

| Default key | Effect |
| --- | --- |
| End | Turns the transcription on and off (action "Toggle transcription"). Note: J opens Ask SEE. |
| F5 | Unmutes and mutes the voice chat. A player is muted at the start. |
| F2 | Text chat, in which the transcript is shown. |
| Pause/Break | In-game Settings; then **Audio** for the transcription settings. |

### Folder of the Speech Models

The models are stored in the folder `Whisper` below the persistent data
folder of the application. To test the download, delete the model file
there.

| System | Folder |
| --- | --- |
| macOS | `~/Library/Application Support/University of Bremen/SEE/Whisper` |
| Windows | `%USERPROFILE%\AppData\LocalLow\University of Bremen\SEE\Whisper` (standard path of Unity; not verified) |
| Linux | `~/.config/unity3d/University of Bremen/SEE/Whisper` (standard path of Unity; not verified) |

The default model file is `ggml-small-q5_1.bin` (190,085,487 bytes).

### Notes for macOS

- **Function keys:** On Mac keyboards, F1 to F12 must be pressed together
  with fn (e.g., fn+F5), unless the system is set to use them as standard
  function keys.
- **Microphone permission:** macOS grants the access to the microphone to
  the application that launched Unity. If no request for the microphone
  appears and nothing is recorded, launch Unity from the Terminal, so that
  the request is made for the Terminal. Example (adapt the version of Unity
  and the path of the project):

  ```
  "/Applications/Unity/Hub/Editor/6000.0.67f1/Unity.app/Contents/MacOS/Unity" -projectPath ~/Projects/SEE
  ```

### Two Players on One Computer

- Create a macOS build (Development Build) and start it as the **host**.
  Enter Play Mode in the Unity Editor and join as a **client** (127.0.0.1).
- Wear headphones, so that the microphone does not record the loudspeakers.
- Both instances use the same microphone. Unmute the voice chat (F5) and
  turn the transcription on (End) in only one instance at a time.
- A third player can be started with `open -n <path>/SEE.app`.

## Test Status and Recording

Allowed status values: **Not tested / Passed / Failed / Blocked**.

- **Not tested:** No manual execution has been recorded.
- **Passed:** All applicable steps meet their expected results.
- **Failed:** A reproducible deviation exists; record the exact action and result.
- **Blocked:** Missing prerequisites prevent a valid test; record the blocker.

In the tables below, "X" stands for the name of the player. Unexpected new
exceptions in the Console are failures to investigate. Use a separate
result column for each tester, platform, or run.

## Test Case Index

| Group | Objective | Cases | Passed | Failed | Not tested |
| --- | --- | --- | --- | --- | --- |
| [A](#group-a) | Single player, without speaking | 1–4 | 1 | 0 | 3 |
| [B](#group-b) | Single player, download of the speech model | 5–11 | 3 | 0 | 4 |
| [C](#group-c) | Single player, speaking | 12–23 | 8 | 0 | 4 |
| [D](#group-d) | Two players | 24–32 | 4 | 1 | 4 |
| [E](#group-e) | State and overlay indicator | E-1–E-8, E-6b | 7 | 0 | 2 |
| [F](#group-f) | Audio settings | F-1–F-10 | 8 | 0 | 2 |
| [G](#group-g) | Review fixes | G-1–G-9 | 9 | 0 | 0 |

<a id="group-a"></a>

## Group A – Single player, without speaking

**Objective:** Verify that the transcription stays off, with a clear
message, whenever it cannot be started.

| ID | Steps | Expected result | Result (macOS, 2026-11) |
| --- | --- | --- | --- |
| 1 | Start SEE with Voice Chat = None. Press End. | Notification "The transcription needs a voice chat. Select a voice chat system in the user settings." The transcription stays off. | Passed |
| 2 | Start SEE with Voice Chat = LiveKit. Press End. | Notification "The transcription is not available with LiveKit yet." The transcription stays off. | Not tested |
| 3 | Set `modelFileName` to `../test.bin` in UserSettings.cfg. Start SEE with Voice Chat = Dissonance. Press End. | Notification "... is not a valid file name for a speech model." Nothing is downloaded. | Not tested |
| 4 | Empty the folder of the speech models. Turn the internet connection off. Press End. | A clear error notification: the model could not be downloaded; an internet connection is needed the first time. The transcription stays off, and the folder stays empty. | Not tested |

<a id="group-b"></a>

## Group B – Single player, download of the speech model

**Objective:** Verify that the speech model is downloaded safely on first
use and that a damaged or incomplete file is never used.

**Preconditions:** Voice Chat = Dissonance.

| ID | Steps | Expected result | Result (macOS, 2026-11) |
| --- | --- | --- | --- |
| 5 | Empty the folder of the speech models, with the internet connection on. Press End. | A progress bar "Downloading speech model ...", then "Loading speech model...", then "X started the transcription" in orange in the text chat. The folder contains `ggml-small-q5_1.bin` (190,085,487 bytes) and no `.part` file. | Passed |
| 6 | Press End (off), then End again (on). | "X stopped the transcription"; then the transcription starts again with loading only, without a new download. | Passed |
| 7 | Delete the model. Press End. Turn the network off during the download. | An error notification. Neither a `.part` nor a `.bin` file is in the folder. | Passed (01.12.2026, with G-6) |
| 8 | Delete the model. Press End. Close Unity during the download. Start again and press End. | The `.part` file left behind is deleted, the download starts from the beginning and succeeds. | Not tested |
| 9 | Temporarily change one character of the SHA-256 checksum of `ggml-small-q5_1.bin` in WhisperModels.cs. Delete the model. Press End. | After the download: "... is damaged (wrong checksum)". The folder is empty. Restore the correct checksum afterwards. | Not tested |
| 10 | Replace the `.bin` file with a small text file of the same name. Press End. | Notification "The speech model ... could not be loaded", naming the folder. | Not tested |
| 11 | Set `modelFileName` to `ggml-tiny.bin`. Press End. | The model is downloaded and the transcription starts. A warning "No checksum is known ..." appears in the Console. | Not tested |

<a id="group-c"></a>

## Group C – Single player, speaking

**Objective:** Verify that speech is transcribed only while the player is
unmuted, that noise is not transcribed, and that neither audio nor text is
stored.

**Preconditions:** Voice Chat = Dissonance; the transcription is on.

| ID | Steps | Expected result | Result (macOS, 2026-11) |
| --- | --- | --- | --- |
| 12 | Speak before pressing F5. Press F5 and speak. Press F5 again and speak. | Before F5 (muted): nothing. After F5: "X (voice): ..." appears. After the second F5: nothing anymore. | Passed |
| 13 | With the language German, say a German sentence. With the language English, say an English sentence. | The correct text appears within a few seconds in both cases. | Passed |
| 14 | Stay silent, cough, and tap on the microphone. | No sentence appears. | Passed, after the filtering of annotations such as "[Klack]" |
| 15 | Speak for 25 seconds without a pause. | Two entries appear (the utterance is cut after 20 seconds). | Not tested |
| 16 | Speak for one minute without stopping. | SEE stays fluid. At worst, a warning "An utterance was skipped" appears in the Console. | Not tested |
| 17 | Load a large city while the transcription is running. | No exception. Possibly a warning about lost audio if SEE was blocked for long. | Passed (01.12.2026, with G-1) |
| 18 | Change the microphone in the audio settings. | No exception. | Passed (01.12.2026, with G-4) |
| 19 | Note the frames per second before and during a transcription. Measure the time needed to transcribe a sentence of 5 seconds. | Values to be recorded (no threshold is set); they show the effect of running Whisper on the graphics card. | Not tested |
| 20 | Turn the transcription on and off five times. | The memory used by Unity does not grow by about 200 MB each time (it may be released with a delay). | Not tested |
| 21 | After a few sentences, search for a sentence that was said in the Console and in the log file of Unity (on macOS: `~/Library/Logs/Unity/Editor.log`). | The sentence is not there. | Passed |
| 22 | Leave Play Mode while the transcription is on. | No error from VoiceChatTranscriber or TranscriptNetAction. The known exception of PlayerName.OnNetworkDespawn may still appear. | Passed |
| 23 | Start SEE again. | The transcription is off. | Passed |

<a id="group-d"></a>

## Group D – Two players

**Objective:** Verify that the transcript and the notices reach the other
players exactly once, in both directions.

**Preconditions:** A host (build) and a client (Unity Editor) as described
in Preparation.

| ID | Steps | Expected result | Result (macOS, 2026-11) |
| --- | --- | --- | --- |
| 24 | In the client: press F5, press End, and speak. | The sentence appears at the host. | Passed |
| 25 | Turn the transcription off and mute the client. In the host: press F5, press End, and speak. | The sentence appears at the client. | Passed |
| 26 | During cases 24 and 25, watch both screens. | Each sentence appears exactly once on each screen. | Passed |
| 27 | Turn the transcription on and then off in one instance. | "X started the transcription" and "X stopped the transcription" arrive at the other instance, in orange. | Passed |
| 28 | Say a sentence containing umlauts and, if possible, one containing quotation marks. | The text arrives unchanged at the other player. | Not tested |
| 29 | The listening player uses Voice Chat = None. The other player speaks with the transcription on. | The listening player still sees the sentences in the text chat. | Not tested |
| 30 | A player leaves while their transcription is on. | The other player receives "X stopped the transcription" if the network was still running at that moment. Known limitation: the notice may be missing. | Not tested |
| 31 | After a few sentences, a third player joins. | The third player does not see any earlier sentence. | Not tested |
| 32 | Control of the general network behavior: the client adds a node to a city created by the host. | The node appears at the host. | Failed: existing bug of SEE in host mode, see [#1050](https://github.com/uni-bremen-agst/SEE/issues/1050) |

<a id="group-e"></a>

## Group E – State and overlay indicator

**Objective:** Verify that the "CC" icon of the UI overlay shows the state
of the transcription and that a start can be given up.

**Preconditions:** Voice Chat = Dissonance, unless stated otherwise. For
case E-6, delete the speech model first: the download leaves enough time
to press the key. For case E-6b, the model must be on the computer; press
the key while "Loading speech model..." is shown.

**Affected prefabs:** UI/UIOverlay.prefab (game object TranscriptionStatus).

| ID | Steps | Expected result | Result (macOS, 2026-11) |
| --- | --- | --- | --- |
| E-1 | Start SEE. | The icon is grey. Its tooltip is "Transcription off". | Passed |
| E-2 | Press End. | The icon is yellow while the model is loading, then green. | Passed |
| E-3 | Press End. | The icon is grey. | Passed |
| E-4 | With Voice Chat = None, press End. | A notification appears. The icon stays grey. | Passed |
| E-5 | Delete the speech model. Press End. | The icon is yellow during the whole download, then green. | Passed |
| E-6 | Delete the speech model. Press End, then End again during the download. | Notification "Canceled. The transcription stays off." The download is aborted at once: neither a `.part` nor a `.bin` file is in the folder. The icon turns grey. No "started" notice appears, neither locally nor at the other players. | Not tested |
| E-6b | Press End, End, and End again while the model is loading. | Second press: "Canceled. The transcription stays off." The icon turns grey at once; its tooltip is "Transcription off (canceling the start)". Third press: "The start of the transcription is being canceled. Please wait a moment." The icon stays grey. No "started" notice appears. When the loading is over, the tooltip is "Transcription off", and pressing End starts the transcription normally. | Not tested |
| E-7 | Leave Play Mode while the transcription is on. | No error from UIOverlay or VoiceChatTranscriber. | Passed |
| E-8 | Execute case 12 again. | Same behavior as in case 12. | Passed |

<a id="group-f"></a>

## Group F – Audio settings

**Objective:** Verify that the checkbox behaves like the key End, always
shows the actual state, and that the language is saved.

**Preconditions:** Voice Chat = Dissonance, unless stated otherwise. The
in-game Settings are open on the page **Audio**.

**Affected prefabs:** UI/SettingsMenu.prefab (game objects TranscriptionToggle
and TranscriptionLanguageDropdown).

| ID | Steps | Expected result | Result (macOS, 2026-11) |
| --- | --- | --- | --- |
| F-1 | Open Settings → Audio. | The checkbox **Transcription** is unchecked. The list shows the saved language. | Passed |
| F-2 | Check the checkbox. | Same effect as End: the icon is yellow, then green; the "started" notice appears. | Passed |
| F-3 | Uncheck the checkbox. | The icon is grey; the "stopped" notice appears. | Passed |
| F-4 | With the menu open, press End, and End again. | The checkbox gets checked, then unchecked. | Passed |
| F-5 | With Voice Chat = None, check the checkbox. | A notification appears. The checkbox returns to unchecked. | Passed |
| F-6 | Delete the speech model. Check the checkbox, then uncheck it during the download. | Notification "Canceled. The transcription stays off." The download is aborted at once. The checkbox stays unchecked, the icon turns grey, and no "started" notice appears. | Not tested |
| F-7 | Choose English. Quit SEE and start it again. | The list shows English. | Passed |
| F-8 | While the transcription is on, change the language. | Nothing changes immediately. The new language is used after the transcription was turned off and on again. | Passed |
| F-9 | Leave Play Mode, with the menu open or closed. | No error from SettingsMenu. | Passed |
| F-10 | Check the checkbox. Uncheck it while the model is loading, and check it again before the loading is over. Afterwards, also press End before the loading is over. | After unchecking: "Canceled. The transcription stays off."; the checkbox is unchecked and the icon grey. After checking again: "The start of the transcription is being canceled. Please wait a moment.", and the checkbox returns to unchecked. End gives the same notification; the checkbox stays unchecked. When the loading is over, checking the checkbox starts the transcription normally. | Not tested |

<a id="group-g"></a>

## Group G – Review fixes

**Objective:** Verify the fixes made after the review of the transcription:
audio recorded while muted, interruptions of the microphone audio, a start
canceled when the player leaves, the transcript at the end of a session, and
the measuring of the background noise.

**Preconditions:** Voice Chat = Dissonance. The transcription is on, unless
stated otherwise. For cases G-5 and G-6, delete the speech model first. Case
G-7 needs a host and a client as described in Preparation, and a debugger
attached to the client.

| ID | Steps | Expected result | Result (macOS, 2026-12) |
| --- | --- | --- | --- |
| G-1 | Mute the voice chat (F5) and say a sentence. Unmute and say a second sentence. Repeat this, but say the first sentence while a city is being loaded, so that SEE is blocked for a moment. | Only the second sentence appears in both runs. Nothing of what was said while muted appears. | Passed |
| G-2 | Press End (on), End (off), and End (on). Say a sentence. | The sentence appears. | Passed |
| G-3 | Say two long sentences, separated by a pause. | Both sentences appear completely; neither is cut or missing a part. | Passed |
| G-4 | Change the microphone while the transcription is on. Say a sentence. | No exception. The sentence appears correctly. | Passed |
| G-5 | Press End. Leave Play Mode during the download of the speech model. | No `.part` file is left in the folder of the speech models. No error in the Console. | Passed |
| G-6 | Press End. Turn the Wi-Fi off during the download of the speech model. | An error notification. No `.part` file is left in the folder. | Passed |
| G-7 | In the client, set a breakpoint on the call of `TranscriptLog.Clear()` in Network.cs. Disconnect the host. | The breakpoint is reached in the client: the transcript is cleared at the end of the session. | Passed |
| G-8 | Start speaking, press End, and keep on speaking after the transcription has started. | The sentence appears. | Passed |
| G-9 | Stay silent for one minute. | No entry appears. | Passed |

## Known Limitations

- The "stopped" notice is sent on a best-effort basis when a player leaves;
  it may be missing if the network was already shut down (case 30).
- If the start is given up while the speech model is being loaded (not
  downloaded), the transcription cannot be turned on again until the
  loading is over (cases E-6b, F-10).
- A new language is used only the next time the transcription is started.
- If the user gives up the start during the download, the download is
  aborted and must start from the beginning the next time (cases E-6, F-6).
- If the player speaks without any pause during the first 0.3 seconds after
  the start, in which the background noise is measured, the very beginning
  of the first sentence may be lost.
- The text chat window of SEE is not cleared at the end of a session, because
  it also contains the text chat. Only the transcript kept in memory is
  cleared (case G-7).
- The microphone icon of the UI overlay shows the state of LiveKit only; it
  does not change with Dissonance.
- The transcription is not available with LiveKit as the voice chat yet, and
  not in VR.
- A host does not execute most network actions sent by a client. This is an
  existing issue of SEE, independent of this feature
  ([#1050](https://github.com/uni-bremen-agst/SEE/issues/1050)); the
  transcript is not affected by it (cases 24 to 27).

## Test Run Summary

| Total | Passed | Failed | Blocked | Not tested |
| --- | --- | --- | --- | --- |
| 60 | 40 | 1 | 0 | 19 |

**Tester / platform / date:** Steve Kazock (macOS 27.2.1, Apple Silicon),
using the Unity Editor 6000.0.67f1 and, for the tests with two players, a
macOS build (Development Build) as the host. Groups A to D on 27.11.2026 and
28.11.2026; groups E and F on 30.11.2026; group G on 01.12.2026; second
execution on the merge commit on 02.12.2026.

**Overall result:** 40 Passed, 1 Failed, 0 Blocked, and 19 Not tested.
None of the results was recorded on 1dea76acbd or a later commit (see
Deviations); the three cases reset to Not tested are E-6, E-6b, and F-6,
whose expected behavior changed with the merge of 09.12.2026. Case F-10
is new and covers the state "stopping".
The failed case 32 records an existing issue of SEE in host mode
([#1050](https://github.com/uni-bremen-agst/SEE/issues/1050)), not a defect
of the transcription.

**Fixes retested:** Case 14, after annotations such as "[Klack]" were
filtered out of the transcript. The fixes made after the review, in group G.

**Executed again on the merge commit:** Groups E, F, and G, and the cases
12, 13, and 24 to 27, with the same results.

**Not covered by this run:** Windows and Linux; VR; the 19 cases marked as
Not tested; any case on 1dea76acbd or a later commit; the other cases of
groups A to D on the merge commit of 02.12.2026.

Before concluding a run, keep the results in the tables, the index, and
the totals consistent. A green automated run does not complete a manual case.
