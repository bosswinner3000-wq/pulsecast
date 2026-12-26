# PulseCast Architecture

Capture -> Queue -> GPU Compositor -> Hardware Encoder -> Output (RTMP / RTMPS, SRT, WHIP, or local MP4)

Milestone 5.1 wires SRT, WHIP, and Save a copy / Record to this PC in the publisher path.
WHIP uses https:// endpoints, `-authorization` for an optional Bearer token, and `-bf 0`.
Live non-RTMP receiver proof is still outstanding. Dual destination waits on Milestone 5.2.
