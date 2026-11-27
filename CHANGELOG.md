# Changelog

All notable changes to `com.yusufokuducu.mobile-thermal-profiler` are documented in this file.

## [2.0.1] - 2026-11-27

### Fixed
- **Unity `6000.6.0f1` & `com.unity.pipeline` `0.8.0-exp.1` Verification**:
  - Pinned `versionDefines` to `com.unity.pipeline` `0.8.0-exp.1`, referenced `Unity.Pipeline.Attributes`, and fixed `[CliCommand]` attributes to the 2-argument signature with `Tags` (`thermal_profiler_audit`, `thermal_profiler_autotune_urp`, `thermal_profiler_autofix_rts`, `thermal_profiler_audit_astc`).
  - Stopped counting `m_MainLightShadowmapResolution` bandwidth in `MobileUrpAndAstcAuditor` when `m_MainLightShadowsSupported` is `false`, and guarded `WriteUrpProperties` so auto-tuning never writes `0` into `ShadowResolution` when shadows are disabled.
  - Fixed portrait-orientation mobile RenderTexture depth checks (`Math.Max(width, height) >= 1280` instead of `width >= 1280`) in both `TbdrBandwidthAuditor` and `MobileThermalProfilerMcpBridge.AutoFixRenderTextures`, and filtered Unity 6 `"UIR Dynamic Atlas Page *"` Editor RTs in `IsEditorInternalRenderTexture`.
  - Formatted `TbdrBandwidthAuditor` pass breakdown numbers with `CultureInfo.InvariantCulture` so non-US OS locales do not emit locale-specific decimal commas.
  - Cleared initial in-memory dirty state (`EditorUtility.ClearDirty`) on newly instantiated `RenderTexture` test fixtures in Unity EditMode tests and tightened `.NET 8` `CliCommandAttribute` stubs.

## [2.0.0] - 2026-11-26

### Added
- **Hardware OS Thermal Bridges (`MobileNativeThermalBridge` & `MobileThermalBridgeIOS.mm`)**: Android ADPF (`PowerManager` listener + `1.5s` rate-limited `getThermalHeadroom` + `BatteryManager` `°C`/`mA`), iOS `NSProcessInfoThermalStateDidChangeNotification`, and Unity `AdaptivePerformance` integration.
- **Live `UniversalRenderPipelineAsset` Inspector & Undo-Safe Auto-Tuner + ASTC Mobile Texture Auditor (`MobileUrpAndAstcAuditor`)**.
- **Dual-Channel Live MCP Server**: Unity 6 `com.unity.pipeline` `[CliCommand]` bindings (`MobileThermalPipelineCommands`) + loopback `127.0.0.1` Streamable HTTP server (`MobileThermalMcpLiveServer`) with `Origin`/`Host`/Bearer guards, main-thread queue, `notifications/*`, `ping`, `resources/list`, and path-traversal protection.
- **Virtualized UI Toolkit & Painter2D**: `MultiColumnListView` (20,000+ rows), Light/Dark `ThermalProfilerTheme.uss`, and `ThermalSparklineGraphElement` (`Painter2D`).
- **CI Quality Gates & Samples**: `-failOnCritical` / `-socTier` / `-budgetGbps` CLI exit gates, `Samples~/MobileThermalDemo`, and complete Unity `.meta` GUID files.

### Fixed
- Filtered Unity Editor internal `SceneView`/`GameView`/`Preview` RenderTextures out of `AuditActiveRenderTextures` and `AutoFixRenderTextures`.
- Added `RenderTexture.memorylessMode` (`Depth`/`Color`/`MSAA`) inspection and `RenderTextureMemoryless.Depth` auto-remediation.
- Fixed Unity 6000.6 `RenderTexture` constructor and `EditorWindow` instantiation in EditMode tests, and added automatic GPU baseline reset on `SceneManager.activeSceneChanged`.

## [1.2.0] - 2026-11-18
- Added UI Toolkit bandwidth heatmaps, MCP JSON-RPC 2.0 auto-fix bridge, and GitHub Actions CI.

## [1.0.0] - 2026-11-18
- Initial release.
