# UI refresh validation

- Application: `com.arteam.roomprototype`; Android UI update version `0.1.1` / code `2`.
- Presentation: warm neutral theme, clear primary/secondary actions, fixed preview, scrollable properties, 2D/3D selector, position/size tabs, on-demand rename, safe-area/keyboard layout handling.
- Model preservation: RoomData and FurnitureData declarations, Save(), and Review() compared byte-for-byte with the pre-change source and unchanged.
- Windows development player: 420×900 and 360×780 offscreen captures reviewed. Fixed input compression, scroll overflow, custom theme omission, and missing build shader reference.
- Runtime validation: actual FloatField width/position/rotation callbacks; view-switch data invariance; saved JSON fully matches reloaded JSON including IDs, dimensions, transforms, removal state and revision; dirty save increments revision; clean save preserves revision.
- QA uses separate `Room UI Review` product data storage and a generated temporary project; no existing Android projects touched. Capture helper is excluded from Android.
- Not yet validated on physical Galaxy S25: keyboard insets, touch behavior, Android back/navigation and visual rendering. No claim of implemented AR/AI or full collision/clearance checks.

Actual captures: `UIReview/verified-420` and `UIReview/verified-360` (Windows runtime UI, not phone screenshots). Final copy adjustments shorten home/AR text and separate review labels from details; behavior unchanged.
