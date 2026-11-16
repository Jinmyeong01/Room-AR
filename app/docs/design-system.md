# Room / AR UI system

## Scope
UI Toolkit presentation refresh and explicit camera AR entry, preserving the RoomData/FurnitureData schema and metric geometry. AR reuses the same furniture data; only confirmed tracked sessions can record AR completion. No AI, additional collision, account or cloud functionality is added. Unsupported functionality stays explicitly unavailable.

## Tokens
Paper #FCFCFA, white inputs, secondary surface #EDF2EE, ink #152C25, secondary text #53645C, separator #D4DED8. Primary actions use evergreen #155943 with white text. Error text #A32B24. Selection uses text and color together.

Spacing: 4/8/12/16/20/24/32 logical units, page gutter 20, reference width 360. Body/input 16, secondary 14, status 13, section 19, page title 27, introduction 28. Touch controls at least 48; main action 52. Primary and secondary button radius 26, input 10. No gradients, ornamental icons, nested cards or decorative shadows.

## Screen structure
Safe area > header > saved/unsaved state > contextual message > content > primary action footer. Editor has fixed preview and 2D/3D segmented controls above a scrollable property panel. Position/rotation and dimensions are separate tabs. X/Z fields share a row; rename expands on demand. Horizontal furniture strip keeps list growth from pushing the preview away. RenderTexture is sized from the UI element; camera never renders behind unrelated controls. Field wrappers do not shrink when the scroll viewport is short. RoomTheme.tss is the explicit custom runtime theme.

## Existing behavior
Keep meter/degree units, min/max clamps, furniture IDs, JSON persistence, backup mechanism, boundary review, remove/restore. Numeric fields commit on completion/focus loss to avoid updating 3D models for intermediate keyboard input. Accepted clamped values are reflected in fields. No new data fields. Explicit AR confirmation associates arRevision with the successfully saved layoutRevision; failed AR saves restore revision fields. No simulated AR success.

## States and accessibility
Visible labels and units, textual selected/removed state, visible focus outline, empty project and furniture states, contextual save/error feedback. Unconnected AI and unimplemented checks have explicit copy. AR preparation, permission denial, unsupported device, scanning, corner/direction alignment and tracking loss have distinct copy and guarded actions. Safe area and reported keyboard bounds are applied at runtime. Android keyboard behavior and actual device text rendering require device validation.

## AR screens
Review footer keeps Save and AR entry visible. Entry explains saving and camera permission before activation. In live AR, the camera viewport stays transparent with a high-contrast targeting reticle and tracking/plane readout; header and controls use opaque neutral surfaces. Position/rotation controls expand on demand. Dimensions remain fixed. Realignment is required after tracking loss, app backgrounding, room edits or session exit. AR success is never inferred from merely opening the camera.

## Validation
Development-only Windows capture harness uses an isolated product data directory and a generated sample project, then cleans up only that generated project's files. It renders the actual UI panel to a target texture and explicitly requests camera rendering for offscreen capture. It captures portrait screens including scrolled editor state, exercises actual FloatField callbacks, checks view changes preserve data, and verifies JSON save/reload and revision behavior. Windows screenshots do not establish Android keyboard or touch compatibility. The capture harness is excluded from Android compilation.

UIAssets.Prepare creates a Resources material referencing URP/Lit so the dynamic furniture shader is retained in player builds. This fixes a runtime-only missing shader discovered in capture; furniture geometry and placement calculations are unchanged.

Saved projects use an isometric drawing from room dimensions and placed furniture. Room setup uses a live dimension diagram. The catalog displays a basic shape for each furniture type. Editing includes direct Save and AR actions; placement review remains accessible. Live AR uses a compact header, open camera viewport, and a translucent instruction surface.
