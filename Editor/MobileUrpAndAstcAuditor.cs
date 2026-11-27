using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace YusufOkuducu.MobileThermalProfiler.Editor
{
    [Serializable]
    public struct LiveUrpAssetAuditResult
    {
        public bool hasActiveUrpAsset;
        public string pipelineAssetName;
        public string pipelineAssetPath;
        public bool supportsHdr;
        public bool is64BitHdrColorBuffer;
        public int msaaSampleCount;
        public bool supportsCameraDepthTexture;
        public bool supportsCameraOpaqueTexture;
        public int mainLightShadowmapResolution;
        public bool frameTimingStatsEnabled;
        public UrpPipelineBandwidthEstimate estimatedBandwidth;
        public List<string> findings;
    }

    [Serializable]
    public struct MobileTextureCompressionFinding
    {
        public string assetPath;
        public string textureName;
        public int width;
        public int height;
        public bool mipmapEnabled;
        public string androidFormat;
        public string iosFormat;
        public bool isAstcCompliant;
        public float estimatedMemoryMegabytes;
        public string recommendation;
    }

    [Serializable]
    public sealed class MobileAstcAuditReport
    {
        public int totalTexturesAudited;
        public int nonAstcCount;
        public float avoidableMemoryMegabytes;
        public List<MobileTextureCompressionFinding> findings = new List<MobileTextureCompressionFinding>();
    }

    /// <summary>
    /// Inspects and Undo-safely optimizes the active UniversalRenderPipelineAsset, PlayerSettings.enableFrameTimingStats,
    /// and mobile TextureImporter ASTC compression settings to eliminate LPDDR bandwidth waste.
    /// </summary>
    public static class MobileUrpAndAstcAuditor
    {
        public static LiveUrpAssetAuditResult AuditActiveUrpAsset(
            ScriptableObject overridePipelineAsset = null,
            int targetWidth = 2400,
            int targetHeight = 1080,
            MobileSoCTier socTier = MobileSoCTier.MidRangeMainstream)
        {
            ScriptableObject asset = overridePipelineAsset != null
                ? overridePipelineAsset
                : GraphicsSettings.currentRenderPipeline;

            var result = new LiveUrpAssetAuditResult
            {
                frameTimingStatsEnabled = PlayerSettings.enableFrameTimingStats,
                findings = new List<string>()
            };

            if (!result.frameTimingStatsEnabled)
            {
                result.findings.Add(
                    "FRAME TIMING STATS DISABLED: PlayerSettings.enableFrameTimingStats is false; FrameTimingManager GPU & RenderThread timings will read 0 on mobile builds.");
            }

            if (asset == null || asset.GetType().Name.IndexOf("UniversalRenderPipelineAsset", StringComparison.Ordinal) < 0)
            {
                result.pipelineAssetName = asset != null ? asset.name : "<None>";
                result.findings.Add("No active UniversalRenderPipelineAsset assigned in GraphicsSettings.currentRenderPipeline.");
                return result;
            }

            result.hasActiveUrpAsset = true;
            result.pipelineAssetName = asset.name;
            result.pipelineAssetPath = AssetDatabase.GetAssetPath(asset);

            ReadUrpProperties(
                asset,
                out result.supportsHdr,
                out result.is64BitHdrColorBuffer,
                out result.msaaSampleCount,
                out result.supportsCameraDepthTexture,
                out result.supportsCameraOpaqueTexture,
                out result.mainLightShadowmapResolution);

            GraphicsFormat colorFmt = !result.supportsHdr
                ? GraphicsFormat.R8G8B8A8_SRGB
                : (result.is64BitHdrColorBuffer ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.B10G11R11_UFloatPack32);

            result.estimatedBandwidth = TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                targetWidth,
                targetHeight,
                result.msaaSampleCount,
                colorFmt,
                result.supportsCameraDepthTexture,
                result.supportsCameraOpaqueTexture,
                postProcessingBloomEnabled: result.supportsHdr,
                shadowmapResolution: result.mainLightShadowmapResolution,
                socTier: socTier);

            if (result.supportsHdr && result.is64BitHdrColorBuffer)
            {
                result.findings.Add("64-BIT HDR COLOR BUFFER: Switch m_HDRColorBufferPrecision to _32Bits (R11G11B10) to halve tile color store bandwidth.");
            }
            if (result.supportsCameraOpaqueTexture)
            {
                result.findings.Add("OPAQUE TEXTURE ENABLED: m_RequireOpaqueTexture splits mobile TBDR render passes and flushes tiles to DRAM.");
            }
            if (result.supportsCameraDepthTexture)
            {
                result.findings.Add("DEPTH TEXTURE COPY ENABLED: m_RequireDepthTexture forces depth resolve out of memoryless on-chip SRAM.");
            }

            return result;
        }

        public static UrpPipelineAutoTuneReport AutoTuneActiveUrpAsset(
            MobileSoCTier socTier = MobileSoCTier.MidRangeMainstream,
            ScriptableObject overridePipelineAsset = null,
            int targetWidth = 2400,
            int targetHeight = 1080)
        {
            ScriptableObject asset = overridePipelineAsset != null
                ? overridePipelineAsset
                : GraphicsSettings.currentRenderPipeline;

            bool enabledFrameTiming = false;
            if (!PlayerSettings.enableFrameTimingStats)
            {
                PlayerSettings.enableFrameTimingStats = true;
                enabledFrameTiming = true;
            }

            if (asset == null || asset.GetType().Name.IndexOf("UniversalRenderPipelineAsset", StringComparison.Ordinal) < 0)
            {
                var fallback = MobileThermalProfilerMcpBridge.AutoTuneUrpPipelineForSoCTier(
                    targetWidth, targetHeight, 4, GraphicsFormat.B10G11R11_UFloatPack32,
                    false, false, true, 2048, socTier);
                if (enabledFrameTiming)
                {
                    fallback.modified = true;
                    fallback.appliedOptimizations.Add("Enabled PlayerSettings.enableFrameTimingStats for on-device GPU/CPU frame timing capture.");
                }
                return fallback;
            }

            ReadUrpProperties(
                asset,
                out bool supportsHdr,
                out bool is64BitHdr,
                out int msaa,
                out bool depthTex,
                out bool opaqueTex,
                out int shadowRes);

            GraphicsFormat beforeFmt = !supportsHdr
                ? GraphicsFormat.R8G8B8A8_SRGB
                : (is64BitHdr ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.B10G11R11_UFloatPack32);

            UrpPipelineAutoTuneReport report = MobileThermalProfilerMcpBridge.AutoTuneUrpPipelineForSoCTier(
                targetWidth, targetHeight, msaa, beforeFmt, depthTex, opaqueTex, supportsHdr, shadowRes, socTier);

            if (report.modified)
            {
                Undo.RecordObject(asset, "Auto-Tune URP Asset for Mobile TBDR Budget");
                WriteUrpProperties(
                    asset,
                    use32BitHdr: report.tunedColorFormat == GraphicsFormat.B10G11R11_UFloatPack32,
                    depthTex: report.tunedDepthTextureEnabled,
                    opaqueTex: report.tunedOpaqueTextureEnabled,
                    shadowRes: report.tunedShadowResolution);
                EditorUtility.SetDirty(asset);
            }

            if (enabledFrameTiming)
            {
                report.modified = true;
                report.appliedOptimizations.Add("Enabled PlayerSettings.enableFrameTimingStats for accurate FrameTimingManager GPU telemetry.");
            }

            return report;
        }

        public static MobileAstcAuditReport AuditProjectMobileTextures(string rootFolder = "Assets")
        {
            var report = new MobileAstcAuditReport();
            if (string.IsNullOrWhiteSpace(rootFolder))
                rootFolder = "Assets";

            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { rootFolder });
            if (guids == null || guids.Length == 0)
                return report;

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;

                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (tex == null || importer == null) continue;

                string androidFmt = GetPlatformFormatName(importer, "Android");
                string iosFmt = GetPlatformFormatName(importer, "iPhone");

                MobileTextureCompressionFinding finding = EvaluateTextureAstcCompliance(
                    path,
                    tex.name,
                    tex.width,
                    tex.height,
                    importer.mipmapEnabled,
                    androidFmt,
                    iosFmt);

                report.totalTexturesAudited++;
                if (!finding.isAstcCompliant)
                {
                    report.nonAstcCount++;
                    // ASTC 6x6 uses ~0.89 bits/pixel vs 32-bit RGBA32 -> ~88% savings
                    report.avoidableMemoryMegabytes += finding.estimatedMemoryMegabytes * 0.75f;
                }
                report.findings.Add(finding);
            }

            report.findings.Sort((a, b) =>
            {
                int cmp = a.isAstcCompliant.CompareTo(b.isAstcCompliant);
                if (cmp != 0) return cmp;
                return b.estimatedMemoryMegabytes.CompareTo(a.estimatedMemoryMegabytes);
            });

            return report;
        }

        public static MobileTextureCompressionFinding EvaluateTextureAstcCompliance(
            string assetPath,
            string textureName,
            int width,
            int height,
            bool mipmapEnabled,
            string androidFormat,
            string iosFormat)
        {
            int safeW = Math.Max(1, width);
            int safeH = Math.Max(1, height);
            string aFmt = androidFormat ?? "Automatic";
            string iFmt = iosFormat ?? "Automatic";

            bool androidAstc = aFmt.IndexOf("ASTC", StringComparison.OrdinalIgnoreCase) >= 0;
            bool iosAstc = iFmt.IndexOf("ASTC", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isCompliant = androidAstc && iosAstc;

            float bpp = isCompliant ? 0.89f : (IsUncompressedFormatName(aFmt) || IsUncompressedFormatName(iFmt) ? 32f : 8f);
            float mipFactor = mipmapEnabled ? 1.333f : 1.0f;
            float estMb = ((float)safeW * safeH * (bpp / 8f) * mipFactor) / (1024f * 1024f);

            string rec = isCompliant
                ? "Optimal ASTC block compression configured for both Android & iOS."
                : $"NON-ASTC MOBILE FORMAT (Android={aFmt}, iOS={iFmt}): Configure platform overrides to ASTC 6x6 (Albedo/Normal) or ASTC 8x8 (Roughness/UI) to cut LPDDR texture fetch bandwidth by up to 85%.";

            return new MobileTextureCompressionFinding
            {
                assetPath = assetPath ?? string.Empty,
                textureName = string.IsNullOrEmpty(textureName) ? "<Texture>" : textureName,
                width = safeW,
                height = safeH,
                mipmapEnabled = mipmapEnabled,
                androidFormat = aFmt,
                iosFormat = iFmt,
                isAstcCompliant = isCompliant,
                estimatedMemoryMegabytes = estMb,
                recommendation = rec
            };
        }

        private static bool IsUncompressedFormatName(string fmt)
        {
            if (string.IsNullOrEmpty(fmt)) return false;
            return fmt.IndexOf("RGBA32", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   fmt.IndexOf("ARGB32", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   fmt.IndexOf("RGB24", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   fmt.IndexOf("RGBAHalf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   fmt.IndexOf("RGBAFloat", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string GetPlatformFormatName(TextureImporter importer, string platform)
        {
            try
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                if (settings != null && settings.overridden)
                    return settings.format.ToString();
                return "Automatic(NotOverridden)";
            }
            catch
            {
                return "Automatic";
            }
        }

        private static void ReadUrpProperties(
            ScriptableObject asset,
            out bool supportsHdr,
            out bool is64BitHdr,
            out int msaa,
            out bool depthTex,
            out bool opaqueTex,
            out int shadowRes)
        {
            Type t = asset.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            supportsHdr = ReadBoolMember(asset, t, flags, "supportsHDR", "m_SupportsHDR", true);
            int hdrPrecision = ReadIntOrEnumMember(asset, t, flags, "hdrColorBufferPrecision", "m_HDRColorBufferPrecision", 0);
            is64BitHdr = hdrPrecision == 1; // HDRColorBufferPrecision._64Bits == 1
            msaa = Math.Max(1, ReadIntOrEnumMember(asset, t, flags, "msaaSampleCount", "m_MSAA", 1));
            depthTex = ReadBoolMember(asset, t, flags, "supportsCameraDepthTexture", "m_RequireDepthTexture", false);
            opaqueTex = ReadBoolMember(asset, t, flags, "supportsCameraOpaqueTexture", "m_RequireOpaqueTexture", false);
            bool mainLightShadowsEnabled = ReadBoolMember(asset, t, flags, "supportsMainLightShadows", "m_MainLightShadowsSupported", true);
            shadowRes = mainLightShadowsEnabled
                ? ReadIntOrEnumMember(asset, t, flags, "mainLightShadowmapResolution", "m_MainLightShadowmapResolution", 2048)
                : 0;
        }

        private static void WriteUrpProperties(
            ScriptableObject asset,
            bool use32BitHdr,
            bool depthTex,
            bool opaqueTex,
            int shadowRes)
        {
            Type t = asset.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            if (use32BitHdr)
                WriteIntOrEnumMember(asset, t, flags, "hdrColorBufferPrecision", "m_HDRColorBufferPrecision", 0);

            WriteBoolMember(asset, t, flags, "supportsCameraDepthTexture", "m_RequireDepthTexture", depthTex);
            WriteBoolMember(asset, t, flags, "supportsCameraOpaqueTexture", "m_RequireOpaqueTexture", opaqueTex);

            // Never write 0 into ShadowResolution enum when main light shadows are disabled.
            if (shadowRes > 0)
                WriteIntOrEnumMember(asset, t, flags, "mainLightShadowmapResolution", "m_MainLightShadowmapResolution", shadowRes);
        }

        private static bool ReadBoolMember(object obj, Type t, BindingFlags flags, string propName, string fieldName, bool fallback)
        {
            PropertyInfo p = t.GetProperty(propName, flags);
            if (p != null && p.PropertyType == typeof(bool))
                return (bool)p.GetValue(obj);
            FieldInfo f = t.GetField(fieldName, flags);
            if (f != null && f.FieldType == typeof(bool))
                return (bool)f.GetValue(obj);
            return fallback;
        }

        private static int ReadIntOrEnumMember(object obj, Type t, BindingFlags flags, string propName, string fieldName, int fallback)
        {
            PropertyInfo p = t.GetProperty(propName, flags);
            if (p != null && (p.PropertyType == typeof(int) || p.PropertyType.IsEnum))
                return Convert.ToInt32(p.GetValue(obj));
            FieldInfo f = t.GetField(fieldName, flags);
            if (f != null && (f.FieldType == typeof(int) || f.FieldType.IsEnum))
                return Convert.ToInt32(f.GetValue(obj));
            return fallback;
        }

        private static void WriteBoolMember(object obj, Type t, BindingFlags flags, string propName, string fieldName, bool val)
        {
            PropertyInfo p = t.GetProperty(propName, flags);
            if (p != null && p.CanWrite && p.PropertyType == typeof(bool))
            {
                p.SetValue(obj, val);
                return;
            }
            FieldInfo f = t.GetField(fieldName, flags);
            if (f != null && f.FieldType == typeof(bool))
                f.SetValue(obj, val);
        }

        private static void WriteIntOrEnumMember(object obj, Type t, BindingFlags flags, string propName, string fieldName, int val)
        {
            PropertyInfo p = t.GetProperty(propName, flags);
            if (p != null && p.CanWrite)
            {
                object converted = p.PropertyType.IsEnum ? Enum.ToObject(p.PropertyType, val) : val;
                p.SetValue(obj, converted);
                return;
            }
            FieldInfo f = t.GetField(fieldName, flags);
            if (f != null)
            {
                object converted = f.FieldType.IsEnum ? Enum.ToObject(f.FieldType, val) : val;
                f.SetValue(obj, converted);
            }
        }
    }
}
