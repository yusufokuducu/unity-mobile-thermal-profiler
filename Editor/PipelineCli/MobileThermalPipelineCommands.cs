#if YUSUF_UNITY_PIPELINE_CLI
using System;
using Unity.Pipeline.Commands;

namespace YusufOkuducu.MobileThermalProfiler.Editor.PipelineCli
{
    /// <summary>
    /// Native Unity 6 com.unity.pipeline ([CliCommand]) bindings for `unity mcp` and `unity command`.
    /// Automatically discovered by 16+ AI agent clients when com.unity.pipeline is installed.
    /// </summary>
    public static class MobileThermalPipelineCommands
    {
        [CliCommand("thermal_profiler_audit", "Run full TBDR RenderTexture & URP mobile bandwidth audit as JSON", MainThreadRequired = true, Tags = new[] { "thermal_profiler" })]
        public static string AuditBandwidth(
            [CliArg("socTier", "Target MobileSoCTier (EntryLevelBudget, MidRangeMainstream, FlagshipHighEnd)")] string socTier = "MidRangeMainstream")
        {
            if (!Enum.TryParse(socTier, true, out MobileSoCTier tier))
                tier = MobileSoCTier.MidRangeMainstream;
            return MobileThermalProfilerCli.RunMcpAuditJson(tier);
        }

        [CliCommand("thermal_profiler_autotune_urp", "Auto-tune the active UniversalRenderPipelineAsset for target mobile SoC budget", MainThreadRequired = true, Tags = new[] { "thermal_profiler" })]
        public static string AutoTuneLiveUrp(
            [CliArg("socTier", "Target MobileSoCTier (EntryLevelBudget, MidRangeMainstream, FlagshipHighEnd)")] string socTier = "MidRangeMainstream")
        {
            if (!Enum.TryParse(socTier, true, out MobileSoCTier tier))
                tier = MobileSoCTier.MidRangeMainstream;
            UrpPipelineAutoTuneReport report = MobileUrpAndAstcAuditor.AutoTuneActiveUrpAsset(tier);
            return MobileThermalProfilerMcpBridge.SerializeAutoTuneReportJson(report);
        }

        [CliCommand("thermal_profiler_autofix_rts", "Auto-fix active non-Editor RenderTextures for on-chip TBDR tile resolve", MainThreadRequired = true, Tags = new[] { "thermal_profiler" })]
        public static string AutoFixRenderTextures()
        {
            RenderTextureAutoFixReport fix = MobileThermalProfilerMcpBridge.AutoFixActiveProjectRenderTextures();
            return MobileThermalProfilerMcpBridge.SerializeRtAutoFixReportJson(fix);
        }

        [CliCommand("thermal_profiler_audit_astc", "Audit mobile Android/iOS TextureImporter ASTC compression compliance", MainThreadRequired = true, Tags = new[] { "thermal_profiler" })]
        public static string AuditAstcTextures(
            [CliArg("folder", "Project-relative folder under Assets/")] string folder = "Assets")
        {
            string safeFolder = MobileThermalProfilerMcpBridge.SanitizeProjectRelativeFolder(folder);
            MobileAstcAuditReport report = MobileUrpAndAstcAuditor.AuditProjectMobileTextures(safeFolder);
            return MobileThermalProfilerMcpBridge.SerializeAstcAuditJson(report);
        }
    }
}
#endif
