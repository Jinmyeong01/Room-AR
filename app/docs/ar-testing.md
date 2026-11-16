# Android camera AR: implementation and device checks

## Notion mapping
Matches functional specification F-12–F-17 and S-06–S-09: save before entering AR; user-triggered camera permission; device/service availability; observed floor/wall planes; manual corner plus depth-wall direction; shared metric furniture placement; loss-of-tracking guards; explicit AR confirmation and save.

## Implemented
- AR Foundation / ARCore 6.7.1, optional ARCore support. XR initialization is disabled at application launch. Android's generic automatic permission prompt is disabled; the AR start action requests camera permission explicitly.
- Review screen → “AR로 확인” → “저장하고 카메라 AR 시작” (or “카메라 AR 시작” for saved data).
- Camera background through URP ARBackgroundRendererFeature, tracked device pose, horizontal/vertical plane observations, floor raycasts at the targeting reticle.
- Anchor at the user-selected floor corner; second floor point defines local +Z (room depth). Reject points less than 30 cm apart or more than 10 cm different in height. These are input guards, not measured accuracy claims.
- Meter-scale room outline and existing furniture geometry share a single anchor transform. No per-item scaling. AR hides the virtual floor slab so the real floor stays visible.
- AR furniture selection and numeric X/Z/rotation editing use the existing RoomData instance. Dimensions are fixed in AR. Removed furniture stays excluded.
- A lost tracking state, stale camera frames or app backgrounding invalidates alignment, hides furniture, locks editing and preserves data. Re-align before continuing. Exit stops XR and releases the camera.
- Explicit confirmation saves arRevision for the exact saved layoutRevision. No confirmation is recorded on unavailable, denied, unaligned or tracking-lost sessions.
- No depth occlusion, automatic whole-room measurement, AI analysis or additional collision checks are claimed.

## Verified without a phone
- AR loader, optional requirement, manual startup and renderer setup.
- Alignment direction/orientation and invalid-point rejection.
- Untracked AR confirmation cannot mutate data or revisions.
- Existing UI numeric callbacks, view-switch invariance and JSON save/reload with IDs, dimensions, transforms, removed state and revisions.
- Windows AR-unavailable path preserves data and leaves 3D available. Captures are desktop runtime UI, not real camera captures.

## Galaxy S25 / Android 15 device acceptance checks
1. Install the new APK over the old app. Existing projects must still open with unchanged values.
2. Launch and edit in 3D: camera permission must not be requested yet.
3. Review → AR entry → start. Deny permission once: clear guidance, app settings and 3D return must work. Then allow it.
4. Confirm a live camera image; slowly scan a textured, well-lit floor. Observe tracking and floor/wall counts. Unsupported/service-install errors must remain recoverable.
5. Target a real floor corner, select it, then target a second point along the depth-direction wall. Confirm the room outline. Furniture must keep entered dimensions.
6. Move the phone around: verify anchor stability and compare scale/placement with a tape measure. This is required before claiming AR accuracy.
7. Edit a furniture X/Z/rotation value, confirm and save; return to 3D and reopen the project. Values and revision must match.
8. Cover the camera / move into poor light / background and resume the app. Editing must stop; existing changes must remain; realignment must be required.
9. Exit AR. Camera indicator must turn off. Repeat entry and test permission revocation from system settings.

Physical camera feed, native permission UI, plane recognition, anchor stability and pause/resume behavior remain unverified until these checks run on a connected phone.
