# PulseCast Roadmap: Beyond OBS

## Status note (added Dec 30, 2026)

- On Dec 8, 2026, Colin made this roadmap the official, active build plan. That replaced the original "Plan only" restriction below.
- The source of truth is now https://github.com/bosswinner3000-wq/pulsecast. GitLab issues and merge requests below are historical.
- Milestones 1 through 5.5 are merged into `main` (`ed89042b74816df664d22bb8d77317f91e1278d0`). Phase 6 is under way. "Today" and "in progress" below describe Dec 5, 2026. See PROGRESS.md for current status.
- Milestone 5.5 (publish-ready UI/UX polish) was added after this roadmap was written, along with one batched hardware pass before Phase 6.
- Stream keys may now be saved with an opt-in, off-by-default DPAPI "Save key for reuse" option, which replaces the "never written to disk" rule below.
- The A/V drift limit in `docs/MILESTONE-1.3.md` is now 33 ms, not the 10 ms below.
- PulseCast Remote was built as a local web page paired by code, not a native app with QR pairing.
- On Jan 1–2, 2027, Colin approved the Release 1.0 scope. The Release 1.0 gate and Beyond 1.0 sections were amended to match, with short notes in the coverage table, 5.3, and 5.4. Where the gate and older text differ, the gate wins.
- The rest of this file is the original roadmap text.

PulseCast's full milestone plan, from today's Milestone 1.3 capture work to a 1.0 release and beyond: numbered milestones, each with a goal, scope, the OBS complaints it answers, and done-when criteria. All eight mapped OBS complaints now have a planned milestone. As of 5 December 2026, America/Chicago.

> **Plan only (original note):** This page is a plan. It does not authorize code, branches, commits, issues, or comments in the repo. Sizes are order-of-magnitude ranges for a small team, not dates. No performance numbers here are measured results. A file named plan.md is cited in GitLab issues #5 and #6 but is not in the repository; this page only uses what those issues and the milestone docs actually quote. OBS facts come from the OBS Complaints, Mapped to PulseCast Page, compiled on 5 December 2026.

## What PulseCast 1.0 will look like

Design previews of the finished app, one per planned screen. The drawn mockups are only on the original page. Names, numbers, and layout are illustrative.

### Main studio window

- **Delivered by:** 1.5 One-click Go live, 2.1 Large honest preview, 3.1 Layouts and sources, 4.1 Mixer
- **What it shows:** The preview is the biggest thing in the window and matches what viewers see. Three layouts, a short source list, a slim mixer, one big Go live button, and a health strip in plain words.
- **OBS complaint it answers:** Steep learning curve and confusing UI; encoder, bitrate, and settings jargon

### Add a source

- **Delivered by:** 1.5 First-run guide, 3.1 Layouts and sources, 3.2 Cameras and capture cards, 3.3 Phone as a source
- **What it shows:** A short list of plain names instead of a technical catalog. Devices appear by name the moment they are plugged in, with only the modes they report.
- **OBS complaint it answers:** Steep learning curve and confusing UI; plugins for everyday features; no built-in phone-as-a-source

### Plain-words overload warning

- **Delivered by:** 1.6 Steady under load, with telemetry from 1.4
- **What it shows:** One plain sentence about what is wrong, one recommended step with its cost stated, and a promise that nothing changes until the user chooses. A post-stream summary lists the events.
- **OBS complaint it answers:** Dropped frames and encoder overload

### A/V sync and stream health

- **Delivered by:** 1.3 measured skew baseline, 1.4 telemetry, 4.2 Audio sync and filters
- **What it shows:** A sync status per source from measured values only, filter delay compensated automatically, a manual offset behind Advanced, and live health tiles for bitrate, frames, drops, and encoder load.
- **OBS complaint it answers:** Audio sync and filter complexity; dropped frames and encoder overload

### Horizontal plus vertical dual output

- **Delivered by:** 2.3 Vertical canvas, 5.2 Second destination and dual output, 1.6 overload handling
- **What it shows:** A landscape canvas and a portrait canvas built from the same layers, each sent to its own destination with its own status, so one can reconnect without ending the other.
- **OBS complaint it answers:** Plugins still required for everyday features

### PulseCast Remote on the phone

- **Delivered by:** 5.4 PulseCast Remote app, with pairing from 3.3 and status from 1.6 and 4.2
- **What it shows:** Pair by QR code on the same Wi-Fi, then switch layouts, mute, and Go live or Stop from the phone, with live status.
- **OBS complaint it answers:** No official mobile remote app

### Update and one-click rollback

- **Delivered by:** 6.1 Installer and quiet updates, 6.2 Update safety and plugin compatibility
- **What it shows:** Staged updates that wait until the stream is over, a plain check list before anything changes, and a rollback button that restores the previous version and its settings.
- **OBS complaint it answers:** Updates that break setups

## Three design rules

Beating OBS on feature count is the wrong goal. PulseCast should be simpler than OBS, less confusing than OBS, and built around a big, honest preview. Capability is added only when it still fits these rules, and every milestone below is checked against them.

- Simpler than OBS, not just more capable
- Fewer menus and concepts. Sensible defaults that work out of the box, including an auto-detected hardware encoder and a one-click Go live control. Advanced options stay hidden until needed.
- Less confusing than OBS
- Plain-English labels, not jargon. Say Your screen, not Display Capture; say Video quality, with the bitrate number beside it, not CRF up front. The next step is always visible. A short first-run guide picks screen, mic, and platform and gets the user live.
- Big, honest preview
- The preview is the dominant part of the main window, not a small pane. It shows the full composited output — camera plus screen — exactly as viewers will see it. Settings sit around it and must not shrink it.

Today's Milestone 1.3 window only has a preview placeholder that says there is no live compositor yet. The large WYSIWYG preview is delivered in Milestone 2.1, after the composition path from 1.4 exists.

## Where it stands today

Status as of 5 December 2026, America/Chicago, from the GitLab repo and the project's own run reports. Merge requests !13 (WGC and WASAPI capture) and !15 (WASAPI crash fix) are merged. The hardware soak is in progress on the Dell laptop.

| Item | Status | Notes |
|---|---|---|
| Milestone 1, 1.1, 1.2 | Done | On main. 1.2 has a 30-minute synthetic RTMP soak, 20 start/stop cycles, and an operator RTMPS cert test. |
| Milestone 1.3 capture | In progress | WGC display/window capture, WASAPI mic and desktop audio, CPU named-pipe bridge into FFmpeg. !13 and !15 merged. Soak pass 1: Privacy off 12/12 cycles and receiver decode passed; the picker and the 60-minute A/V sync leg were not run. A second pass is in progress. |
| Picker layout fix | In review | The Pick button was clipped at the default window size. Fix is MR !17, waiting on CI. |
| A/V skew tooling | In review | MR !16, goes through CI before the 60-minute sync leg runs on the Dell. |
| Milestone 1.4 composition | In progress | Branch adds D3D scale/crop/letterbox, Auto encoder policy, and pipeline telemetry (MR !14, open when last read on this page). Camera overlay is deferred until a source and picker contract exists. Vendor GPU encode evidence: not run. |
| The app window | Built | One WinForms window: stream URL, masked key, encoder, bitrate, input kind, pick-source, Privacy off, session Start/Stop. Dark and light themes. |
| Live preview | Placeholder only | Copy in the 1.3 UI: no live preview compositor in 1.3. |
| Hardware encode | Listed, not proven | 1.3 lists NVENC, QSV, AMF, and x264 (x264 default). 1.4 adds Auto (NVENC then QSV, AMF, x264) but still feeds FFmpeg over CPU pipes. Native texture submission is deferred. |
| RTMPS in the product | Gap | 1.2 proved a trusted FFmpeg can verify certificates. PulseCast does not yet pass TLS verify flags for rtmps:// destinations. |

**Architecture already written down:** Capture → Queue → GPU Compositor → Hardware Encoder → RTMP Output. The 1.3 path is still an honest CPU bridge after a GPU-to-CPU readback, and the code does not claim zero-copy. Stream keys stay ephemeral and are never written to disk.

## What the repo already plans

Later milestones on this page extend beyond the committed docs. They must not contradict them.

| Already in the repo or issues | This plan adds |
|---|---|
| 1.3 finish: hardware soak, picker proof, A/V skew targets (≤50 ms after ≤5 s, change ≤10 ms) | First-run guided setup and a settings model with one Advanced toggle (1.5) |
| 1.4 (#6, !14): D3D composition, Auto/manual encoder policy, telemetry, predeclared FPS / P95 ≤150 ms / drops ≤1% | A large WYSIWYG preview as the main window and a real multi-layer overlay graph (2.1, 2.2) |
| Camera overlay: deferred from the earlier 1.4 scope until a source and picker contract exists | Camera layer in 1.4 once that contract exists; camera, capture-card, and phone-as-a-source support in 3.2 and 3.3, including high-def modes and Use my phone in basic settings |
| 1.5, named in #6 as out of scope for 1.4: reconnect and recording | Replay buffer, virtual camera, studio mode, transitions, hotkeys, multistream (5.x) |
| ARCHITECTURE.md future: local recording and WHIP | SRT, scene system, source management, audio mixer, OBS import, plugins, installer |
| README MVP: simple UI, RTMP/RTMPS, hardware encode, OBS benchmarks, native Windows capture | The three design rules above, as the test for every later feature |

## Milestone order

Milestone 1.x is the committed Phase 1 finish. 2.x through 6.x extend it and turn the earlier phases A–F into numbered milestones. Audio (4.x) can start once the 1.3 audio path is stable. Product (6.x) waits until the source and output APIs are boring.

**Order:** 1.x Foundation -> 2.x Preview -> 3.x Sources -> 4.x Audio -> 5.x Outputs -> 6.x Product -> Release 1.0 gate -> Beyond 1.0.

## Complaint coverage

The eight complaints from the OBS Complaints, Mapped to PulseCast Page, ranked there by how often and how loudly they appeared. Before this plan, the Page marked three as Addressed, four as Partly, and one (the mobile remote app) as Not covered. Every row is now Planned, and New marks a gap closed by an addition in this plan.

| Complaint | Status | Milestones | What closes it |
|---|---|---|---|
| Steep learning curve and confusing UI | Planned | 1.5, 2.1, 3.1 | First-run guide and one-click Go live, a big honest preview, and a few plain layouts instead of scenes and docks. |
| Encoder, bitrate, and settings jargon | Planned | 1.4, 1.5 | Auto encoder by default; Video quality in Basic; encoder names and rate control behind one Advanced toggle. |
| Plugins still required for everyday features | Planned | 2.3, 5.2, 5.3 | New: a built-in vertical canvas (2.3) and a second destination or dual output (5.2), plus a replay buffer as a native toggle (5.3). The virtual camera output is post-1.0 and not built. |
| No official mobile remote app | Planned | 5.4 | New: a local PulseCast Remote web page that controls layouts, mute, and Go live. The native phone app is post-1.0 and not built. Phone as a camera stays in 3.3. |
| No built-in phone-as-a-source | Planned | 3.3 | Use my phone in Basic settings: USB webcam mode, Windows connected camera, and a no-install browser page over Wi-Fi. |
| Audio sync and filter complexity | Planned | 1.3, 4.1, 4.2 | A measured A/V skew baseline (1.3), a plain mixer (4.1), and New: filter-latency compensation, a visible sync status, and a manual offset in Advanced (4.2). |
| Dropped frames and encoder overload | Planned | 1.4, 1.6, 6.3 | Telemetry (1.4), New: overload and dropped-frame handling in plain words (1.6), and a written, then published, OBS benchmark (6.3). |
| Updates that break setups | Planned | 6.1, 6.2 | Installer and quiet updates (6.1), and New: a plugin-compatibility policy plus one-click update rollback (6.2). |

Every row is Planned, not shipped. A Planned row says a milestone exists to close the gap; it does not say PulseCast already beats OBS there.

## First-run experience

This lands in Milestone 1.5, as soon as 1.3 is solid enough to go live for real, so new users never have to learn the current operator form (URL, raw encoder names, bitrate in kbps) just to start.

**Goal:** a short guided setup, a handful of steps, that picks Your screen, your mic, and a streaming platform, then offers Go live. Defaults do the rest: Auto encoder, default desktop audio, a sensible Video quality. The stream key is still typed or pasted and never saved. If something is missing, the next step is the only highlighted action, not a hunt through menus.

**When:** Starts in 1.5, refined as preview and devices land

**Depends on:** A working 1.3 publish path and, for Auto encode, the 1.4 encoder policy

**How it stays simple and clear:**

- Three questions, then Go live. No scene, source, or output jargon on first launch. Platform choice can hide the raw rtmp:// field until Advanced is opened.

**Exit criteria:**

- A new user who has a screen, a mic, and a destination can go live without opening Advanced and without reading a manual. Skipping the guide still leaves a clear Go live path on the main window.

## Settings

Settings stay in one place, grouped logically, and sit around the large preview without shrinking it. OBS Studio presents a multi-tab Settings dialog (General, Stream, Output, Audio, Video, Hotkeys, Advanced, and related tabs), which is powerful and easy to get lost in. PulseCast should not grow a tab maze to match it. The model is set in 1.5 and extended by each later milestone.

| Visible up front (Basic) | Behind one Advanced toggle |
|---|---|
| Your screen / window | Raw server URL, if the platform picker is not enough |
| Camera pick, by the device's plain name, plus a mode list the device actually supports (for example 4K · 30 fps) | Exact encoder pick, rate-control knobs, color, and canvas crop/letterbox |
| Use my phone: one button that finds a plugged-in phone, or shows a QR code to pair over Wi-Fi | Phone pairing port, local certificate details, and a per-phone resolution cap |
| Mic pick | Audio filters, monitoring, and per-source routing once Milestone 4.x exists |
| Video quality, in those words, with the bitrate number beside it | Recording path, replay length, extra outputs, hotkeys, update channel |
| Frame rate and output size (resolution) | Telemetry detail, crash-log location, FFmpeg path |

**How it stays simple and clear:** one Settings surface, not nested tabs. Good defaults are already filled. Jargon (CRF, CBR, NV12, kbps-only labels) stays in Advanced, or appears as a quiet number next to a plain label. Camera high-def modes are basic, never buried.

## Capability comparison

OBS column is qualitative, from the public OBS Studio feature set, not a lab measurement. PulseCast Today is what the 1.3/1.4 code actually contains. Target is this plan, not a claim it already ships.

| Capability | Today | Target | OBS | For a new user |
|---|---|---|---|---|
| Go live | URL, key, encoder, Start Stream | First-run then one Go live | Configure stream, then Start Streaming | PulseCast target: a few obvious steps. OBS: Settings tabs plus the main controls. |
| Preview | Placeholder only | Large WYSIWYG composite | Preview is present; Studio Mode adds a second canvas | PulseCast: the picture is the app. OBS: the picture shares the window with many panels. |
| Capture | One display or window, or a test pattern | Screen, window, camera, capture card, virtual cam | Many source types, including game and browser | PulseCast: Your screen, Your camera. OBS: a long source-type list with technical names. |
| Encode | Manual list; HW unproven; CPU pipes | Auto HW with a plain explanation; still honest about copies until native submit exists | Mature NVENC / AMF / QSV / x264 / AV1, widely used in production | PulseCast: Auto, change it in Advanced. OBS: encoder details live in Output settings. |
| Audio | Default mic and desktop dropdowns | A small mixer with plain names and hidden filters | Full mixer, filters, monitoring, VST | PulseCast: two defaults, then optional mixer. OBS: mixer plus filter chains up front for power users. |
| Scenes and overlays | None | A few layouts, layers on the big preview | Scenes, collections, rich transforms | PulseCast: Layouts, not scene collections, until the user asks. OBS: scenes and sources are the first concepts. |
| Outputs | RTMP / RTMPS (TLS flags not wired) | Record + stream, reconnect, SRT, WHIP, optional multistream | Record, replay, virtual cam, RTMP, SRT, WHIP, plugins for more | PulseCast: Go live and Save a copy. Extra destinations stay in Advanced. |
| Studio / transitions | None | Optional preview/live, simple fades | Studio Mode and many transitions | Hidden until turned on. OBS: a first-class mode with two canvases. |
| Plugins and import | None | First-party extensions; later OBS collection import if it stays simple | Large plugin and script ecosystem | PulseCast does not greet a new user with a plugin manager. |
| Installer and updates | Framework-dependent publish; no installer in tree | Installer and quiet updates | Installer and auto-updater, cross-platform | Install, open, first-run. No SDK or FFmpeg scavenger hunt in the happy path. |

## 1.x Foundation

**Goal:** finish the already planned Phase 1 work, then hide it behind a first-run and one-click Go live so the product feels simple before more features arrive. Size for the whole group: L (weeks to a couple of months). Hardware evidence is the long pole. Why this can beat OBS: not faster yet — that is unmeasured, and the path is still CPU pipes. The edge is recoverability, ephemeral keys, explainable Auto encode, and a shorter path to going live.

### 1.1 and 1.2 — Streaming core

- Milestone 1 and 1.1 are on main
- 1.2 evidence: a 30-minute synthetic RTMP soak, 20 start/stop cycles, and an operator RTMPS certificate test
- 1.2 proved a trusted FFmpeg can verify certificates; wiring that into the product is a 1.5 item

**Answers:** Foundation for every complaint; no complaint is closed here on its own

**Done when:** Done. Evidence is recorded in issue #4.

### 1.3 — Capture

- WGC display and window capture, WASAPI mic and desktop audio, and a CPU named-pipe bridge into FFmpeg (!13, merged)
- WASAPI crash found in soak pass 1 and fixed (!15, merged)
- Picker layout fix so the Pick button fits the default window (!17, waiting on CI)
- A/V skew tooling for the 60-minute sync leg (!16, waiting on CI)
- Second hardware soak pass on the Dell: picker proof and the 60-minute sync leg, with honest PASS or NOT RUN on issue #5

**Answers:** Audio sync and filter complexity (a measured baseline); dropped frames (capture stability)

**Depends on:** Green Windows CI, then the laptop soak after an explicit go-ahead

**Done when:** !16 and !17 merged. Issue #5 matrix filled with honest PASS or NOT RUN, including the picker and the 60-minute sync. The predeclared skew targets (≤50 ms after ≤5 s, change ≤10 ms) have evidence or an explicit not-run.

### 1.4 — Composition, overlays and camera layer

- D3D scale, crop, and letterbox composition, an Auto encoder policy (NVENC, then QSV, AMF, x264), and pipeline telemetry (#6, !14)
- The camera source and picker contract that the earlier 1.4 scope was waiting on
- A camera layer over the screen, plus basic overlay placement, as the first step of the layer graph
- Keep the honest CPU-bridge label until native texture submission exists; do not claim zero-copy

**Answers:** Encoder, bitrate, and settings jargon (Auto encoder); dropped frames and encoder overload (telemetry)

**Depends on:** 1.3 capture. The camera layer depends on the camera source contract.

**Done when:** Composition, Auto encoder, and telemetry are merged. Predeclared FPS, P95 ≤150 ms, and drops ≤1% have evidence or an explicit not-run. A camera appears as a layer over the screen in the output a receiver sees.

### 1.5 — One-click Go live

- First-run guide: Your screen, your mic, your platform, then Go live
- The Basic / Advanced settings model, with one Advanced toggle
- Wire RTMPS TLS verify flags for rtmps:// destinations (known 1.2 product gap)
- Reconnect and local recording, named in #6 and ARCHITECTURE.md
- Fix any default-window clipping that shows up on a real PC

**Answers:** Steep learning curve and confusing UI; encoder, bitrate, and settings jargon

**Depends on:** 1.3 publish path and the 1.4 encoder policy

**How it stays simple and clear:**

- Auto is the default encoder, explained in a sentence if it falls back. Go live is the obvious button. Bitrate is Video quality. Advanced holds encoder names and raw URLs. Privacy off stays one visible control, in plain words.

**Done when:** A new user can finish first-run and go live without opening Advanced. Reconnect and record work beside a stream. RTMPS verifies certificates in the product. #5 and #6 hardware matrices are filled with honest PASS or NOT RUN.

### 1.6 — Steady under load

- Detect dropped frames and encoder overload from the 1.4 telemetry while live
- Show one plain status line and the next step, such as lowering Video quality or frame rate
- Offer a one-click step down to a lighter setting, and say what changed; never change quality silently
- Keep a short post-stream summary of drops and overload events, with keys and destinations redacted

**Answers:** Dropped frames and encoder overload

**Depends on:** 1.4 telemetry and the 1.5 settings model

**Done when:** A forced overload on a test machine produces a plain-words warning and a one-click step down, and the post-stream summary lists the events. Any threshold used is predeclared and measured, not assumed.

## 2.x Preview and layers

**Goal:** replace the 1.3 placeholder with a large, honest preview of the full composite, and turn the 1.4 compositor into a small set of layers. Size for the group: L. Starts after 1.4 composition. Why this can beat OBS: OBS already has a preview. The bet is a calmer window where the picture is the product, and the composite is obviously identical to the output.

### 2.1 — Large honest preview

- Preview is the dominant region of the main window; controls orbit it and cannot collapse it by default
- What you see is what goes out, including camera over screen and letterboxing
- Privacy off is visible immediately, as a clear cover or cut, not a stale frame
- Optional: start reducing GPU copies only when telemetry justifies it

**Answers:** Steep learning curve and confusing UI

**Depends on:** 1.4 compositor and encoder path

**Done when:** A running session shows screen plus camera in a large preview that matches a receiver view. Privacy off shows in the preview immediately. The default layout still makes the preview the largest thing in the window.

### 2.2 — Layers on the preview

- Position and size the camera by dragging it on the preview
- Image and text layers, added from a short list
- Layer lists stay short; crop and opacity live in a light inspector, not a new window
- No Studio Mode on day one

**Answers:** Steep learning curve and confusing UI

**Depends on:** 2.1 preview and the 1.4 camera layer

**Done when:** A user can add, move, resize, and hide a camera, image, or text layer on the large preview, and the receiver matches, without opening Advanced.

### 2.3 — Vertical canvas

- A second canvas in portrait, arranged from the same sources, with its own crop and layout
- A Vertical toggle beside the large preview that shows the portrait canvas the same honest way
- The vertical canvas can be sent to a destination from 5.2, or recorded with Save a copy
- Telemetry counts the second canvas, so its load is visible, not hidden

**Answers:** Plugins still required for everyday features (vertical canvas)

**Depends on:** 2.2 layers and the 1.4 compositor. Sending it to a second platform depends on 5.2.

**Done when:** A portrait canvas can be previewed and recorded from the same layers without any plugin, and its encoder load shows in telemetry.

**Honest note:**

OBS 31.1 added additional canvases for Multitrack Video output, but a first-class vertical canvas still commonly depends on plugins such as Aitum Vertical. A second canvas adds encoder load, and reports in the OBS complaints Page tie encoder overload to vertical plugins; 1.6 and 6.3 exist so PulseCast measures that rather than assuming it is free.

## 3.x Scenes, devices and phone

**Goal:** a small layout system (what OBS calls scenes), a short source list, devices that just work, and the phone as a source. Size for the group: XL. After the preview is real, so users arrange things on the picture, not in empty lists. Why this can beat OBS: OBS wins on source breadth (browser sources, plugins). PulseCast wins if most people never need more than screen, camera, and a card, named in plain language, with layouts that feel like presets.

### 3.1 — Layouts and sources

- A few named layouts, such as Screen, Screen and camera, and Camera, switchable without a collection manager
- Sources: Your screen, a window, Your camera, Your phone, a capture card, a virtual camera, later an image or text layer
- Show, hide, and rearrange on the big preview
- Add source is a short list of plain names, not a technical catalog

**Answers:** Steep learning curve and confusing UI

**Depends on:** 2.1 preview and the compositor. Devices can start as soon as a camera source contract exists.

**How it stays simple and clear:**

- First-run still ends on one layout. Extra layouts appear when the user adds a camera or says they need another setup. No scene collection wording until import exists.

**Done when:** A user can switch between at least two layouts, add or remove a camera or card, and see the result on the large preview and at the receiver, without opening Advanced.

### 3.2 — Cameras and capture cards

**Goal:** PulseCast works with anything Windows already recognizes, with automatic detection, hot-plug, and a sensible auto-picked format and resolution. Class-compliant devices need no manual driver setup.

- UVC webcams, including 4K / 60 fps and HDR when the device and Windows actually expose them
- USB capture cards in the UVC class, including typical Elgato- and AVerMedia-style UVC devices
- HDMI capture through those class-compliant cards
- Virtual cameras as inputs
- Current Windows camera APIs: Media Foundation and Windows.Media.Capture, plus Windows Studio Effects when the PC provides them
- Formats: MJPEG (shown as JPEG), and other high-definition formats the device offers, such as NV12, YUY2, and H.264 or HEVC when the camera outputs them
- Modes and resolutions the connected camera actually supports — 1080p, 4K, 60 or 120 fps where real — chosen in the basic camera picker, written as 4K · 30 fps, never buried in Advanced
- UI shows the device's plain name, not a symbolic path

**Honesty:** vendor-proprietary (non-UVC) cards may still need the vendor's own driver. PulseCast will use the device once Windows lists it; it will not pretend to replace that driver. The picker lists only modes the connected device reports, so it will not offer 4K · 120 fps the hardware cannot do.

**How it stays simple and clear:** plug in the camera or card, see it appear by name, accept the auto-picked mode or choose a plain high-def line in Basic settings. Format names like NV12 stay off the default labels unless the user opens Advanced.

**Answers:** Steep learning curve and confusing UI (plug in and it appears by name); plugins for everyday features (cameras and cards without add-ons)

**Depends on:** The camera source contract from 1.4, and hot-plug detection

**Done when:** A UVC webcam and a UVC capture card each appear by plain name on plug-in, with only the modes they report, and can be used as a layer on the large preview without opening Advanced.

### 3.3 — Phone as a source

**Goal:** let someone use the phone already in their pocket as a camera, or as a capture source, with no app to install on the phone wherever the platform allows it. In Basic settings this is one plain choice, Use my phone, next to Your camera. The phone as a remote control is a separate milestone, 5.4.

| Path | Connection | Phone needs | Works with | What PulseCast does |
|---|---|---|---|---|
| Android webcam mode | USB cable | Nothing extra; pick Webcam in the phone's USB options | Android 14 or later, on phones whose maker enabled it (Pixel does) | The phone shows up as a normal UVC camera, so it comes free with the device support above. PulseCast detects it on plug-in and names it by the phone's name. |
| Windows connected camera | Wi-Fi | Link to Windows app (preinstalled on many Samsung phones) | Windows 11 and Android 10 or later | Windows exposes the phone as a camera. PulseCast lists it like any webcam and can open the Windows Mobile devices page for first-time pairing. |
| PulseCast phone web app (main iPhone path) | Same Wi-Fi | Only Safari or the phone's browser; scan a QR code | iPhone and Android | A lightweight web page, the same pattern streaming sites use for going live from a phone browser, streams the phone's camera and mic to the PC over WebRTC. It is general-purpose, for gaming, tutorials, vlogging, or anything else, with no site-specific features. |
| Wired screen or camera feed | USB-C or Lightning to HDMI adapter, into a capture card | Nothing extra | iPhone and Android phones with video out | Comes in through the capture-card path. Shows whatever the phone displays, including its camera app. |
| Third-party webcam apps | USB or Wi-Fi | An app on the phone and a driver on the PC | iPhone and Android | Fallback only. PulseCast picks up their virtual camera; it does not depend on or bundle them. |

**The phone web app, step by step:**

- Click Use my phone in PulseCast; it shows a QR code and a short pairing code
- Scan the QR code with the phone's camera; Safari or Chrome opens the PulseCast page, served from the PC on the local Wi-Fi, with nothing to install
- Allow camera and mic once in the browser; the page shows a big live view with three plain controls: flip camera, mute mic, and quality (720p, 1080p, or the best the phone reports)
- The feed lands in PulseCast as Your phone, a normal source that can go full screen or sit as a camera layer on the big preview
- If Wi-Fi drops, the page and PulseCast both say Reconnecting in plain words and resume without re-pairing; Privacy off on the PC blanks the phone feed too
- Optional: the page can be added to the home screen so it opens like an app, still with no App Store install

**Scope:** one general-purpose phone camera page for any kind of stream. No chat, tipping, audience, or platform-specific features live on the phone page; the destination is still chosen on the PC.

- Automatic detection on USB: PulseCast listens for Windows device-arrival events, so a phone in webcam mode or a Windows connected camera appears in the picker by name without a restart
- Automatic detection on the network: PulseCast shows a QR code and announces itself on the local network; a phone appears in the picker the moment its browser page connects, with a short pairing code to confirm
- Use my phone flow: if a phone is already plugged in or linked, it is selected; otherwise the panel shows the QR code and one line of instruction, nothing more
- The phone feed is a normal source: it can sit on the big preview as a camera layer, follow Privacy off, and switch between front and back camera from PulseCast when the browser path allows it
- Quality is labeled plainly, such as Phone · 1080p · 30 fps, using only modes the phone actually reports

**Platform limits, stated honestly:**

**Windows-first:** everything here targets Windows 10 and 11, and the Windows connected camera route needs Windows 11. iPhone has no built-in webcam mode for Windows; Apple's Continuity Camera works only with a Mac, and an iPhone on USB does not appear as a camera. So on Windows an iPhone without an app means browser pairing over Wi-Fi or an HDMI adapter into a capture card. Android webcam mode depends on the phone maker, and Windows connected camera needs the Link to Windows app, so neither is guaranteed no-app on every Android phone. Browser pairing needs a locally trusted HTTPS page, because phone browsers only share the camera with secure pages, and its quality and latency will likely trail native apps; the phone must stay awake with the page open. A phone on the network cannot be found until something on it, at least the browser page, is open. Mirroring the phone's screen wirelessly (AirPlay or Android cast) is not promised here.

**Answers:** No built-in phone-as-a-source

**Size:** M for USB webcam mode and Windows connected camera, since they ride on the camera source contract. L for browser pairing, which needs a local web server, certificate handling, and a WebRTC receiver.

**Depends on:** The camera source contract (1.4) and hot-plug detection (3.2). Browser pairing also needs the layer system (2.2) to place the feed on the preview.

**Done when:** An Android phone in USB webcam mode and a Windows connected camera each appear by name within a few seconds of connecting. An iPhone and an Android phone can pair through the browser by QR code, show on the big preview, and reach the receiver, all without opening Advanced. The browser path also carries the phone's microphone on its own mixer channel with volume and mute, in sync with the phone's video (drift at most 33 ms, skew at most 50 ms). Hide everything silences it, and refusing microphone access leaves video working.

## 4.x Audio

**Goal:** a small mixer on top of the 1.3 WASAPI mic and desktop path, with sync and filters handled for the user. Size for the group: L. Can start after 1.x; richer per-source routing waits on 3.x. Why this can beat OBS: OBS already has a deep mixer and VST. PulseCast should feel like two volume sliders that just work, with filters one click behind, not a rack the user must assemble.

### 4.1 — Mixer

- Mic and desktop (and later per-source audio) with names people already know
- Level, mute, and optional monitoring per source
- Noise reduction, EQ, and compressor as optional filters, off until asked for
- Keep the existing default-device policy and privacy/stop flush behavior

**Answers:** Audio sync and filter complexity (a plain mixer with filters one click behind)

**Depends on:** 1.3 WASAPI defaults. Multi-source routing needs 3.x.

**How it stays simple and clear:**

- Defaults stay Default microphone and Default desktop audio. The mixer is a slim strip, not a new workspace. Filter names are ordinary words (Reduce noise), not plugin IDs.

**Done when:** Levels, mute, and at least one useful filter can be used during a live session without opening Advanced.

### 4.2 — Audio sync and filters

- Each filter reports the delay it adds, and the mixer adds the total so a filtered mic is not late
- One plain sync status per source, such as In sync or Mic about 40 ms late, from measured values only
- A manual sync offset per source, behind Advanced, for cases the automatic path cannot see
- The 1.3 A/V skew tooling is reused to measure sync with filters on and off
- No promise of a deep VST rack; the Honest limits section says OBS stays ahead there

**Answers:** Audio sync and filter complexity. The OBS complaints Page describes mic delay after stacking filters and VSTs and a manual negative Sync Offset as the fix.

**Depends on:** 4.1 filters and the 1.3 skew tooling

**Done when:** With the built-in filters on, measured A/V skew stays within the 1.3 declared bound or a newly measured honest figure, without a manual offset. The status line and the Advanced offset both work during a live session.

## 5.x Outputs, studio and remote

**Goal:** the destinations and safety nets people expect after they can already go live, plus a first-party phone remote. Size for the group: XL, sliced. After layouts and recording exist. Why this can beat OBS: feature parity here is table stakes, not a win by itself. The win is one Go live / Save a copy row, automatic reconnect explained in plain status text, and studio tools that stay optional so the big preview remains one picture by default.

### 5.1 — More outputs

- SRT and WHIP as additional destinations; WHIP is already named in ARCHITECTURE.md
- Save a copy (local recording, from 1.5) stays beside Go live
- Protocol names can appear, but the first choice is the platform or record to this PC

**Answers:** Plugins still required for everyday features (outputs without add-ons)

**Depends on:** 1.5 recording and reconnect

**Done when:** Record and stream together. A dropped RTMP session reconnects or fails with a clear next step. At least one non-RTMP output is receiver-proven.

### 5.2 — Second destination and dual output

- New destinations are added as also send to, not as a protocol class
- Dual output: the landscape canvas to one destination and the vertical canvas (2.3) to another
- Per-destination status and reconnect, so one failing destination does not end the other
- Multistream only after a single destination is boringly reliable; 1.6 overload handling covers the extra encoder load

**Answers:** Plugins still required for everyday features (second platform, horizontal plus vertical at once)

**Depends on:** 5.1 outputs, 2.3 vertical canvas, and 1.6 overload handling

**Done when:** Two destinations run at once, including one landscape and one vertical, each receiver-proven, and one destination can fail and reconnect without stopping the other.

### 5.3 — Replay, virtual camera, studio mode

- Replay buffer and a virtual camera, off until enabled
- Optional studio mode: a second look before it goes out, plus a small set of transitions (cut, fade)
- Hotkeys for go live, stop, mute, and layout switch, configured in Advanced

**Answers:** Plugins still required for everyday features (replay and virtual camera as native toggles). OBS already ships those natively, so this is parity, not a win.

**Depends on:** 1.5 recording, 3.1 layouts, 2.1 preview for studio mode

**How it stays simple and clear:**

Studio mode is a single switch. Replay and virtual camera are clearly named toggles.

**Done when:** Replay works when enabled. (The OS virtual camera output is post-1.0 and excluded from the gate.) Hotkeys switch layout and mute. Studio mode does not become the default window.

### 5.4 — PulseCast Remote app

**1.0 scope note:** Release 1.0 meets this milestone with the local web remote. The native phone app is post-1.0 and excluded from the gate.

**Goal:** a native phone app that controls PulseCast, not just a phone used as a camera. New in this plan. The OBS complaints Page says OBS's own knowledge base calls developing OBS for mobile outside the project's scope and points to WebSocket remote control with third-party clients.

- Pair by QR code over the same Wi-Fi, reusing the pairing from 3.3
- Switch layouts, mute and unmute the mic and desktop audio, and Go live or Stop, from the phone
- Show live status: streaming or not, a plain-words warning from 1.6, and the sync status from 4.2
- Phone-as-a-camera (3.3) and the remote can run together on the same phone
- A simple local control interface on the PC that the app uses, built so a hotkey or other control surface could reuse it later

**Answers:** No official mobile remote app

**Depends on:** 3.1 layouts, 4.1 mixer, 5.3 hotkey commands, and the 3.3 pairing and local HTTPS work

**Done when:** From a paired phone, a user can switch layouts, mute, and Go live or Stop, and see status, with the PC and phone on the same Wi-Fi and no third-party app.

**Platform limits, stated honestly:**

A native app means building and shipping it for each phone platform through that platform's store, and it is a separate product to maintain. The browser page from 3.3 stays the no-install path for the camera. Whether the first slice of the remote is a browser control page before the native app is an open question for the brainstorming step; this plan does not decide it. Control over the local network only: no remote access from outside the home network is planned.

## 6.x Product

**Goal:** ship it as a product people can install and trust, with updates that cannot strand them, a narrow extension path, and a fair public benchmark against OBS. Size for the group: XL. Last, once the source and output APIs are stable. Why this can beat OBS: it will not beat OBS on plugin count for a long time. The honest play is a smaller, safer product that is easy to install, easy to extend a little, and willing to publish fair benchmarks.

### 6.1 — Installer and quiet updates

- Installer and quiet updates
- A reviewed, licensed FFmpeg (or successor) in the happy path so users are not asked to hunt a binary
- Crash and performance telemetry that reuses diagnostic redaction so keys and destinations never leak
- Updates do not pop a settings maze

**Answers:** Updates that break setups

**Depends on:** Stable source and output contracts from 3.x and 5.x

**Done when:** A clean install, first-run, and update on a stock Windows PC. Telemetry samples contain no keys.

### 6.2 — Update safety and plugin compatibility

**Goal:** an update should never take a streamer off the air on stream day, and extensions never load into a build they were not made for. New in this plan. The OBS complaints Page reports users holding updates until plugins catch up, a March 2026 thread where a rollback restored a clean stream, and OBS 32.0 adding a basic plugin manager that stopped loading plugins built for a newer OBS.

- A written plugin-compatibility policy: each first-party extension declares the PulseCast versions it supports, and PulseCast does not load one built for a different version, and says why in plain words
- Staged updates: the new version is installed beside the old one and checked before it becomes the default
- One-click rollback to the previous working version, kept until the new one has run a clean session
- Updates wait while a stream or recording is running
- Safe Mode start that turns off extensions, so a bad extension never blocks the app
- The first-party extension API for sources, filters, and outputs, only after those contracts are stable

**Answers:** Updates that break setups

**Depends on:** 6.1 installer and the stable contracts from 3.x to 5.x

**How it stays simple and clear:**

No plugin manager on first launch. Rollback is one button with a plain sentence, shown only when there is something to roll back to.

**Done when:** The compatibility policy is written down. A deliberately incompatible extension is refused with a clear message. After a test update, one click restores the previous version and its settings. At least one first-party extension loads.

### 6.3 — Benchmark protocol

- A written OBS benchmark protocol first, then published numbers
- None exist yet, so this page does not claim a speed win
- Include dropped frames and encoder load, including with a second canvas, so the 1.6 and 2.3 claims are tested

**Answers:** Dropped frames and encoder overload

**Depends on:** 1.6, 2.3, and the 1.4 telemetry

**Done when:** An OBS benchmark method is written down; results are published only after it is run.

## Release 1.0 gate

Release 1.0 is the point where the approved scope below is done, not a date. The gate is evidence, not a feeling. This section lists what 1.0 requires. It does not claim any item is finished; see PROGRESS.md for status.

### Existing milestones

- Every done-when above for 1.x through 6.x is met, with honest PASS or NOT RUN where hardware evidence applies, subject to these amendments:
  - 1.3: the 30-minute final soak replaces the 60-minute sync run, and the drift limit is 33 ms
  - 1.3 and 1.5: NOT RUN is not acceptable for the two required RTMP/RTMPS hardware checks below
  - 2.3: recording the vertical canvas on the second output meets the recording requirement
  - 5.3: the OS virtual camera output is excluded
  - 5.4: the local web remote meets the requirement
- All eight complaint rows in the coverage table have their milestones done, or the gap is named in Honest limits

### Install, updates, and FFmpeg (6.1)

- A new user can install, run first-run, and go live without opening Advanced, running PowerShell or other commands, or downloading anything extra
- Quiet updates come from GitHub Releases and are never applied while live or recording
- Crash and performance reports stay local, with keys and destinations removed
- The installer bundles an LGPL FFmpeg build. The Windows Media Foundation encoder (`h264_mf`) replaces `libx264` for encoder fallback and replay saving

### Engine and features

- Engine fixes are in: wall-clock timeline, one-clock audio mixer, cheaper camera compositing, rolling overload window, and background replay encoding
- The screen and camera preview is live before going live
- Layouts and sources are saved in their own file and survive a restart
- The user-visible camera fixes left from PR #22 are done: each camera mode has a distinct label, and device listing runs in the background and retries once after a failure
- The vertical canvas can be recorded separately on the second output
- Headphone monitoring plays audio
- A phone can be used as a camera through its browser over local HTTPS, with a self-signed certificate and a one-time trust prompt on the phone
- The browser phone camera also sends the phone's microphone over the same paired, local-only HTTPS connection. It has its own mixer channel with volume and mute, stays in sync with phone video (drift at most 33 ms, skew at most 50 ms), is silenced by Hide everything, and leaves video working when microphone access is refused
- Image layers load common picture files, including PNG transparency. Users add one from the Add list with a normal file picker, place and resize it, see it in preview and output, and get it back with saved layouts. Missing or unreadable files fail gracefully
- A simple timed Fade transition works

### Update safety and benchmark (6.2, 6.3)

- Staged updates, one-click rollback that restores settings, Safe Mode, and a compatibility policy are in place
- The extension API, built last in 6.2, meets the 6.2 done-when
- The OBS benchmark method is written, and numbers are published only if it has been run

### RTMP/RTMPS verification

Colin approved this verification of the existing RTMP/RTMPS support on Jan 2, 2027.

- A Windows CI test streams from the WPF app path through the bundled custom LGPL FFmpeg build to a local test server and verifies that video and audio arrive. The test is added after the WPF window is connected to the engine (PR #50) and the custom FFmpeg build lands (PR #54)
- The same CI coverage includes reconnecting after a dropped connection, RTMPS rejecting a bad certificate, and two destinations streaming at once. CI uses local test servers only
- If the bundled build has no storage yet, CI builds it in the same workflow and passes it to the test job without publishing it

These two hardware checks are required during the final Dell pass. Each must PASS, and NOT RUN is not acceptable:

- One successful live stream from the installed WPF app to a real platform
- The 30-minute soak, run over RTMP

Colin approved this one real-platform test. Ask him before using the Dell. He types his stream key into the app himself, and the key never goes in chat, logs, files, or evidence.

### Polish and final checks

- The installer ships the new WPF interface, which replaces the WinForms window once it covers everything that window does
- Developer options such as the MediaMTX destination are hidden, technical messages are rewritten in plain words, and the app has an icon
- A full hardware pass on the installed WPF app covers themes, DPI, accessibility, a real-phone microphone check for the browser camera (sound reaches the output in sync with the phone's video, mixer volume and mute work, Hide everything silences it, and refusing the microphone leaves video working), and the required RTMP/RTMPS checks above, including the 30-minute soak over RTMP. Dell testing needs Colin's approval first
- Colin has decided code signing, pricing, payments, and timing. Any payment code stays off behind a feature flag until he approves it
- Both Windows CI runs pass on the release commit
- The release notes and docs list the excluded items below as post-1.0 and not built
- After the gate review, `AGENTS.md`, the README, and the project tracker are updated

### Excluded from the gate

These are post-1.0 and not built. See Beyond 1.0.

- OS virtual camera driver, which would let other apps use PulseCast as a camera. Using another app's virtual camera as an input (3.2) is unaffected
- Native phone app

## Beyond 1.0

### OS virtual camera driver

**Status:** post-1.0, not built. Held until after 1.0. The code has only an in-process frame slot, so other apps cannot see PulseCast as a camera.

### Native phone app

**Status:** post-1.0, not built. Held until app store developer accounts exist. In 1.0, the local web remote controls PulseCast and the browser camera path covers phone cameras.

### 7.1 — OBS layout import

- Open an OBS layout, with a preview of what will change
- A clear refusal when the collection is too complex, not a dumped settings tree

**Depends on:** 3.1 layouts and the 6.2 compatibility policy

**Done when:** A simple OBS collection opens as a PulseCast layout with a before-and-after preview, and a complex one is refused with a reason.

**Not promised at any milestone:** running OBS plugins unchanged, a browser source, a deep VST rack, wireless screen mirroring from a phone, or other operating systems.

## Honest limits

### Where PulseCast can reasonably win

- A shorter first-run and a calmer main window organized around a large, honest preview
- Plain labels, fewer concepts, and Advanced as a single disclosure — not a second application inside Settings
- Privacy and safety already started in code: ephemeral keys, redacted diagnostics, Privacy off flush
- Explainable Auto encode and honest copy accounting, instead of implied zero-copy
- Reconnect and recovery designed in as 1.5, not as an afterthought
- Built-in vertical canvas, phone source, phone remote, and one-click rollback planned as part of the product, not add-ons

### Where OBS stays ahead for a long time

- OBS is mature, cross-platform, and has a large plugin, script, and tutorial ecosystem PulseCast will not match soon
- Hardware encode and preview performance are unproven here; 1.4 still uses CPU pipes into FFmpeg, so OBS may well be faster today
- No browser source, no deep VST rack, no years of production hardening
- Windows-first is a choice; it is also a limit
- Importing every OBS collection, or running OBS plugins unchanged, is not a credible near-term promise
- Release 1.0 has no OS virtual camera output and no native phone app; both are post-1.0 and not built. A second canvas adds encoder load
- The browser phone camera sends at most 15 frames per second. Its sound and picture are kept in sync across up to 400 ms of difference in network delay, and can drift apart beyond that on weak Wi-Fi. PulseCast does not announce itself on the network, and the phone's camera can be flipped only on the phone

Overpowering OBS, on this page, means becoming the better default for Windows streamers who want to go live with a clear picture and few decisions — and then earning performance and reliability with published evidence. It does not mean this app already matches OBS, or that every later feature gets a visible control.

## Sources

- [pulsecast1/pulsecast](https://gitlab.com/pulsecast1/pulsecast)

- [Milestone 1.3, issue #5](https://gitlab.com/pulsecast1/pulsecast/-/work_items/5)

- [Merge request !13](https://gitlab.com/pulsecast1/pulsecast/-/merge_requests/13)

- [Milestone 1.4, issue #6](https://gitlab.com/pulsecast1/pulsecast/-/work_items/6)

- [Merge request !14](https://gitlab.com/pulsecast1/pulsecast/-/merge_requests/14)

- [Milestone 1.2 evidence, issue #4](https://gitlab.com/pulsecast1/pulsecast/-/work_items/4)

- [OBS Complaints, Mapped to PulseCast](https://cursor.com/canvas/store-f58ac176-d067-47d7-91c4-bf00aa2f04a0/bfc34651-58ec-43b6-90be-7a50ec0a659a)

- [OBS Studio 30.2 release notes](https://obsproject.com/blog/obs-studio-30-2-release-notes)

- [OBS Studio 31.1.0](https://github.com/obsproject/obs-studio/releases/tag/31.1.0)

- [OBS Studio 32.0 release notes](https://obsproject.com/blog/obs-studio-32-0-release-notes)

- [Mobile Streaming Apps](https://obsproject.com/kb/mobile-streaming-apps)

- [Remote Control Guide](https://obsproject.com/kb/remote-control-guide)

**Also read in-repo:** README.md, docs/ARCHITECTURE.md, docs/MILESTONE-1.md through docs/MILESTONE-1.3.md, and docs/MILESTONE-1.4.md on the 1.4 branch. MainForm.cs is the source for the current single-window UI and the preview placeholder.

