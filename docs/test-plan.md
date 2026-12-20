# Test plan and results (PRD sections 24 and 25)

Status on 2026-11-29 (Phase 6). Each test case from PRD 24.2 is listed with what already proves it and what still needs
real phones. "Automated" tests run in CI on every push; "Emulator" means checked by hand on the Android emulator.

**Legend:** ✅ passed · 🟡 partly covered (needs the manual check described) · ⬜ manual test not done yet

## Device and network tests (PRD 24.2)

| # | Test | Status | Covered by | Still to do on real phones |
|---|---|---|---|---|
| T01 | 1 teacher + 1 student, audio | 🟡 | Owner test 2026-11-29: audio and video worked | Measure join time (tap → hear audio) ≤ 5 s |
| T02 | 1 teacher + 5 students | ⬜ | – | Everyone hears everyone; participant list correct |
| T03 | 1 teacher + 9 students | ⬜ | Capacity rules: automated | No glitches on mid-range phones |
| T04 | All 10 with video | ⬜ | – | Audio unaffected; app stays responsive |
| T05 | Teacher mutes a student | 🟡 | Automated (API); Emulator (Phase 4: "The teacher muted you") | Muted within 2 s; student can unmute |
| T05a | Mute all with 9 students | 🟡 | Automated (API) | All muted within 2 s; teacher still unmuted |
| T06 | Teacher removes a student | 🟡 | Automated: removed student cannot rejoin (REMOVED_FROM_SESSION) | Disconnected within 2 s |
| T07 | Student joins 20 min late | ✅ | Automated: join allowed any time while live; attendance counts from the join | – |
| T08 | Student leaves and rejoins | ✅ | Automated (one record, two connections, merged); Emulator 2026-11-29 (airplane mode 25 s → one record, 2 connections, gap counted) | – |
| T09 | Wi-Fi off, no other network | 🟡 | Automated: retry timing (2/4/8/16/30 s, 2 min limit); Emulator: "Reconnecting…" shown | Leave it off for 3 minutes: "Couldn't connect" + Try again appears |
| T10 | Wi-Fi → mobile data | ⬜ | Needs the API and LiveKit on the internet (Phase 7) | Back to Connected within 10 s |
| T11 | Weak network | ⬜ | Automated: audio-only rule (10 s) and camera-off rule (20 s) | Audio understandable; "Weak connection" message appears |
| T12 | Bluetooth headset | ⬜ | – | Sound and mic use the headset |
| T13 | Wired headset plug/unplug | ⬜ | – | Sound switches by itself |
| T14 | Speakerphone | ⬜ | Echo cancellation always on | Others hear no echo |
| T15 | Phone call during class | 🟡 | Automated: call detection rule | "Paused for phone call"; still in class afterwards; mic stays off |
| T16 | Screen locked 10 min | 🟡 | Emulator (Phase 4): class notification shown | Audio continues for 10 min with the screen off |
| T17 | Mic permission refused | 🟡 | Built in Phase 6: "Join and listen only" + Open settings | Can listen; Mic button asks again |
| T18 | Camera permission refused | 🟡 | Built in Phase 6: explanation + Open settings | Message appears; class continues |
| T19 | Non-enrolled student joins | ✅ | Automated: 403 NOT_ENROLLED | – |
| T20 | Student deactivated during class | ✅ | Automated: removed from the room, cannot sign in or join | – |
| T21 | Same student on two phones | 🟡 | Built: older phone shows "joined on another phone" | Check with two phones |
| T22 | 10th student tries to join | ✅ | Automated: 409 ROOM_FULL; teacher can still join | – |
| T23 | Attendance for a full class | ⬜ | Rules automated | Compare with a written register (± 1 min) |
| T24 | Sign-in token expires during class | 🟡 | Automated: silent refresh | A class longer than 15 minutes runs without problems |
| T25 | LiveKit token expires before connect | ✅ | Automated: tokens last 60 s; every join and rejoin asks for a new one | – |
| T26 | Webhook duplicated / out of order / forged | ✅ | Automated (unit + integration); real LiveKit webhooks checked 2026-11-29 | – |
| T27 | Webhook missed | ✅ | Automated: room checked at the end, missed joins added | – |
| T28 | Teacher offline 2 min | 🟡 | Automated: class stays live (ends only after 10 min) | Teacher rejoins the same class |
| T29 | Teacher never returns | ✅ | Automated; Emulator 2026-11-29 (ended on time, attendance final) | – |
| T30 | Password guessing | ✅ | Automated: lockout after 5 tries + 429 rate limit | – |
| T30c | Class call | 🟡 | Automated: who is called, and the request sent to Firebase. Emulator (2026-12-19, message delivered by hand): pop-up, Cancel, Join, app closed and phone locked with a PIN, no answer, signed out | With the real Firebase project on real phones, incl. Xiaomi/Samsung battery saving: app closed, phone locked |
| T30d | Reminder call | 🟡 | Automated: who may ring, limits, parallel taps, ended class. Emulator (2026-12-20, through Firebase): pop-up, Join, ring all | On real phones: ring a student whose app is closed and phone locked |
| T30e | Remind the teacher | 🟡 | Automated: who may ring, class time window, limits, parallel taps, teacher busy, class already held, no phone | On two real phones: the teacher's app closed and phone locked |
| T31 | Device set | ⬜ | – | At least: 1 low-end (2–3 GB RAM), 2 mid-range, 1 recent; Android 9–15+; Samsung + Xiaomi/Redmi + one other |

## How to run the manual tests

1. On the PC: `powershell -ExecutionPolicy Bypass -File scripts\start-dev.ps1`. Note the phone address it prints.
2. Install `ALNoor.apk` on each phone (see README) and sign in as different students.
3. Teacher: start the class on the web (http://localhost:5173) or the teacher's phone.
4. Do the test, then write the result in the table below. Note the phone model and Android version.
5. After each class, open the class's attendance on the web and compare it with what you saw.

Tests T10 and T11 with mobile data need the servers on the internet. They are done after Phase 7 setup, or with a
LiveKit Cloud test project.

## Results (fill in during testing)

| Date | Test # | Phones (model, Android version) | Network | Result (pass / fail) | Notes |
|---|---|---|---|---|---|
| | | | | | |

## Pilot acceptance criteria (PRD 25)

| # | Criterion | Status |
|---|---|---|
| AC-01 | All "M" requirements built | Built and demonstrated except: email for usage alerts (logged and on the dashboard instead; decide in Phase 7) |
| AC-02 | T01–T30 pass on the agreed phones | See table above |
| AC-03 | Recitation clarity ≥ 4/5 | Recitation tests (docs/audio-decisions.md), round 2 |
| AC-04 | Audio interruptions < 2 s per hour | Needs the quality report (deferred, "S" priority) or the LiveKit Cloud dashboard during the pilot |
| AC-05, AC-06, AC-07 | Join success, join time, Wi-Fi ↔ data recovery | Measured during the pilot |
| AC-08 | No joins by non-enrolled, removed or deactivated users | ✅ Automated (T19, T06, T20) |
| AC-09 | Attendance matches a written register for 5 classes | Pilot |
| AC-10 | No secrets in the repository; database not reachable from the internet; HTTPS everywhere | Secret scan passed 2026-11-29 (code and full git history). Port scan and HTTPS: Phase 7 |
| AC-11 | Backup restore tested; usage alerts working | Usage alerts ✅ automated. **Backups turned off by owner decision (2026-11-30)**: AC-11 backup part waived for the pilot. The backup/restore scripts stay tested in CI and can be turned on (docs/deployment.md §8) |
| AC-12 | Teacher runs 5 real classes from Android and agrees to switch | Pilot |
