using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace YusufOkuducu.MobileThermalProfiler.Samples
{
    /// <summary>
    /// Sample scene controller demonstrating on-device Android ADPF / iOS ThermalState telemetry
    /// and dynamic quality scaling when thermal headroom approaches throttling.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MobileThermalDemoController : MonoBehaviour
    {
        [SerializeField] private float targetFps = 60f;
        [SerializeField] private MobileSoCTier deviceTier = MobileSoCTier.MidRangeMainstream;

        private MobileThermalTelemetry _telemetry;
        private IMobileThermalProvider _provider;

        private void Awake()
        {
            Application.targetFrameRate = Mathf.RoundToInt(targetFps);
            _telemetry = new MobileThermalTelemetry(600);
            _provider = MobileNativeThermalBridge.CreateDefault();

            UrpPipelineBandwidthEstimate estimate = TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                Screen.width,
                Screen.height,
                QualitySettings.antiAliasing > 0 ? QualitySettings.antiAliasing : 1,
                GraphicsFormat.B10G11R11_UFloatPack32,
                cameraDepthTextureEnabled: false,
                cameraOpaqueTextureEnabled: false,
                postProcessingBloomEnabled: true,
                shadowmapResolution: 1024,
                socTier: deviceTier);

            Debug.Log(
                $"[MobileThermalDemo] Estimated URP Traffic: {estimate.bandwidthGbpsAt60Fps:F2} GB/s " +
                $"(~{estimate.estimatedDramPowerMilliwattsAt60Fps:F0} mW DRAM Power, WithinBudget={!estimate.exceedsTierThermalEnvelope})");
        }

        private void Update()
        {
            FrameTelemetrySample sample = _telemetry.CaptureFrame(targetFps, -1f, _provider);
            if (sample.bottleneck == BottleneckKind.ThermalThrottled && Application.targetFrameRate > 30)
            {
                Application.targetFrameRate = 45;
            }
        }

        private void OnDestroy()
        {
            _provider?.Dispose();
        }
    }
}
