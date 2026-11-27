using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace YusufOkuducu.MobileThermalProfiler
{
    public enum MobileSoCTier : byte
    {
        EntryLevelBudget = 0,     // Safe sustained DRAM budget: ~2.5 GB/s
        MidRangeMainstream = 1,   // Safe sustained DRAM budget: ~4.5 GB/s
        FlagshipHighEnd = 2       // Safe sustained DRAM budget: ~7.5 GB/s
    }

    [Serializable]
    public struct RenderTextureBandwidthFinding
    {
        public string textureName;
        public int width;
        public int height;
        public int antiAliasing;
        public GraphicsFormat colorFormat;
        public GraphicsFormat depthStencilFormat;
        public RenderTextureMemoryless memorylessMode;
        public float estimatedTileStoreMegabytesPerFrame;
        public float estimatedDramPowerMilliwattsAt60Fps;
        public bool hasUnresolvedMultisamplePenalty;
        public bool hasDepthStorePenalty;
        public bool isDepthMemoryless;
        public string recommendation;
    }

    [Serializable]
    public struct UrpPipelineBandwidthEstimate
    {
        public int width;
        public int height;
        public int msaaSamples;
        public float totalMegabytesPerFrame;
        public float bandwidthGbpsAt60Fps;
        public float bandwidthGbpsAt120Fps;
        public float estimatedDramPowerMilliwattsAt60Fps;
        public bool exceedsTierThermalEnvelope;
        public List<string> passBreakdown;
        public List<string> optimizationAdvice;
    }

    [Serializable]
    public sealed class TbdrAuditReport
    {
        public int totalRenderTexturesAudited;
        public int skippedEditorInternalCount;
        public float estimatedTotalBandwidthGbpsAt60Fps;
        public float estimatedTotalBandwidthGbpsAt120Fps;
        public float estimatedDramPowerMilliwattsAt60Fps;
        public float estimatedDramPowerMilliwattsAt120Fps;
        public List<RenderTextureBandwidthFinding> findings = new List<RenderTextureBandwidthFinding>();
    }

    /// <summary>
    /// Audits RenderTextures and URP camera configurations for Tile-Based Deferred Rendering (TBDR)
    /// memory bandwidth hazards and external LPDDR DRAM power draw on mobile GPUs (ARM Mali, Qualcomm Adreno, Apple GPU).
    /// High external DRAM read/write traffic (~105 pJ/byte) is the primary driver of mobile battery drain and thermal throttling.
    /// </summary>
    public static class TbdrBandwidthAuditor
    {
        // Industry-average external LPDDR4X/LPDDR5 energy cost: ~105 picojoules per byte (~107.5 mW per GB/s)
        private const float DramMilliwattsPerGbps = 107.5f;

        private static readonly string[] EditorInternalNamePrefixes =
        {
            "SceneCamera",
            "SceneView",
            "GameView",
            "Preview",
            "GUI",
            "Hidden/",
            "Internal-",
            "UIRAtlas",
            "UIR ",
            "UIElements",
            "PlayModeView",
            "Editor",
            "Picking",
            "Gizmo",
            "ObjectSelector",
            "Curve"
        };

        public static TbdrAuditReport AuditActiveRenderTextures(bool includeEditorInternal = false)
        {
            RenderTexture[] allTextures = Resources.FindObjectsOfTypeAll<RenderTexture>();
            if (allTextures == null || allTextures.Length == 0)
                return new TbdrAuditReport();

            if (includeEditorInternal)
                return AuditRenderTextures(allTextures);

            var filtered = new List<RenderTexture>(allTextures.Length);
            int skippedInternal = 0;
            for (int i = 0; i < allTextures.Length; i++)
            {
                RenderTexture rt = allTextures[i];
                if (rt == null) continue;
                if (IsEditorInternalRenderTexture(rt))
                {
                    skippedInternal++;
                    continue;
                }
                filtered.Add(rt);
            }

            TbdrAuditReport report = AuditRenderTextures(filtered);
            report.skippedEditorInternalCount = skippedInternal;
            return report;
        }

        /// <summary>
        /// Identifies Unity Editor internal SceneView, GameView, UIElements atlas, and Inspector preview RenderTextures
        /// so auditing or auto-fixing never pollutes metrics or corrupts Editor viewports.
        /// </summary>
        public static bool IsEditorInternalRenderTexture(RenderTexture rt)
        {
            if (rt == null)
                return true;

            string rtName = rt.name;
            if (!string.IsNullOrEmpty(rtName))
            {
                for (int i = 0; i < EditorInternalNamePrefixes.Length; i++)
                {
                    if (rtName.StartsWith(EditorInternalNamePrefixes[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

#if UNITY_EDITOR
            if (!Application.isPlaying &&
                (rt.hideFlags & HideFlags.HideAndDontSave) == HideFlags.HideAndDontSave &&
                !UnityEditor.EditorUtility.IsPersistent(rt))
            {
                return true;
            }
#endif
            return false;
        }

        public static TbdrAuditReport AuditRenderTextures(IReadOnlyList<RenderTexture> textures)
        {
            var report = new TbdrAuditReport();
            if (textures == null) return report;

            float totalMbPerFrame = 0f;

            for (int i = 0; i < textures.Count; i++)
            {
                RenderTexture rt = textures[i];
                if (rt == null || rt.width <= 0 || rt.height <= 0)
                    continue;

                report.totalRenderTexturesAudited++;

                var finding = AnalyzeRenderTexture(
                    rt.name,
                    rt.width,
                    rt.height,
                    Mathf.Max(1, rt.antiAliasing),
                    rt.graphicsFormat,
                    rt.depthStencilFormat,
                    rt.bindTextureMS,
                    rt.useMipMap && rt.autoGenerateMips,
                    rt.memorylessMode);

                totalMbPerFrame += finding.estimatedTileStoreMegabytesPerFrame;
                report.findings.Add(finding);
            }

            report.findings.Sort((a, b) =>
                b.estimatedTileStoreMegabytesPerFrame.CompareTo(a.estimatedTileStoreMegabytesPerFrame));

            report.estimatedTotalBandwidthGbpsAt60Fps = (totalMbPerFrame * 60f) / 1024f;
            report.estimatedTotalBandwidthGbpsAt120Fps = (totalMbPerFrame * 120f) / 1024f;
            report.estimatedDramPowerMilliwattsAt60Fps = report.estimatedTotalBandwidthGbpsAt60Fps * DramMilliwattsPerGbps;
            report.estimatedDramPowerMilliwattsAt120Fps = report.estimatedTotalBandwidthGbpsAt120Fps * DramMilliwattsPerGbps;

            return report;
        }

        public static RenderTextureBandwidthFinding AnalyzeRenderTexture(
            string name,
            int width,
            int height,
            int msaaSamples,
            GraphicsFormat colorFormat,
            GraphicsFormat depthFormat,
            bool bindMultisampled,
            bool autoGenMips)
        {
            return AnalyzeRenderTexture(
                name,
                width,
                height,
                msaaSamples,
                colorFormat,
                depthFormat,
                bindMultisampled,
                autoGenMips,
                RenderTextureMemoryless.None);
        }

        public static RenderTextureBandwidthFinding AnalyzeRenderTexture(
            string name,
            int width,
            int height,
            int msaaSamples,
            GraphicsFormat colorFormat,
            GraphicsFormat depthFormat,
            bool bindMultisampled,
            bool autoGenMips,
            RenderTextureMemoryless memorylessMode)
        {
            int safeW = Math.Max(0, width);
            int safeH = Math.Max(0, height);
            int safeMsaa = Math.Max(1, msaaSamples);
            long pixels = (long)safeW * safeH;

            int colorBytesPerPixel = GetBytesPerPixel(colorFormat);
            int depthBytesPerPixel = GetBytesPerPixel(depthFormat);

            bool isColorMemoryless = (memorylessMode & RenderTextureMemoryless.Color) != 0;
            bool isDepthMemoryless = (memorylessMode & RenderTextureMemoryless.Depth) != 0;
            bool isMsaaMemoryless = (memorylessMode & RenderTextureMemoryless.MSAA) != 0;

            bool unresolvedMsaaFlush = bindMultisampled && safeMsaa > 1 && !isMsaaMemoryless;
            int effectiveColorMultiplier = unresolvedMsaaFlush ? safeMsaa : 1;
            long colorWriteBytes = isColorMemoryless ? 0 : (pixels * colorBytesPerPixel * effectiveColorMultiplier);

            bool hasPersistentDepth = depthBytesPerPixel > 0 && pixels > 0 && !isDepthMemoryless;
            long depthTrafficBytes = hasPersistentDepth ? pixels * depthBytesPerPixel : 0;

            long mipTrafficBytes = (autoGenMips && pixels > 0 && !isColorMemoryless)
                ? (pixels * colorBytesPerPixel * 4) / 3
                : 0;

            float totalMegabytes = (colorWriteBytes + depthTrafficBytes + mipTrafficBytes) / (1024f * 1024f);
            float gbpsAt60 = (totalMegabytes * 60f) / 1024f;
            float powerMwAt60 = gbpsAt60 * DramMilliwattsPerGbps;

            string rec = "Optimal tile local configuration.";
            if (unresolvedMsaaFlush)
            {
                rec = "CRITICAL: bindTextureMS forces full MSAA sample flush from on-chip tile memory to DRAM. Disable bindTextureMS or enable RenderTextureMemoryless.MSAA to resolve on-chip.";
            }
            else if (!isColorMemoryless && colorBytesPerPixel >= 8)
            {
                rec = "HIGH BANDWIDTH: 64-bit+ HDR format detected. Use B10G11R11_UFloatPack32 (R11G11B10) on Mobile to cut color bandwidth by 50%.";
            }
            else if (hasPersistentDepth && Math.Max(safeW, safeH) >= 1280)
            {
                rec = "DEPTH STORE HAZARD: Large RenderTexture allocates a persistent Depth/Stencil buffer. Set memorylessMode |= RenderTextureMemoryless.Depth or use RenderBufferStoreAction.DontCare.";
            }
            else if (autoGenMips && !isColorMemoryless)
            {
                rec = "MIPMAP BANDWIDTH: autoGenerateMips causes extra DRAM read/write passes every frame.";
            }

            return new RenderTextureBandwidthFinding
            {
                textureName = string.IsNullOrEmpty(name) ? "<Unnamed RT>" : name,
                width = safeW,
                height = safeH,
                antiAliasing = safeMsaa,
                colorFormat = colorFormat,
                depthStencilFormat = depthFormat,
                memorylessMode = memorylessMode,
                estimatedTileStoreMegabytesPerFrame = totalMegabytes,
                estimatedDramPowerMilliwattsAt60Fps = powerMwAt60,
                hasUnresolvedMultisamplePenalty = unresolvedMsaaFlush,
                hasDepthStorePenalty = hasPersistentDepth,
                isDepthMemoryless = isDepthMemoryless,
                recommendation = rec
            };
        }

        /// <summary>
        /// Simulates full-frame URP mobile camera pass bandwidth (Color resolve, Depth copy, Opaque texture copy,
        /// Shadowmap atlas, and Post-Processing Bloom pyramid) and validates against the target SoC thermal envelope.
        /// </summary>
        public static UrpPipelineBandwidthEstimate EstimateUrpCameraPipelineBandwidth(
            int width,
            int height,
            int msaaSamples,
            GraphicsFormat hdrOrLdrColorFormat,
            bool cameraDepthTextureEnabled,
            bool cameraOpaqueTextureEnabled,
            bool postProcessingBloomEnabled,
            int shadowmapResolution = 2048,
            MobileSoCTier socTier = MobileSoCTier.MidRangeMainstream)
        {
            int safeW = Math.Max(0, width);
            int safeH = Math.Max(0, height);
            int safeMsaa = Math.Max(1, msaaSamples);
            long pixels = (long)safeW * safeH;
            int colorBpp = Math.Max(4, GetBytesPerPixel(hdrOrLdrColorFormat));

            var breakdown = new List<string>(6);
            var advice = new List<string>(4);
            float totalMb = 0f;

            float baseColorMb = (pixels * colorBpp * 2f) / (1024f * 1024f);
            totalMb += baseColorMb;
            breakdown.Add(string.Format(CultureInfo.InvariantCulture, "Main Camera Color Write + Display Read ({0}): {1:F2} MB/frame", hdrOrLdrColorFormat, baseColorMb));

            if (colorBpp >= 8)
            {
                advice.Add("Switch URP HDR Color Buffer format from 64-bit R16G16B16A16_SFloat to 32-bit B10G11R11_UFloatPack32 to halve color bandwidth.");
            }

            if (cameraDepthTextureEnabled)
            {
                int depthMultiplier = safeMsaa > 1 ? 3 : 2;
                float depthCopyMb = (pixels * 4f * depthMultiplier) / (1024f * 1024f);
                totalMb += depthCopyMb;
                breakdown.Add(string.Format(CultureInfo.InvariantCulture, "_CameraDepthTexture Resolve & Sample: {0:F2} MB/frame", depthCopyMb));
                advice.Add("Disable Require Depth Texture on mobile URP cameras or use framebuffer fetch (subpass input) to keep depth in on-chip tile SRAM.");
            }

            if (cameraOpaqueTextureEnabled)
            {
                float opaqueCopyMb = (pixels * colorBpp * 2.25f) / (1024f * 1024f);
                totalMb += opaqueCopyMb;
                breakdown.Add(string.Format(CultureInfo.InvariantCulture, "_CameraOpaqueTexture Mid-Frame Tile Flush & Copy: {0:F2} MB/frame", opaqueCopyMb));
                advice.Add("Avoid _CameraOpaqueTexture on TBDR GPUs; it splits the render pass and forces a full tile flush + reload from external DRAM.");
            }

            if (shadowmapResolution > 0)
            {
                long shadowPixels = (long)shadowmapResolution * shadowmapResolution;
                float shadowMb = (shadowPixels * 2f * 2f) / (1024f * 1024f);
                totalMb += shadowMb;
                breakdown.Add(string.Format(CultureInfo.InvariantCulture, "Shadowmap Atlas ({0}x{0}): {1:F2} MB/frame", shadowmapResolution, shadowMb));
            }

            if (postProcessingBloomEnabled)
            {
                float bloomMb = (pixels * colorBpp * 1.33f) / (1024f * 1024f);
                totalMb += bloomMb;
                breakdown.Add(string.Format(CultureInfo.InvariantCulture, "URP Bloom Downsample/Upsample Pyramid: {0:F2} MB/frame", bloomMb));
            }

            float gbps60 = (totalMb * 60f) / 1024f;
            float gbps120 = (totalMb * 120f) / 1024f;
            float tierLimitGbps = GetSustainedBandwidthBudgetGbps(socTier);

            return new UrpPipelineBandwidthEstimate
            {
                width = safeW,
                height = safeH,
                msaaSamples = safeMsaa,
                totalMegabytesPerFrame = totalMb,
                bandwidthGbpsAt60Fps = gbps60,
                bandwidthGbpsAt120Fps = gbps120,
                estimatedDramPowerMilliwattsAt60Fps = gbps60 * DramMilliwattsPerGbps,
                exceedsTierThermalEnvelope = gbps60 > tierLimitGbps,
                passBreakdown = breakdown,
                optimizationAdvice = advice
            };
        }

        public static float GetSustainedBandwidthBudgetGbps(MobileSoCTier tier)
        {
            switch (tier)
            {
                case MobileSoCTier.EntryLevelBudget:
                    return 2.5f;
                case MobileSoCTier.FlagshipHighEnd:
                    return 7.5f;
                default:
                    return 4.5f;
            }
        }

        public static int GetBytesPerPixel(GraphicsFormat format)
        {
            switch (format)
            {
                case GraphicsFormat.None:
                    return 0;
                case GraphicsFormat.R8_UNorm:
                case GraphicsFormat.R8_SRGB:
                    return 1;
                case GraphicsFormat.R8G8_UNorm:
                case GraphicsFormat.R16_SFloat:
                case GraphicsFormat.D16_UNorm:
                    return 2;
                case GraphicsFormat.R8G8B8A8_UNorm:
                case GraphicsFormat.R8G8B8A8_SRGB:
                case GraphicsFormat.B8G8R8A8_UNorm:
                case GraphicsFormat.B8G8R8A8_SRGB:
                case GraphicsFormat.B10G11R11_UFloatPack32:
                case GraphicsFormat.A2B10G10R10_UNormPack32:
                case GraphicsFormat.R16G16_SFloat:
                case GraphicsFormat.R32_SFloat:
                case GraphicsFormat.D24_UNorm:
                case GraphicsFormat.D24_UNorm_S8_UInt:
                case GraphicsFormat.D32_SFloat:
                    return 4;
                case GraphicsFormat.D32_SFloat_S8_UInt:
                    return 5;
                case GraphicsFormat.R16G16B16A16_SFloat:
                case GraphicsFormat.R16G16B16A16_UNorm:
                case GraphicsFormat.R32G32_SFloat:
                    return 8;
                case GraphicsFormat.R32G32B32A32_SFloat:
                    return 16;
                default:
                    return 4;
            }
        }

        public static string ExportTbdrAuditToMarkdown(TbdrAuditReport report, UrpPipelineBandwidthEstimate? pipelineEstimate = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Mobile TBDR Bandwidth & LPDDR Power Audit Report");
            sb.AppendLine();

            if (report != null)
            {
                sb.AppendLine("## 1. Allocated RenderTextures Audit");
                sb.AppendLine($"- **RenderTextures Audited**: {report.totalRenderTexturesAudited} (Skipped Editor Internal: {report.skippedEditorInternalCount})");
                sb.AppendLine($"- **Est. DRAM Traffic @ 60 FPS**: {report.estimatedTotalBandwidthGbpsAt60Fps.ToString("F2", CultureInfo.InvariantCulture)} GB/s (~{report.estimatedDramPowerMilliwattsAt60Fps.ToString("F0", CultureInfo.InvariantCulture)} mW)");
                sb.AppendLine($"- **Est. DRAM Traffic @ 120 FPS**: {report.estimatedTotalBandwidthGbpsAt120Fps.ToString("F2", CultureInfo.InvariantCulture)} GB/s (~{report.estimatedDramPowerMilliwattsAt120Fps.ToString("F0", CultureInfo.InvariantCulture)} mW)");
                sb.AppendLine();

                if (report.findings != null && report.findings.Count > 0)
                {
                    sb.AppendLine("| RenderTexture | Resolution | MSAA | Color Format | Memoryless | MB/Frame | Power @ 60FPS | Recommendation |");
                    sb.AppendLine("|---|---|---:|---|---|---:|---:|---|");
                    for (int i = 0; i < report.findings.Count; i++)
                    {
                        var f = report.findings[i];
                        sb.Append("| `").Append(f.textureName).Append("` | ")
                          .Append(f.width).Append('x').Append(f.height).Append(" | ")
                          .Append(f.antiAliasing).Append("x | `")
                          .Append(f.colorFormat).Append("` | `")
                          .Append(f.memorylessMode).Append("` | ")
                          .Append(f.estimatedTileStoreMegabytesPerFrame.ToString("F2", CultureInfo.InvariantCulture)).Append(" MB | ")
                          .Append(f.estimatedDramPowerMilliwattsAt60Fps.ToString("F0", CultureInfo.InvariantCulture)).Append(" mW | ")
                          .Append(f.recommendation).AppendLine(" |");
                    }
                    sb.AppendLine();
                }
            }

            if (pipelineEstimate.HasValue)
            {
                UrpPipelineBandwidthEstimate est = pipelineEstimate.Value;
                sb.AppendLine("## 2. URP Mobile Camera Pipeline Simulation");
                sb.AppendLine($"- **Resolution**: {est.width}x{est.height} (MSAA {est.msaaSamples}x)");
                sb.AppendLine($"- **Total Traffic**: {est.totalMegabytesPerFrame.ToString("F2", CultureInfo.InvariantCulture)} MB/frame ({est.bandwidthGbpsAt60Fps.ToString("F2", CultureInfo.InvariantCulture)} GB/s @ 60 FPS | ~{est.estimatedDramPowerMilliwattsAt60Fps.ToString("F0", CultureInfo.InvariantCulture)} mW)");
                sb.AppendLine($"- **Exceeds Tier Envelope**: `{est.exceedsTierThermalEnvelope}`");
                if (est.passBreakdown != null)
                {
                    for (int i = 0; i < est.passBreakdown.Count; i++)
                        sb.AppendLine($"  - {est.passBreakdown[i]}");
                }
            }

            return sb.ToString();
        }
    }
}
