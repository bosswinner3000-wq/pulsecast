# PulseCast Architecture

Capture -> Queue -> GPU Compositor -> Hardware Encoder -> Output (RTMP / RTMPS, SRT, WHIP, or local MP4)

Milestone 5.1 wires SRT, WHIP, and Save a copy / Record to this PC in the publisher path.
Milestone 5.2 adds Also send to: landscape → primary destination, vertical canvas → second destination,
with per-destination status/reconnect. Live dual receiver proof remains PulseCast Dev soak evidence.
