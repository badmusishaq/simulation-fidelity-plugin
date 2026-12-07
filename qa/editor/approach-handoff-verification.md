# Approach observation and Boolean hand-offs — 8 December 2026

The previous locked re-approach result was Untested because all three observation windows were interrupted by the membership detector. That did not prove that the game door opened while locked.

Changes are shared package capabilities:

- Approach membership uses Unity trigger Enter/Stay/Exit callbacks instead of render-frame penetration polling. Membership is initialized from overlap, counts the actual actor body and excludes carried objects with independent rigidbodies.
- Leaving before the continuous hold completes resets the window and waits for a fresh re-entry within the original approach timeout. No partial entry earns a pass. Wrong observed states still fail.
- Capture progress shows the active approach and elapsed/required time. Successful observations record their duration.
- Edit Mode discovery follows actual persistent UnityEvent receiver bindings to flat Boolean assignments and supported Boolean Animator setters, carrying receiver guards and bound Boolean arguments.
- A bounded timed OnTriggerStay pattern links a Boolean guard, authored tag, timer constant and referenced Animator setter. Unlocking and opening remain distinct checks; opening requires a fresh approach and a new state transition. Multiple matching actors are kept separate.
- More complex callbacks remain review candidates with their source conditions/calls disclosed. This does not claim general semantic verification of arbitrary C# or all possible gameplay branches.
- Discovery preserves reviewed definitions and retains multiple outcomes from an event rather than dropping them by event name alone.
- Profile snapshots normalize newly added default fields before determining whether edits are unsaved.

Unity 2022.3.6f1 regression suite: **133/133 passed**, including interrupted/retried holds, short entries, initial overlap, incorrect states, stale matching states, carried-body exclusion, blocked event guards, Boolean assignments, guarded setters with and without braces, unsupported expressions, source-derived timer gates and profile schema compatibility. See `approach-handoff-results.xml`.

Live confirmation in SampleScene is pending tester playback. Scene and gameplay scripts remain unchanged; only the XFAM profile is updated through the plugin.

Edit Mode discovery was run through XFAM in SampleScene. It saved 30 checks, including key pickup → lock-field change, keypad event → guarded Animator Boolean setter, and source-derived actor-specific timed entrance checks. Both Player and Robot share the authored actor tag and are kept separate. Unsupported callbacks remain review candidates, so 30 discovered definitions do not mean 30 verified procedures. Configuration validation showed 44/60 valid findings; review candidates and existing object configuration defects remain explicit.

## Live capture — 00:51:37 local time

Finished through XFAM after tester playback:

- Locked re-approach occurrence 3: **Pass**, Animator False continuously for **2.02s / 2.00s required**. Occurrences 1 and 2 were reset by a subsequent placement before completion and remain Untested. Aggregate check therefore remains Untested (1 passed, 2 untested, 0 failed); this is not a failed closed-state observation.
- Room 0 key pickup → Door.isLocked False: **Pass**.
- Room 0 keypad PushButton.onPush → Animator.isOpen True: **Pass**.
- Room 1 unlock, lock and Player-gated opening: **Pass**.
- Robot approach and other unplayed/unsupported candidates remain untested.
- Automated coverage **6/30 (20%)**, tester-assessed **0/30**, untested **24/30**.
- Reported Configuration **29/48**, Procedural Fidelity **52.17/100**, total XFAM **84.57/100** using this profile's saved companion measurements. This expanded 30-definition scope is not directly comparable with the earlier four-check capture.

The successful live locked observation confirms the observer can complete the continuous hold. Aggregation and the treatment of unsupported candidates in the score remain visible limitations; no full-session pass is claimed.
