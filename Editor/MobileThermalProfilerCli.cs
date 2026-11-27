using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace YusufOkuducu.MobileThermalProfiler.Editor
{
    public static class MobileThermalProfilerCli
    {
        /// <summary>
        /// Batchmode / CI entrypoint:
        /// unity -batchmode -quit -projectPath . -executeMethod YusufOkuducu.MobileThermalProfiler.Editor.MobileThermalProfilerCli.RunCiAudit -failOnCritical -socTier MidRangeMainstream
        /// </summary>
        public static void RunCiAudit()
        {
            string[] args = Environment.GetCommandLineArgs();
            ParseCliOptions(args, out bool failOnCritical, out MobileSoCTier socTier, out float customBudgetGbps);

            TbdrAuditReport rtReport = TbdrBandwidthAuditor.AuditActiveRenderTextures();
            LiveUrpAssetAuditResult liveUrp = MobileUrpAndAstcAuditor.AuditActiveUrpAsset(null, 2400, 1080, socTier);

            UrpPipelineBandwidthEstimate pipelineEst = liveUrp.hasActiveUrpAsset
                ? liveUrp.estimatedBandwidth
                : TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                    width: 2400,
                    height: 1080,
                    msaaSamples: 4,
                    hdrOrLdrColorFormat: GraphicsFormat.B10G11R11_UFloatPack32,
                    cameraDepthTextureEnabled: false,
                    cameraOpaqueTextureEnabled: false,
                    postProcessingBloomEnabled: true,
                    shadowmapResolution: 2048,
                    socTier: socTier);

            string logDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
            if (!Directory.Exists(logDir))
                Directory.CreateDirectory(logDir);

            string mdPath = Path.Combine(logDir, "MobileTbdrBandwidthAudit.md");
            string jsonPath = Path.Combine(logDir, "MobileThermalProfilerMcpReport.json");
            File.WriteAllText(mdPath, TbdrBandwidthAuditor.ExportTbdrAuditToMarkdown(rtReport, pipelineEst), Encoding.UTF8);
            File.WriteAllText(jsonPath, MobileThermalProfilerMcpBridge.ExportMcpReportToJson(rtReport, pipelineEst, socTier), Encoding.UTF8);

            bool passedGate = EvaluateCiQualityGate(rtReport, pipelineEst, socTier, customBudgetGbps, out string gateReason);

            Debug.Log(
                $"[MobileThermalProfiler CI] Audited {rtReport.totalRenderTexturesAudited} RenderTextures " +
                $"({rtReport.estimatedTotalBandwidthGbpsAt60Fps:F2} GB/s @ 60 FPS). GatePassed={passedGate}. Report saved to {mdPath}");

            if (failOnCritical && !passedGate)
            {
                Debug.LogError($"[MobileThermalProfiler CI] Quality gate failed: {gateReason}");
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
            }
        }

        public static bool EvaluateCiQualityGate(
            TbdrAuditReport rtReport,
            UrpPipelineBandwidthEstimate pipelineEst,
            MobileSoCTier socTier,
            float overrideMaxGbps,
            out string failureReason)
        {
            failureReason = string.Empty;
            float limitGbps = overrideMaxGbps > 0.05f
                ? overrideMaxGbps
                : TbdrBandwidthAuditor.GetSustainedBandwidthBudgetGbps(socTier);

            if (pipelineEst.bandwidthGbpsAt60Fps > limitGbps)
            {
                failureReason = $"Pipeline bandwidth ({pipelineEst.bandwidthGbpsAt60Fps:F2} GB/s) exceeds sustained SoC budget ({limitGbps:F2} GB/s).";
                return false;
            }

            if (rtReport != null)
            {
                if (rtReport.estimatedTotalBandwidthGbpsAt60Fps > limitGbps)
                {
                    failureReason = $"Allocated RenderTexture traffic ({rtReport.estimatedTotalBandwidthGbpsAt60Fps:F2} GB/s) exceeds sustained SoC budget ({limitGbps:F2} GB/s).";
                    return false;
                }

                if (rtReport.findings != null)
                {
                    for (int i = 0; i < rtReport.findings.Count; i++)
                    {
                        if (rtReport.findings[i].hasUnresolvedMultisamplePenalty)
                        {
                            failureReason = $"RenderTexture '{rtReport.findings[i].textureName}' has unresolved MSAA tile flush (bindTextureMS=true).";
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        public static void ParseCliOptions(
            string[] args,
            out bool failOnCritical,
            out MobileSoCTier socTier,
            out float customBudgetGbps)
        {
            failOnCritical = false;
            socTier = MobileSoCTier.MidRangeMainstream;
            customBudgetGbps = -1f;

            if (args == null) return;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "-failOnCritical", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "--fail-on-critical", StringComparison.OrdinalIgnoreCase))
                {
                    failOnCritical = true;
                }
                else if (string.Equals(a, "-socTier", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (Enum.TryParse(args[++i], true, out MobileSoCTier parsed))
                        socTier = parsed;
                }
                else if (string.Equals(a, "-budgetGbps", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out float gbps))
                        customBudgetGbps = gbps;
                }
            }
        }

        public static string RunMcpAuditJson()
        {
            return RunMcpAuditJson(MobileSoCTier.MidRangeMainstream);
        }

        public static string RunMcpAuditJson(MobileSoCTier socTier)
        {
            TbdrAuditReport rtReport = TbdrBandwidthAuditor.AuditActiveRenderTextures();
            LiveUrpAssetAuditResult liveUrp = MobileUrpAndAstcAuditor.AuditActiveUrpAsset(null, 2400, 1080, socTier);
            UrpPipelineBandwidthEstimate pipelineEst = liveUrp.hasActiveUrpAsset
                ? liveUrp.estimatedBandwidth
                : TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                    width: 2400,
                    height: 1080,
                    msaaSamples: 4,
                    hdrOrLdrColorFormat: GraphicsFormat.B10G11R11_UFloatPack32,
                    cameraDepthTextureEnabled: false,
                    cameraOpaqueTextureEnabled: false,
                    postProcessingBloomEnabled: true,
                    shadowmapResolution: 2048,
                    socTier: socTier);

            string json = MobileThermalProfilerMcpBridge.ExportMcpReportToJson(rtReport, pipelineEst, socTier);
            string logDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
            if (!Directory.Exists(logDir))
                Directory.CreateDirectory(logDir);

            string jsonPath = Path.Combine(logDir, "MobileThermalProfilerMcpReport.json");
            File.WriteAllText(jsonPath, json, Encoding.UTF8);
            Debug.Log($"[MobileThermalProfiler MCP] Exported structured JSON audit to {jsonPath}");
            return json;
        }
    }
}
