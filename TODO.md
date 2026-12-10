# xivAMP TODO

## Penumbra setting presets (deferred)

Penumbra 1.7.1 added **Setting Presets**: per-mod (or generic, name-matched) sets of
group/option states stored in Penumbra's local database, applied in one click and shared
via clipboard. Penumbra.Api 5.19 exposes `GetPreset`, `GetPresetPlayer`, `ApplyPreset`,
`ApplyPresetPlayer`. There is **no IPC to save a preset into Penumbra's library**; the
clipboard format is the only bridge.

Clipboard format: unformatted JSON object, gzipped with a leading version byte (1),
base64. Writer/reader (`SettingPresetExtensions.WriteJsonProperties` /
`ParseJsonProperties`) ship in Penumbra.Api; gzip+base64 helper is
`Luna.CompressionFunctions.ToCompressedBase64(span, 1)`; the clipboard wrapper itself is
in Penumbra.GameData (not referenced), so xivAMP writes its own.

```json
{"Version":1,"State":"Enabled","Settings":[
  {"Name":"Stage","Options":[{"Name":"Blue","State":"Enabled"}]},
  {"Identifier":"<group guid>","Name":"Lights","Options":[{"Identifier":"<option guid>","Name":"Strobe","State":"Enabled"}]}
]}
```

### Plan

1. Bump `Penumbra.Api` 5.15.1 -> 5.19.x (adds Luna dependency; check build and
   `packages.lock.json`). Gate preset calls on `ApiVersion` feature >= 19; keep the current
   `SetTemporaryModSettingsPlayer` path as fallback.
2. Store VFX sets as Penumbra preset data (`SettingPresetData`) instead of
   `Dictionary<string,string>`; keep emotes / `SuppressFallbackEmote` alongside (Penumbra
   presets have no emote concept). Migrate existing `visual-sets/**/*.json` on load:
   each selection -> name-only `Enabled` option entry.
3. Apply VFX sets via `ApplyPresetPlayer(objectIndex, (modDir, ""), data, "xivAMP",
   PresetApplyMode.Temporary|Permanent, key)`; drop the read-merge-write in
   `PenumbraService.ApplyTemporary`.
4. "USE MOD DEFAULTS": `GetPresetPlayer(..., PresetQueryMode.GetDefault)` instead of
   assuming option index 0. Consider the same for Stop/Pause default option.
5. GUID identity: after a successful `GetPresetPlayer`, upgrade stored name-only
   identifiers to GUIDs; resolve GUID first, name second (Penumbra's `BestMatch` rule).
   Also read `Id` on groups/options from meta.json v4 in `PenumbraModMetadataReader`
   (verify field name against a real meta.json first).
6. UX: COPY AS PENUMBRA PRESET (export to clipboard), IMPORT FROM CLIPBOARD (new set,
   ask for name - shared payload carries none), CAPTURE CURRENT (from
   `GetPresetPlayer`). Document that Penumbra's paste icon *applies* before saving, so do
   it while nothing is playing.
7. Handle new error codes in `DescribeFailure`: `TemporarySettingDisallowed` (another
   plugin holds the lock), `TemporarySettingImpossible`, `OptionGroupMissing`,
   `OptionMissing`.

### Related smaller items

- Subscribe to `ModSettingChanged` / `ModAdded` / `ModDeleted` / `ModMoved` events
  instead of polling and manual refresh.
- Move runtime playback state out of `Configuration`.
- Make `XivAmpController` testable behind an `IPenumbraService` interface.
- Remove dead docking fields (`PlaylistDocked`, playlist position) and stale `PLAN.md`.
