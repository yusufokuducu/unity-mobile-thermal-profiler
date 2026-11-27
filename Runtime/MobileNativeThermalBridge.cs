using System;
using UnityEngine;

namespace YusufOkuducu.MobileThermalProfiler
{
    [Serializable]
    public struct NativeThermalSnapshot
    {
        public bool isSupported;
        public MobileThermalState osThermalState;
        public float thermalHeadroomNormalized; // 0.0 (cool) -> 1.0 (throttling threshold)
        public float batteryTemperatureCelsius;
        public float batteryCurrentMilliamps;
        public string providerSource;
    }

    public interface IMobileThermalProvider : IDisposable
    {
        NativeThermalSnapshot PollThermalSnapshot(float unscaledTimeSeconds);
    }

    /// <summary>
    /// Hardware thermal bridge for Android ADPF (PowerManager thermal status listener + 1.5s rate-limited
    /// getThermalHeadroom API 30+ + BatteryManager temperature/current), iOS NSProcessInfo.thermalState,
    /// and Unity Adaptive Performance when installed.
    /// </summary>
    public sealed class MobileNativeThermalBridge : IMobileThermalProvider
    {
        // Android ADPF rate-limits PowerManager.getThermalHeadroom() to ~1 Hz; polling faster returns NaN.
        public const float MinimumHeadroomPollIntervalSec = 1.5f;

        private static IMobileThermalProvider _customProviderOverride;

#if UNITY_ANDROID && !UNITY_EDITOR
        private float _lastHeadroomPollTime = -999f;
        private float _cachedHeadroomNormalized = -1f;
        private int _cachedAndroidThermalStatus;
        private float _cachedBatteryCelsius;
        private float _cachedBatteryMilliamps;
        private AndroidJavaObject _powerManager;
        private AndroidJavaObject _batteryManager;
        private AndroidJavaObject _appContext;
        private AndroidThermalStatusProxy _statusListenerProxy;
        private int _androidSdkInt;
#endif
        private bool _disposed;

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern int YusufMobileThermal_GetIOSThermalState();

        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void YusufMobileThermal_RegisterNotifications();
#endif

        public static void SetCustomProviderForTesting(IMobileThermalProvider provider)
        {
            _customProviderOverride = provider;
        }

        public static IMobileThermalProvider CreateDefault()
        {
            if (_customProviderOverride != null)
                return _customProviderOverride;
            return new MobileNativeThermalBridge();
        }

        public MobileNativeThermalBridge()
        {
            InitializePlatformBridge();
        }

        private void InitializePlatformBridge()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var versionCls = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    _androidSdkInt = versionCls.GetStatic<int>("SDK_INT");
                }

                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (activity != null)
                    {
                        _appContext = activity.Call<AndroidJavaObject>("getApplicationContext");
                        _powerManager = _appContext.Call<AndroidJavaObject>("getSystemService", "power");
                        _batteryManager = _appContext.Call<AndroidJavaObject>("getSystemService", "batterymanager");

                        if (_androidSdkInt >= 29 && _powerManager != null)
                        {
                            _cachedAndroidThermalStatus = _powerManager.Call<int>("getCurrentThermalStatus");
                            _statusListenerProxy = new AndroidThermalStatusProxy(status => _cachedAndroidThermalStatus = status);
                            _powerManager.Call("addThermalStatusListener", _statusListenerProxy);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Safely degrade to frame-timing DVFS estimation on restricted OEM ROMs
            }
#elif UNITY_IOS && !UNITY_EDITOR
            try
            {
                YusufMobileThermal_RegisterNotifications();
            }
            catch (Exception)
            {
                // Safely degrade if native symbol is stripped
            }
#endif
        }

        public NativeThermalSnapshot PollThermalSnapshot(float unscaledTimeSeconds)
        {
            if (_customProviderOverride != null && !ReferenceEquals(_customProviderOverride, this))
                return _customProviderOverride.PollThermalSnapshot(unscaledTimeSeconds);

#if UNITY_ANDROID && !UNITY_EDITOR
            if (_powerManager != null && _androidSdkInt >= 29)
            {
                if (_androidSdkInt >= 30 && (unscaledTimeSeconds - _lastHeadroomPollTime) >= MinimumHeadroomPollIntervalSec)
                {
                    _lastHeadroomPollTime = unscaledTimeSeconds;
                    try
                    {
                        float rawHeadroom = _powerManager.Call<float>("getThermalHeadroom", 5);
                        if (!float.IsNaN(rawHeadroom) && !float.IsInfinity(rawHeadroom) && rawHeadroom >= 0f)
                        {
                            _cachedHeadroomNormalized = Mathf.Clamp(rawHeadroom, 0f, 1.5f);
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore OEM unsupported getThermalHeadroom
                    }

                    PollAndroidBatteryMetrics();
                }

                MobileThermalState mappedState = MapAndroidThermalStatus(_cachedAndroidThermalStatus);
                float normalized = _cachedHeadroomNormalized >= 0f
                    ? Mathf.Clamp01(_cachedHeadroomNormalized)
                    : MapAndroidStatusToNormalizedLoad(_cachedAndroidThermalStatus);

                return new NativeThermalSnapshot
                {
                    isSupported = true,
                    osThermalState = mappedState,
                    thermalHeadroomNormalized = normalized,
                    batteryTemperatureCelsius = _cachedBatteryCelsius,
                    batteryCurrentMilliamps = _cachedBatteryMilliamps,
                    providerSource = _androidSdkInt >= 30 ? "Android.ADPF.Headroom+Listener" : "Android.PowerManager.ThermalStatus"
                };
            }
#elif UNITY_IOS && !UNITY_EDITOR
            try
            {
                int iosState = YusufMobileThermal_GetIOSThermalState();
                MobileThermalState mapped = MapIosThermalState(iosState);
                return new NativeThermalSnapshot
                {
                    isSupported = true,
                    osThermalState = mapped,
                    thermalHeadroomNormalized = MapIosStateToNormalizedLoad(iosState),
                    batteryTemperatureCelsius = 0f,
                    batteryCurrentMilliamps = 0f,
                    providerSource = "iOS.NSProcessInfo.thermalState"
                };
            }
            catch (Exception)
            {
                // Fall through to AdaptivePerformance or unsupported snapshot
            }
#endif

            if (TryPollAdaptivePerformance(out NativeThermalSnapshot apSnapshot))
                return apSnapshot;

            return new NativeThermalSnapshot
            {
                isSupported = false,
                osThermalState = MobileThermalState.Nominal,
                thermalHeadroomNormalized = -1f,
                batteryTemperatureCelsius = 0f,
                batteryCurrentMilliamps = 0f,
                providerSource = "SimulatedOrFrameTimingDVFS"
            };
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private void PollAndroidBatteryMetrics()
        {
            try
            {
                if (_batteryManager != null)
                {
                    // BATTERY_PROPERTY_CURRENT_NOW = 2 (microamperes)
                    long currentMicroAmps = _batteryManager.Call<long>("getLongProperty", 2);
                    _cachedBatteryMilliamps = Math.Abs(currentMicroAmps) / 1000f;
                }

                if (_appContext != null)
                {
                    using (var filter = new AndroidJavaObject("android.content.IntentFilter", "android.intent.action.BATTERY_CHANGED"))
                    using (var batteryIntent = _appContext.Call<AndroidJavaObject>("registerReceiver", null, filter))
                    {
                        if (batteryIntent != null)
                        {
                            int tenthsCelsius = batteryIntent.Call<int>("getIntExtra", "temperature", 0);
                            if (tenthsCelsius > 0)
                                _cachedBatteryCelsius = tenthsCelsius / 10f;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Ignore battery permission/OEM differences
            }
        }

        private sealed class AndroidThermalStatusProxy : AndroidJavaProxy
        {
            private readonly Action<int> _onStatusChanged;

            public AndroidThermalStatusProxy(Action<int> callback)
                : base("android.os.PowerManager$OnThermalStatusChangedListener")
            {
                _onStatusChanged = callback;
            }

            // Invoked by Android Binder thread; int write is atomic in CLI
            public void onThermalStatusChanged(int status)
            {
                _onStatusChanged?.Invoke(status);
            }
        }
#endif

        /// <summary>
        /// Maps Android PowerManager THERMAL_STATUS_* constants (0..6) to MobileThermalState.
        /// 0 = NONE, 1 = LIGHT, 2 = MODERATE, 3 = SEVERE, 4 = CRITICAL, 5 = EMERGENCY, 6 = SHUTDOWN.
        /// </summary>
        public static MobileThermalState MapAndroidThermalStatus(int androidStatus)
        {
            if (androidStatus <= 0) return MobileThermalState.Nominal;
            if (androidStatus <= 2) return MobileThermalState.Fair;
            if (androidStatus == 3) return MobileThermalState.Serious;
            return MobileThermalState.Critical;
        }

        public static float MapAndroidStatusToNormalizedLoad(int androidStatus)
        {
            switch (androidStatus)
            {
                case 0: return 0.20f; // THERMAL_STATUS_NONE
                case 1: return 0.55f; // THERMAL_STATUS_LIGHT
                case 2: return 0.72f; // THERMAL_STATUS_MODERATE
                case 3: return 0.88f; // THERMAL_STATUS_SEVERE (throttling begins)
                case 4: return 0.96f; // THERMAL_STATUS_CRITICAL
                default: return androidStatus > 4 ? 1.0f : 0.20f;
            }
        }

        /// <summary>
        /// Maps Apple NSProcessInfoThermalState (0 = Nominal, 1 = Fair, 2 = Serious, 3 = Critical).
        /// </summary>
        public static MobileThermalState MapIosThermalState(int iosState)
        {
            switch (iosState)
            {
                case 1: return MobileThermalState.Fair;
                case 2: return MobileThermalState.Serious;
                case 3: return MobileThermalState.Critical;
                default: return MobileThermalState.Nominal;
            }
        }

        public static float MapIosStateToNormalizedLoad(int iosState)
        {
            switch (iosState)
            {
                case 1: return 0.60f;
                case 2: return 0.86f;
                case 3: return 0.98f;
                default: return 0.22f;
            }
        }

        /// <summary>
        /// Rate-limiter helper for ADPF getThermalHeadroom(forecastSeconds) to prevent Android's 1 Hz NaN penalty.
        /// Preserves last valid headroom if polled within MinimumHeadroomPollIntervalSec or if OS returns NaN.
        /// </summary>
        public static float EvaluateRateLimitedAdpfHeadroom(
            float currentTimeSec,
            ref float lastPollTimeSec,
            ref float cachedHeadroom,
            Func<float> rawHeadroomFetcher)
        {
            if (rawHeadroomFetcher == null)
                return cachedHeadroom;

            if ((currentTimeSec - lastPollTimeSec) < MinimumHeadroomPollIntervalSec && cachedHeadroom >= 0f)
                return cachedHeadroom;

            lastPollTimeSec = currentTimeSec;
            float raw = rawHeadroomFetcher();
            if (!float.IsNaN(raw) && !float.IsInfinity(raw) && raw >= 0f)
            {
                cachedHeadroom = Mathf.Clamp01(raw);
            }
            return cachedHeadroom;
        }

        public static Type ResolveAdaptivePerformanceHolderType()
        {
            // Unity 6 moved Holder into UnityEngine.AdaptivePerformanceModule; Unity 2022.3 kept it in Unity.AdaptivePerformance.
            Type holderType =
                Type.GetType("UnityEngine.AdaptivePerformance.Holder, UnityEngine.AdaptivePerformanceModule") ??
                Type.GetType("UnityEngine.AdaptivePerformance.Holder, Unity.AdaptivePerformance");
            if (holderType != null)
                return holderType;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                holderType = assemblies[i].GetType("UnityEngine.AdaptivePerformance.Holder", throwOnError: false);
                if (holderType != null)
                    return holderType;
            }
            return null;
        }

        private static bool TryPollAdaptivePerformance(out NativeThermalSnapshot snapshot)
        {
            snapshot = default;
            try
            {
                Type holderType = ResolveAdaptivePerformanceHolderType();
                if (holderType == null)
                    return false;

                var instanceProp = holderType.GetProperty("Instance");
                object apInstance = instanceProp?.GetValue(null);
                if (apInstance == null)
                    return false;

                var thermalStatusProp = apInstance.GetType().GetProperty("ThermalStatus");
                object thermalStatus = thermalStatusProp?.GetValue(apInstance);
                if (thermalStatus == null)
                    return false;

                var metricsProp = thermalStatus.GetType().GetProperty("ThermalMetrics");
                object metrics = metricsProp?.GetValue(thermalStatus);
                if (metrics == null)
                    return false;

                float tempLevel = 0f;
                int warningLevel = 0;
                var tempLevelProp = metrics.GetType().GetProperty("TemperatureLevel");
                if (tempLevelProp != null && tempLevelProp.GetValue(metrics) is float tl)
                    tempLevel = Mathf.Clamp01(tl);

                var warnProp = metrics.GetType().GetProperty("WarningLevel");
                if (warnProp != null)
                    warningLevel = Convert.ToInt32(warnProp.GetValue(metrics));

                MobileThermalState mapped = warningLevel >= 2
                    ? MobileThermalState.Critical
                    : (warningLevel == 1 ? MobileThermalState.Serious : (tempLevel >= 0.55f ? MobileThermalState.Fair : MobileThermalState.Nominal));

                snapshot = new NativeThermalSnapshot
                {
                    isSupported = true,
                    osThermalState = mapped,
                    thermalHeadroomNormalized = tempLevel,
                    providerSource = "Unity.AdaptivePerformance"
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (_powerManager != null && _statusListenerProxy != null && _androidSdkInt >= 29)
                {
                    _powerManager.Call("removeThermalStatusListener", _statusListenerProxy);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                _powerManager?.Dispose();
                _batteryManager?.Dispose();
                _appContext?.Dispose();
                _powerManager = null;
                _batteryManager = null;
                _appContext = null;
            }
#endif
        }
    }
}
