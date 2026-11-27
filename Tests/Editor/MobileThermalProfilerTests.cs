using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using YusufOkuducu.MobileThermalProfiler.Editor;

namespace YusufOkuducu.MobileThermalProfiler.Tests
{
    public sealed class MobileThermalProfilerTests
    {
        private sealed class MockUniversalRenderPipelineAsset : RenderPipelineAsset
        {
            public bool m_SupportsHDR = true;
            public int m_HDRColorBufferPrecision = 1; // _64Bits
            public int m_MSAA = 4;
            public bool m_RequireDepthTexture = true;
            public bool m_RequireOpaqueTexture = true;
            public bool m_MainLightShadowsSupported = true;
            public int m_MainLightShadowmapResolution = 4096;

            protected override RenderPipeline CreatePipeline() => null;
        }

        private sealed class MockAdpfThermalProvider : IMobileThermalProvider
        {
            public float Headroom { get; set; } = 0.91f;
            public float BatteryTempC { get; set; } = 43.5f;
            public float BatteryCurrentMa { get; set; } = 980f;

            public NativeThermalSnapshot PollThermalSnapshot(float unscaledTimeSeconds)
            {
                return new NativeThermalSnapshot
                {
                    isSupported = true,
                    osThermalState = MobileThermalState.Serious,
                    thermalHeadroomNormalized = Headroom,
                    batteryTemperatureCelsius = BatteryTempC,
                    batteryCurrentMilliamps = BatteryCurrentMa,
                    providerSource = "Mock.Android.ADPF"
                };
            }

            public void Dispose() { }
        }

        [Test]
        public void TelemetrySummary_CalculatesPercentilesJitterStreaksAndGcSpikesCorrectly()
        {
            var telemetry = new MobileThermalTelemetry(100);

            long monoBase = 10 * 1024 * 1024;
            for (int i = 0; i < 95; i++)
            {
                telemetry.PushSample(new FrameTelemetrySample
                {
                    frameIndex = i,
                    unscaledDeltaTimeMs = 16.0f,
                    cpuMainThreadMs = 8.0f,
                    cpuRenderThreadMs = 4.0f,
                    gpuFrameTimeMs = 10.0f,
                    thermalHeadroomNormalized = 0.2f,
                    monoHeapBytes = monoBase + (i == 10 ? 64 * 1024 : 0),
                    bottleneck = BottleneckKind.Balanced
                });
            }

            for (int i = 95; i < 99; i++)
            {
                telemetry.PushSample(new FrameTelemetrySample
                {
                    frameIndex = i,
                    unscaledDeltaTimeMs = 22.0f,
                    cpuMainThreadMs = 18.0f,
                    cpuRenderThreadMs = 5.0f,
                    gpuFrameTimeMs = 14.0f,
                    thermalHeadroomNormalized = 0.6f,
                    monoHeapBytes = monoBase,
                    bottleneck = BottleneckKind.CpuMainThread
                });
            }

            telemetry.PushSample(new FrameTelemetrySample
            {
                frameIndex = 99,
                unscaledDeltaTimeMs = 50.0f,
                cpuMainThreadMs = 12.0f,
                cpuRenderThreadMs = 6.0f,
                gpuFrameTimeMs = 48.0f,
                thermalHeadroomNormalized = 0.92f,
                monoHeapBytes = monoBase,
                bottleneck = BottleneckKind.ThermalThrottled
            });

            TelemetrySummary summary = telemetry.ComputeSummary(60f);

            Assert.AreEqual(100, summary.sampleCount);
            Assert.AreEqual(16.0f, summary.p50FrameMs, 0.01f);
            Assert.AreEqual(16.0f, summary.p95FrameMs, 0.01f);
            Assert.AreEqual(22.0f, summary.p99FrameMs, 0.01f);
            Assert.AreEqual(50.0f, summary.p99_9FrameMs, 0.01f);
            Assert.AreEqual(1, summary.thermalThrottleFrames);
            Assert.AreEqual(5, summary.vsyncMissFrames);
            Assert.AreEqual(5, summary.longestVSyncDropStreak);
            Assert.AreEqual(1, summary.gcAllocationSpikeFrames);
            Assert.Greater(summary.frameTimeJitterStdDevMs, 3.0f);
            Assert.AreEqual(BottleneckKind.Balanced, summary.dominantBottleneck);
        }

        [Test]
        public void TelemetrySummary_CalculatesOlsThermalDriftSlopeAndRingBufferWrapAround()
        {
            var telemetry = new MobileThermalTelemetry(50);

            for (int i = 0; i < 80; i++)
            {
                telemetry.PushSample(new FrameTelemetrySample
                {
                    frameIndex = i,
                    unscaledDeltaTimeMs = 20.0f,
                    cpuMainThreadMs = 8.0f,
                    cpuRenderThreadMs = 3.0f,
                    gpuFrameTimeMs = 10.0f + (i * 0.02f),
                    thermalHeadroomNormalized = 0.65f,
                    bottleneck = BottleneckKind.GpuFragmentOrBandwidth
                });
            }

            Assert.AreEqual(50, telemetry.Count);
            Assert.AreEqual(30, telemetry.GetSampleChronological(0).frameIndex);
            Assert.AreEqual(79, telemetry.GetSampleChronological(49).frameIndex);

            TelemetrySummary summary = telemetry.ComputeSummary(60f);
            Assert.AreEqual(1.0f, summary.thermalDriftSlopeMsPerSec, 0.05f);
            Assert.AreEqual(MobileThermalState.Serious, summary.thermalState);
        }

        [Test]
        public void Telemetry_HandlesEmptyBufferNegativeValuesAndOutOfBoundsGracefully()
        {
            var telemetry = new MobileThermalTelemetry(10);
            Assert.AreEqual(30, telemetry.Capacity);

            TelemetrySummary empty = telemetry.ComputeSummary(60f);
            Assert.AreEqual(0, empty.sampleCount);
            Assert.AreEqual(0f, empty.avgFps);

            Assert.Throws<ArgumentOutOfRangeException>(() => telemetry.GetSampleChronological(0));

            telemetry.PushSample(new FrameTelemetrySample
            {
                frameIndex = 1,
                unscaledDeltaTimeMs = float.NaN,
                cpuMainThreadMs = -5f,
                gpuFrameTimeMs = float.PositiveInfinity
            });

            FrameTelemetrySample sanitized = telemetry.GetSampleChronological(0);
            Assert.AreEqual(0f, sanitized.unscaledDeltaTimeMs);
            Assert.AreEqual(0f, sanitized.cpuMainThreadMs);
            Assert.AreEqual(0f, sanitized.gpuFrameTimeMs);

            var smoothTelemetry = new MobileThermalTelemetry(30);
            for (int i = 0; i < 10; i++)
            {
                smoothTelemetry.PushSample(new FrameTelemetrySample
                {
                    frameIndex = i,
                    unscaledDeltaTimeMs = 16.0f,
                    cpuMainThreadMs = 6.0f,
                    gpuFrameTimeMs = 8.0f,
                    allocatedMemoryBytes = -1024L,
                    monoHeapBytes = -512L
                });
            }
            Assert.AreEqual(0L, smoothTelemetry.GetSampleChronological(0).allocatedMemoryBytes);
            Assert.AreEqual(0L, smoothTelemetry.GetSampleChronological(0).monoHeapBytes);

            TelemetrySummary infSummary = smoothTelemetry.ComputeSummary(float.PositiveInfinity);
            TelemetrySummary nanSummary = smoothTelemetry.ComputeSummary(float.NaN);
            Assert.AreEqual(0, infSummary.vsyncMissFrames);
            Assert.AreEqual(0, nanSummary.vsyncMissFrames);

            string md = smoothTelemetry.ExportSummaryToMarkdown(float.PositiveInfinity);
            StringAssert.Contains("Target: 60 FPS", md);
            StringAssert.DoesNotContain("Infinity", md);
        }

        [Test]
        public void TbdrAuditor_DetectsUnresolvedMultisampleMemorylessAndEditorInternalFiltering()
        {
            var hdrMsaaFinding = TbdrBandwidthAuditor.AnalyzeRenderTexture(
                "CameraColorHDR_MSAA4x",
                2400,
                1080,
                4,
                GraphicsFormat.R16G16B16A16_SFloat,
                GraphicsFormat.D24_UNorm_S8_UInt,
                bindMultisampled: true,
                autoGenMips: false);

            var memorylessDepthFinding = TbdrBandwidthAuditor.AnalyzeRenderTexture(
                "CameraColorB10G11R11_MemorylessDepth",
                2400,
                1080,
                4,
                GraphicsFormat.B10G11R11_UFloatPack32,
                GraphicsFormat.D24_UNorm_S8_UInt,
                bindMultisampled: false,
                autoGenMips: false,
                memorylessMode: RenderTextureMemoryless.Depth);

            Assert.IsTrue(hdrMsaaFinding.hasUnresolvedMultisamplePenalty);
            Assert.IsTrue(hdrMsaaFinding.hasDepthStorePenalty);
            Assert.IsFalse(memorylessDepthFinding.hasDepthStorePenalty);
            Assert.IsTrue(memorylessDepthFinding.isDepthMemoryless);
            Assert.Greater(hdrMsaaFinding.estimatedTileStoreMegabytesPerFrame, memorylessDepthFinding.estimatedTileStoreMegabytesPerFrame * 6f);
            Assert.Greater(hdrMsaaFinding.estimatedDramPowerMilliwattsAt60Fps, 500f);

            var sceneViewRt = new RenderTexture(1920, 1080, 24, GraphicsFormat.R16G16B16A16_SFloat)
            {
                name = "SceneCamera",
                hideFlags = HideFlags.HideAndDontSave
            };
            var gameplayRt = new RenderTexture(1920, 1080, 24, GraphicsFormat.B10G11R11_UFloatPack32)
            {
                name = "GameplayColorRT"
            };
            try
            {
                Assert.IsTrue(TbdrBandwidthAuditor.IsEditorInternalRenderTexture(sceneViewRt));
                Assert.IsFalse(TbdrBandwidthAuditor.IsEditorInternalRenderTexture(gameplayRt));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneViewRt);
                UnityEngine.Object.DestroyImmediate(gameplayRt);
            }
        }

        [Test]
        public void UrpPipelineSimulator_FlagsExcessiveDepthAndOpaqueCopiesAgainstSoCTier()
        {
            UrpPipelineBandwidthEstimate heavyPipeline = TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                width: 2400,
                height: 1080,
                msaaSamples: 4,
                hdrOrLdrColorFormat: GraphicsFormat.R16G16B16A16_SFloat,
                cameraDepthTextureEnabled: true,
                cameraOpaqueTextureEnabled: true,
                postProcessingBloomEnabled: true,
                shadowmapResolution: 2048,
                socTier: MobileSoCTier.MidRangeMainstream);

            UrpPipelineBandwidthEstimate leanPipeline = TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                width: 1920,
                height: 864,
                msaaSamples: 4,
                hdrOrLdrColorFormat: GraphicsFormat.B10G11R11_UFloatPack32,
                cameraDepthTextureEnabled: false,
                cameraOpaqueTextureEnabled: false,
                postProcessingBloomEnabled: false,
                shadowmapResolution: 1024,
                socTier: MobileSoCTier.MidRangeMainstream);

            Assert.IsTrue(heavyPipeline.exceedsTierThermalEnvelope);
            Assert.IsFalse(leanPipeline.exceedsTierThermalEnvelope);
            Assert.Greater(heavyPipeline.bandwidthGbpsAt60Fps, leanPipeline.bandwidthGbpsAt60Fps * 3f);
            Assert.GreaterOrEqual(heavyPipeline.optimizationAdvice.Count, 3);
        }

        [Test]
        public void McpBridge_AutoFixRenderTextures_And_AutoTuneUrpPipeline_EliminateBandwidthHazards()
        {
            var heavyRt = new RenderTexture(2400, 1080, 24, GraphicsFormat.R16G16B16A16_SFloat)
            {
                name = "HeavyCameraTarget",
                antiAliasing = 4,
                bindTextureMS = true,
                useMipMap = true,
                autoGenerateMips = true
            };
            var compliantRt = new RenderTexture(1920, 1080, 24, GraphicsFormat.B10G11R11_UFloatPack32)
            {
                name = "CompliantMinimapRT",
                antiAliasing = 1,
                bindTextureMS = false,
                useMipMap = false,
                autoGenerateMips = false,
                memorylessMode = RenderTextureMemoryless.Depth
            };
            compliantRt.Create();
            EditorUtility.ClearDirty(compliantRt);

            try
            {
                RenderTextureAutoFixReport rtFix = MobileThermalProfilerMcpBridge.AutoFixRenderTextures(new[] { heavyRt, compliantRt });
                Assert.AreEqual(2, rtFix.totalInspected);
                Assert.AreEqual(1, rtFix.modifiedCount);
                Assert.AreEqual(4, rtFix.appliedFixes.Count);
                Assert.IsFalse(EditorUtility.IsDirty(compliantRt));
                Assert.IsTrue(compliantRt.IsCreated());
#if !UNITY_5_3_OR_NEWER
                Assert.AreEqual(0, compliantRt.ReleaseCallCount);
#endif
                Assert.IsFalse(heavyRt.bindTextureMS);
                Assert.AreEqual(GraphicsFormat.B10G11R11_UFloatPack32, heavyRt.graphicsFormat);
                Assert.IsFalse(heavyRt.autoGenerateMips);
                Assert.AreNotEqual(RenderTextureMemoryless.None, heavyRt.memorylessMode & RenderTextureMemoryless.Depth);
                Assert.Less(rtFix.bandwidthGbpsAfter, rtFix.bandwidthGbpsBefore * 0.35f);
                Assert.Greater(rtFix.dramPowerMilliwattsSavedAt60Fps, 400f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(compliantRt);
                UnityEngine.Object.DestroyImmediate(heavyRt);
            }

            UrpPipelineAutoTuneReport tuneReport = MobileThermalProfilerMcpBridge.AutoTuneUrpPipelineForSoCTier(
                width: 2400,
                height: 1080,
                msaaSamples: 4,
                colorFormat: GraphicsFormat.R16G16B16A16_SFloat,
                cameraDepthTextureEnabled: true,
                cameraOpaqueTextureEnabled: true,
                postProcessingBloomEnabled: true,
                shadowmapResolution: 2048,
                socTier: MobileSoCTier.MidRangeMainstream);

            Assert.IsTrue(tuneReport.beforeEstimate.exceedsTierThermalEnvelope);
            Assert.IsTrue(tuneReport.modified);
            Assert.IsFalse(tuneReport.afterEstimate.exceedsTierThermalEnvelope);
            Assert.AreEqual(GraphicsFormat.B10G11R11_UFloatPack32, tuneReport.tunedColorFormat);
            Assert.IsFalse(tuneReport.tunedOpaqueTextureEnabled);
            Assert.Greater(tuneReport.dramPowerMilliwattsSavedAt60Fps, 300f);
        }

        [Test]
        public void NativeThermalBridge_RateLimitsAdpfHeadroomAndCapturesBatteryMetrics()
        {
            float lastPoll = -999f;
            float cached = -1f;
            int osCalls = 0;

            float h1 = MobileNativeThermalBridge.EvaluateRateLimitedAdpfHeadroom(1.0f, ref lastPoll, ref cached, () => { osCalls++; return 0.62f; });
            Assert.AreEqual(1, osCalls);
            Assert.AreEqual(0.62f, h1, 0.001f);

            // Polled 0.4s later (< 1.5s limit): must NOT invoke OS API
            float h2 = MobileNativeThermalBridge.EvaluateRateLimitedAdpfHeadroom(1.4f, ref lastPoll, ref cached, () => { osCalls++; return float.NaN; });
            Assert.AreEqual(1, osCalls);
            Assert.AreEqual(0.62f, h2, 0.001f);

            // Polled 2.0s later: OS returns NaN, cached value preserved safely
            float h3 = MobileNativeThermalBridge.EvaluateRateLimitedAdpfHeadroom(3.0f, ref lastPoll, ref cached, () => { osCalls++; return float.NaN; });
            Assert.AreEqual(2, osCalls);
            Assert.AreEqual(0.62f, h3, 0.001f);

            Assert.AreEqual(MobileThermalState.Nominal, MobileNativeThermalBridge.MapAndroidThermalStatus(0));
            Assert.AreEqual(MobileThermalState.Serious, MobileNativeThermalBridge.MapAndroidThermalStatus(3));
            Assert.AreEqual(MobileThermalState.Critical, MobileNativeThermalBridge.MapAndroidThermalStatus(5));

            var mockProvider = new MockAdpfThermalProvider();
            var telemetry = new MobileThermalTelemetry(30);
            FrameTelemetrySample sample = telemetry.CaptureFrame(60f, -1f, mockProvider);
            Assert.AreEqual(0.91f, sample.thermalHeadroomNormalized, 0.001f);
            Assert.AreEqual(43.5f, sample.batteryTemperatureCelsius, 0.01f);
            Assert.AreEqual(980f, sample.batteryCurrentMilliamps, 0.1f);

            telemetry.ResetGpuBaseline();
            Assert.AreEqual(0, telemetry.BaselineSamplesCollected);
        }

        [Test]
        public void LiveUrpAuditor_AstcAuditor_And_CiQualityGate_EnforceMobileBestPractices()
        {
            var mockUrp = ScriptableObject.CreateInstance<MockUniversalRenderPipelineAsset>();
            mockUrp.name = "TestMobileURPAsset";
            try
            {
                LiveUrpAssetAuditResult before = MobileUrpAndAstcAuditor.AuditActiveUrpAsset(mockUrp, 2400, 1080, MobileSoCTier.MidRangeMainstream);
                Assert.IsTrue(before.hasActiveUrpAsset);
                Assert.IsTrue(before.is64BitHdrColorBuffer);
                Assert.IsTrue(before.supportsCameraOpaqueTexture);
                Assert.IsTrue(before.estimatedBandwidth.exceedsTierThermalEnvelope);

                UrpPipelineAutoTuneReport tune = MobileUrpAndAstcAuditor.AutoTuneActiveUrpAsset(MobileSoCTier.MidRangeMainstream, mockUrp, 2400, 1080);
                Assert.IsTrue(tune.modified);
                Assert.AreEqual(0, mockUrp.m_HDRColorBufferPrecision);
                Assert.IsFalse(mockUrp.m_RequireOpaqueTexture);

                MobileTextureCompressionFinding nonAstc = MobileUrpAndAstcAuditor.EvaluateTextureAstcCompliance(
                    "Assets/UI/HeroBg.png", "HeroBg", 2048, 2048, true, "RGBA32", "RGBA32");
                MobileTextureCompressionFinding goodAstc = MobileUrpAndAstcAuditor.EvaluateTextureAstcCompliance(
                    "Assets/Env/Rock.png", "Rock", 2048, 2048, true, "ASTC_6x6", "ASTC_6x6");
                Assert.IsFalse(nonAstc.isAstcCompliant);
                Assert.IsTrue(goodAstc.isAstcCompliant);
                Assert.Greater(nonAstc.estimatedMemoryMegabytes, goodAstc.estimatedMemoryMegabytes * 10f);

                bool gateFail = MobileThermalProfilerCli.EvaluateCiQualityGate(null, before.estimatedBandwidth, MobileSoCTier.MidRangeMainstream, -1f, out string reason);
                Assert.IsFalse(gateFail);
                StringAssert.Contains("exceeds sustained SoC budget", reason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mockUrp);
            }
        }

        [Test]
        public void McpBridge_And_LoopbackHttpServer_EnforceProtocolNotificationsAndSecurity()
        {
            string initRes = MobileThermalProfilerMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""id"":1,""method"":""initialize""}");
            StringAssert.Contains(@"""protocolVersion"":""2024-11-05""", initRes);
            StringAssert.Contains(@"""version"":""2.0.1""", initRes);

            // JSON-RPC Notification (no id) returns empty string
            string notifRes = MobileThermalProfilerMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""method"":""notifications/initialized""}");
            Assert.AreEqual(string.Empty, notifRes);

            // Ping & resources/list
            string pingRes = MobileThermalProfilerMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""id"":11,""method"":""ping""}");
            StringAssert.Contains(@"""result"":{}", pingRes);

            string resList = MobileThermalProfilerMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""id"":12,""method"":""resources/list""}");
            StringAssert.Contains(MobileThermalProfilerMcpBridge.LatestReportResourceUri, resList);

            // Path traversal rejection in audit_astc_textures
            string traversalRes = MobileThermalProfilerMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""id"":13,""method"":""tools/call"",""params"":{""name"":""thermal_profiler.audit_astc_textures"",""arguments"":{""rootDirectory"":""../../etc""}}}");
            StringAssert.Contains("-32602", traversalRes);

            // Host header guard checks IPv4, localhost, and IPv6 loopback while rejecting DNS rebinding domains
            Assert.IsTrue(MobileThermalMcpLiveServer.IsAllowedHostHeader("127.0.0.1:51234"));
            Assert.IsTrue(MobileThermalMcpLiveServer.IsAllowedHostHeader("[::1]:51234"));
            Assert.IsFalse(MobileThermalMcpLiveServer.IsAllowedHostHeader("evil.rebind.attacker.com:51234"));

            // Live Loopback HTTP Server security & JSON-RPC round-trip (NUnit 3.5 void-compatible)
            Task.Run(async () =>
            {
                using (var server = new MobileThermalMcpLiveServer(dispatchDirectlyOnBackgroundThreadForTests: true))
                {
                    server.Start(0, "secret-session-token-123");
                    using (var http = new HttpClient())
                    {
                        var unauthResp = await http.PostAsync(
                            server.EndpointUrl,
                            new StringContent(@"{""jsonrpc"":""2.0"",""id"":1,""method"":""ping""}", Encoding.UTF8, "application/json"));
                        Assert.AreEqual(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

                        var badOriginReq = new HttpRequestMessage(HttpMethod.Post, server.EndpointUrl)
                        {
                            Content = new StringContent(@"{""jsonrpc"":""2.0"",""id"":1,""method"":""ping""}", Encoding.UTF8, "application/json")
                        };
                        badOriginReq.Headers.Add("Authorization", "Bearer secret-session-token-123");
                        badOriginReq.Headers.Add("Origin", "https://evil.example.com");
                        var badOriginResp = await http.SendAsync(badOriginReq);
                        Assert.AreEqual(HttpStatusCode.Forbidden, badOriginResp.StatusCode);

                        var notifReq = new HttpRequestMessage(HttpMethod.Post, server.EndpointUrl)
                        {
                            Content = new StringContent(@"{""jsonrpc"":""2.0"",""method"":""notifications/initialized""}", Encoding.UTF8, "application/json")
                        };
                        notifReq.Headers.Add("Authorization", "Bearer secret-session-token-123");
                        var notifHttpResp = await http.SendAsync(notifReq);
                        Assert.AreEqual(HttpStatusCode.Accepted, notifHttpResp.StatusCode);

                        var okReq = new HttpRequestMessage(HttpMethod.Post, server.EndpointUrl)
                        {
                            Content = new StringContent(@"{""jsonrpc"":""2.0"",""id"":2,""method"":""tools/list""}", Encoding.UTF8, "application/json")
                        };
                        okReq.Headers.Add("Authorization", "Bearer secret-session-token-123");
                        var okResp = await http.SendAsync(okReq);
                        Assert.AreEqual(HttpStatusCode.OK, okResp.StatusCode);
                        string body = await okResp.Content.ReadAsStringAsync();
                        StringAssert.Contains("thermal_profiler.audit_astc_textures", body);
                    }
                }
            }).GetAwaiter().GetResult();
        }

        [Test]
        public void UiToolkitWindow_SupportsVirtualized20kRowsSparklineAndAutoTune()
        {
            var win = ScriptableObject.CreateInstance<ThermalBandwidthProfilerWindow>();
            var rt1 = new RenderTexture(2048, 2048, 16, GraphicsFormat.R8G8B8A8_UNorm)
            {
                name = "ShadowMapAtlas",
                antiAliasing = 1
            };
            var rt2 = new RenderTexture(2400, 1080, 24, GraphicsFormat.R16G16B16A16_SFloat)
            {
                name = "UnresolvedColorMSAA",
                antiAliasing = 4,
                bindTextureMS = true
            };

            try
            {
                win.CreateGUI();
                Assert.Greater(win.rootVisualElement.childCount, 0);
                Assert.IsNotNull(win.VirtualizedTableView);
                Assert.IsNotNull(win.SparklineGraph);

                TbdrAuditReport customReport = TbdrBandwidthAuditor.AuditRenderTextures(new[] { rt1, rt2 });
                win.SetCustomAuditReport(customReport);
                Assert.AreEqual(2, win.GetFilteredFindings().Count);

                win.SetSearchFilter("UnresolvedColorMSAA");
                Assert.AreEqual(1, win.GetFilteredFindings().Count);
                Assert.AreEqual("UnresolvedColorMSAA", win.GetFilteredFindings()[0].textureName);

                // Stress-test virtualized MultiColumnListView with 20,000 findings (zero truncation)
                var massiveReport = new TbdrAuditReport { totalRenderTexturesAudited = 20000 };
                for (int i = 0; i < 20000; i++)
                {
                    massiveReport.findings.Add(new RenderTextureBandwidthFinding
                    {
                        textureName = $"SyntheticRT_{i}",
                        width = 1024,
                        height = 1024,
                        antiAliasing = 1,
                        colorFormat = GraphicsFormat.B10G11R11_UFloatPack32,
                        recommendation = "Optimal"
                    });
                }
                win.SetSearchFilter(string.Empty);
                win.SetCustomAuditReport(massiveReport);
                Assert.AreEqual(20000, win.VirtualizedTableView.itemsSource.Count);

                win.ConfigurePipelineSimulator(
                    2400, 1080, 4, GraphicsFormat.R16G16B16A16_SFloat,
                    depthTex: true, opaqueTex: true, bloom: true, shadowRes: 2048, tier: MobileSoCTier.MidRangeMainstream);
                Assert.IsTrue(win.CurrentPipelineEstimate.exceedsTierThermalEnvelope);

                win.ApplyPipelineAutoTune();
                Assert.IsFalse(win.CurrentPipelineEstimate.exceedsTierThermalEnvelope);

                Assert.IsNotNull(typeof(MobileThermalProfilerCli).GetMethod("RunMcpAuditJson", Type.EmptyTypes));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rt1);
                UnityEngine.Object.DestroyImmediate(rt2);
                UnityEngine.Object.DestroyImmediate(win);
            }
        }

        [Test]
        public void PortraitDepthRtUirAtlasAndDisabledShadowAutoTune_AreHandledCorrectly()
        {
            // 1. Portrait mobile resolution (810x1755) must flag & auto-fix persistent depth store
            RenderTextureBandwidthFinding portraitDepth = TbdrBandwidthAuditor.AnalyzeRenderTexture(
                "_CameraDepthAttachment_810x1755",
                810, 1755, 1,
                GraphicsFormat.None,
                GraphicsFormat.D24_UNorm_S8_UInt,
                bindMultisampled: false,
                autoGenMips: false,
                memorylessMode: RenderTextureMemoryless.None);

            Assert.IsTrue(portraitDepth.hasDepthStorePenalty);
            StringAssert.Contains("DEPTH STORE HAZARD", portraitDepth.recommendation);

            var portraitRt = new RenderTexture(810, 1755, 24, GraphicsFormat.R8G8B8A8_UNorm)
            {
                name = "PortraitCameraTarget",
                memorylessMode = RenderTextureMemoryless.None
            };
            var uirAtlasRt = new RenderTexture(256, 256, 0, GraphicsFormat.R8G8B8A8_SRGB)
            {
                name = "UIR Dynamic Atlas Page 9"
            };
            var mockUrp = ScriptableObject.CreateInstance<MockUniversalRenderPipelineAsset>();
            mockUrp.m_SupportsHDR = true;
            mockUrp.m_HDRColorBufferPrecision = 0;
            mockUrp.m_MSAA = 1;
            mockUrp.m_RequireDepthTexture = true;
            mockUrp.m_RequireOpaqueTexture = false;
            mockUrp.m_MainLightShadowsSupported = false;
            mockUrp.m_MainLightShadowmapResolution = 2048;

            bool prevFrameTiming = PlayerSettings.enableFrameTimingStats;
            try
            {
                Assert.IsTrue(TbdrBandwidthAuditor.IsEditorInternalRenderTexture(uirAtlasRt));

                RenderTextureAutoFixReport fix = MobileThermalProfilerMcpBridge.AutoFixRenderTextures(new[] { portraitRt });
                Assert.AreEqual(1, fix.modifiedCount);
                Assert.AreNotEqual(RenderTextureMemoryless.None, portraitRt.memorylessMode & RenderTextureMemoryless.Depth);

                UrpPipelineAutoTuneReport tune = MobileUrpAndAstcAuditor.AutoTuneActiveUrpAsset(
                    MobileSoCTier.EntryLevelBudget, mockUrp);
                Assert.IsTrue(tune.modified);
                Assert.IsFalse(mockUrp.m_RequireDepthTexture);
                // Must NOT corrupt ShadowResolution enum to 0 when main light shadows are disabled!
                Assert.AreEqual(2048, mockUrp.m_MainLightShadowmapResolution);
            }
            finally
            {
                PlayerSettings.enableFrameTimingStats = prevFrameTiming;
                UnityEngine.Object.DestroyImmediate(portraitRt);
                UnityEngine.Object.DestroyImmediate(uirAtlasRt);
                UnityEngine.Object.DestroyImmediate(mockUrp);
            }
        }
    }
}
