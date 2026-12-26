# PulseCast Architecture

Capture -> Queue -> GPU Compositor -> Hardware Encoder -> Output (RTMP / RTMPS, SRT, WHIP, or local MP4)

Milestone 5.1 wires SRT, WHIP, and Save a copy / Record to this PC in the publisher path.
WHIP uses https:// endpoints, `-authorization` for an optional Bearer token, and `-bf 0`.
Milestone 5.2 adds Also send to: landscape → primary destination, vertical canvas → second destination,
with per-destination status/reconnect. The same WHIP / SRT / RTMP / tee rules apply to both lanes.
Live dual receiver proof remains outstanding soak evidence. Unit tests cover publisher args, validation,
and secret redaction; live dual ingest is deferred.
Milestone 5.3 adds an optional replay buffer, an in-process virtual camera slot, optional studio
preview/program with Cut or Fade, and Advanced window-focus hotkeys. Replay stays bounded and
path-checked; virtual camera Stop/Dispose clears the slot; studio privacy cover hides program frames.
OS virtual-cam driver install, other-app pickup, OS-global hotkey contention, and live encoder soak
are not claimed proven green.
