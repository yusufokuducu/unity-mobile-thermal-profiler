# Unity Mobile Thermal, Frame-Pacing & TBDR Bandwidth Profiler (`v2.0.0`)

[![CI](https://github.com/yusufokuducu/unity-mobile-thermal-profiler/actions/workflows/ci.yml/badge.svg)](https://github.com/yusufokuducu/unity-mobile-thermal-profiler/actions/workflows/ci.yml)
[![Unity 2022.3+ | Unity 6](https://img.shields.io/badge/Unity-2022.3%2B%20%7C%20Unity%206000.6-black?logo=unity)](https://unity.com)
[![Version](https://img.shields.io/badge/version-2.0.0-brightgreen.svg)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

Zero-allocation hardware thermal telemetry (**Android ADPF**, **iOS `NSProcessInfo.thermalState`**, **Adaptive Performance**), **1% / 0.1% low frame-pacing & OLS DVFS drift analyzer**, **TBDR GPU (`Mali` / `Adreno` / `Apple`) `Memoryless` & live `UniversalRenderPipelineAsset` bandwidth auto-tuner**, **ASTC mobile texture auditor**, **virtualized UI Toolkit + `Painter2D` sparkline dashboard**, and **dual-channel Live MCP Server** for Unity.

---

## What's New in v2.0.0

- **Hardware OS Thermal Bridges (`MobileNativeThermalBridge` + `MobileThermalBridgeIOS.mm`)**:
  - **Android ADPF (`API 29+` / `API 30+`)**: Event-driven `PowerManager.OnThermalStatusChangedListener`, `1.5s` rate-limited `getThermalHeadroom(5)` (avoiding Android's 1 Hz `NaN` penalty), and `BatteryManager` temperature (`°C`) + current (`mA`) telemetry.
  - **iOS Native Plugin**: `NSProcessInfoThermalStateDidChangeNotification` observer in `Runtime/Plugins/iOS/MobileThermalBridgeIOS.mm`.
  - **Scene-Transition Safe DVFS Baseline**: `MobileThermalHudOverlay` automatically resets GPU baseline on `SceneManager.activeSceneChanged`.
- **Live `UniversalRenderPipelineAsset` Auto-Tuner & ASTC Mobile Texture Auditor (`MobileUrpAndAstcAuditor`)**:
  - Reads and Undo-safely optimizes the active `UniversalRenderPipelineAsset` (`m_HDRColorBufferPrecision`, `m_RequireOpaqueTexture`, `m_RequireDepthTexture`, `m_MainLightShadowmapResolution`) and enables `PlayerSettings.enableFrameTimingStats`.
  - Audits `TextureImporter` Android & iOS platform overrides for `ASTC` block compression compliance.
- **Memoryless & Editor-Safe TBDR RenderTexture Auditor**:
  - Inspects `RenderTexture.memorylessMode` (`Depth`, `Color`, `MSAA`) and filters out Unity Editor internal `SceneView`/`GameView`/`Preview` buffers so viewport RTs are never polluted or mutated.
- **Dual-Channel Live MCP Server (`unity mcp` `[CliCommand]` + Secure Loopback HTTP)**:
  - Zero-config `[CliCommand]` tools when `com.unity.pipeline` is installed (`unity command thermal_profiler_audit`, `thermal_profiler_autotune_urp`, `thermal_profiler_autofix_rts`, `thermal_profiler_audit_astc`).
  - Built-in `127.0.0.1` Streamable HTTP server (`MobileThermalMcpLiveServer`) with `Origin`/`Host` DNS-rebinding protection, cryptographic Bearer token auth, `notifications/initialized`, `ping`, `resources/list`, and main-thread `EditorApplication.update` dispatch.
- **Virtualized 20,000+ Row `MultiColumnListView`, Light/Dark `.uss`, and Zero-GC `Painter2D` Sparklines**.

---

## Installation (UPM & OpenUPM)

### Via Git URL
```text
https://github.com/yusufokuducu/unity-mobile-thermal-profiler.git
```

### Via OpenUPM
```bash
openupm add com.yusufokuducu.mobile-thermal-profiler
```

---

## Headless CI Quality Gates & Standalone Tests

```bash
unity -batchmode -quit -projectPath . -executeMethod YusufOkuducu.MobileThermalProfiler.Editor.MobileThermalProfilerCli.RunCiAudit -failOnCritical -socTier MidRangeMainstream
dotnet test DotNetTests~/MobileThermalProfiler.Tests.csproj
```

## License

MIT License — see [LICENSE](LICENSE).
