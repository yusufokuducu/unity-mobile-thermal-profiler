using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.UIElements;

namespace YusufOkuducu.MobileThermalProfiler.Editor
{
    /// <summary>
    /// Zero-GC Painter2D sparkline chart rendering frame-time (ms) and thermal headroom curves
    /// against the target frame budget threshold.
    /// </summary>
    public sealed class ThermalSparklineGraphElement : VisualElement
    {
        private readonly List<float> _frameTimesMs = new List<float>(128);
        private readonly List<float> _thermalLoads = new List<float>(128);
        private float _budgetMs = 16.67f;

        public IReadOnlyList<float> FrameTimesMs => _frameTimesMs;

        public ThermalSparklineGraphElement()
        {
            name = "thermal-sparkline-graph";
            AddToClassList("sparkline-chart");
            generateVisualContent += OnGenerateVisualContent;
        }

        public void SetSeries(IReadOnlyList<float> frameTimesMs, IReadOnlyList<float> thermalLoads, float budgetMs = 16.67f)
        {
            _frameTimesMs.Clear();
            _thermalLoads.Clear();
            _budgetMs = Mathf.Max(4f, budgetMs);

            if (frameTimesMs != null)
            {
                for (int i = 0; i < frameTimesMs.Count; i++)
                    _frameTimesMs.Add(Mathf.Max(0f, frameTimesMs[i]));
            }

            if (thermalLoads != null)
            {
                for (int i = 0; i < thermalLoads.Count; i++)
                    _thermalLoads.Add(Mathf.Clamp01(thermalLoads[i]));
            }

            MarkDirtyRepaint();
        }

        private void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 2f || h < 2f)
                return;

            Painter2D p = ctx.painter2D;
            float maxScaleMs = Mathf.Max(_budgetMs * 2.2f, 36f);

            // Budget reference line
            float budgetY = h - Mathf.Clamp01(_budgetMs / maxScaleMs) * (h - 6f) - 3f;
            p.lineWidth = 1f;
            p.strokeColor = new Color(0.92f, 0.62f, 0.16f, 0.55f);
            p.BeginPath();
            p.MoveTo(new Vector2(0f, budgetY));
            p.LineTo(new Vector2(w, budgetY));
            p.Stroke();

            if (_frameTimesMs.Count >= 2)
            {
                p.lineWidth = 1.6f;
                p.strokeColor = new Color(0.28f, 0.72f, 0.96f, 0.95f);
                p.BeginPath();
                int n = _frameTimesMs.Count;
                for (int i = 0; i < n; i++)
                {
                    float x = (w * i) / (n - 1);
                    float y = h - Mathf.Clamp01(_frameTimesMs[i] / maxScaleMs) * (h - 6f) - 3f;
                    if (i == 0) p.MoveTo(new Vector2(x, y));
                    else p.LineTo(new Vector2(x, y));
                }
                p.Stroke();
            }

            if (_thermalLoads.Count >= 2)
            {
                p.lineWidth = 1.4f;
                p.strokeColor = new Color(0.94f, 0.34f, 0.34f, 0.9f);
                p.BeginPath();
                int n = _thermalLoads.Count;
                for (int i = 0; i < n; i++)
                {
                    float x = (w * i) / (n - 1);
                    float y = h - _thermalLoads[i] * (h - 6f) - 3f;
                    if (i == 0) p.MoveTo(new Vector2(x, y));
                    else p.LineTo(new Vector2(x, y));
                }
                p.Stroke();
            }
        }
    }

    public sealed class ThermalBandwidthProfilerWindow : EditorWindow
    {
        private TbdrAuditReport _lastAuditReport;
        private UrpPipelineBandwidthEstimate _pipelineEstimate;
        private readonly List<RenderTextureBandwidthFinding> _filteredCache = new List<RenderTextureBandwidthFinding>();
        private Vector2 _scrollPos;
        private float _simulatedTargetFps = 60f;
        private string _searchFilter = string.Empty;

        private int _simWidth = 2400;
        private int _simHeight = 1080;
        private int _simMsaa = 4;
        private GraphicsFormat _simColorFormat = GraphicsFormat.B10G11R11_UFloatPack32;
        private bool _simDepthTex = false;
        private bool _simOpaqueTex = false;
        private bool _simBloom = true;
        private int _simShadowRes = 2048;
        private MobileSoCTier _simSocTier = MobileSoCTier.MidRangeMainstream;

        private VisualElement _heatmapContainer;
        private VisualElement _pipelineContainer;
        private ThermalSparklineGraphElement _sparklineGraph;
        private MultiColumnListView _rtTableView;
        private Label _mcpStatusLabel;

        public TbdrAuditReport LastAuditReport => _lastAuditReport;
        public UrpPipelineBandwidthEstimate CurrentPipelineEstimate => _pipelineEstimate;
        public string SearchFilter => _searchFilter;
        public MultiColumnListView VirtualizedTableView => _rtTableView;
        public ThermalSparklineGraphElement SparklineGraph => _sparklineGraph;

        [MenuItem("Window/Analysis/Mobile Thermal & TBDR Bandwidth Profiler")]
        public static void ShowWindow()
        {
            var win = GetWindow<ThermalBandwidthProfilerWindow>("Mobile TBDR & Thermal");
            win.minSize = new Vector2(760f, 560f);
            win.Show();
        }

        private void OnEnable()
        {
            RunTbdrAudit();
            SyncFromActiveUrpOrRecalculate();
        }

        public void CreateGUI()
        {
            if (_lastAuditReport == null)
                RunTbdrAudit();
            if (_pipelineEstimate.passBreakdown == null)
                SyncFromActiveUrpOrRecalculate();

            VisualElement root = rootVisualElement;
            if (root == null)
                return;

            root.Clear();
            ApplyThemeStyleSheet(root);
            root.AddToClassList("profiler-root");
            root.AddToClassList(EditorGUIUtility.isProSkin ? "theme-dark" : "theme-light");

            var titleLabel = new Label("Mobile Thermal, ADPF Frame-Pacing & TBDR Bandwidth Auditor (v2.0)")
            {
                name = "header-title"
            };
            titleLabel.AddToClassList("header-title");
            root.Add(titleLabel);

            var infoBox = new HelpBox(
                "Audits project RenderTextures (with Memoryless & Editor-buffer filtering), live UniversalRenderPipelineAsset settings, Android ADPF / iOS ThermalState telemetry, and ASTC mobile texture compression.",
                HelpBoxMessageType.Info);
            root.Add(infoBox);

            // Primary Action Toolbar
            var toolbarRow = new VisualElement { name = "action-toolbar" };
            toolbarRow.AddToClassList("toolbar-row");

            var auditBtn = new Button(() =>
            {
                RunTbdrAudit();
                SyncFromActiveUrpOrRecalculate();
                RefreshUiToolkitView();
            })
            {
                name = "btn-audit-rt",
                text = "Audit RTs & Live URP"
            };
            auditBtn.AddToClassList("toolbar-btn");

            var autoTuneBtn = new Button(() =>
            {
                MobileThermalProfilerMcpBridge.AutoFixActiveProjectRenderTextures();
                RunTbdrAudit();
                MobileUrpAndAstcAuditor.AutoTuneActiveUrpAsset(_simSocTier, null, _simWidth, _simHeight);
                ApplyPipelineAutoTune();
                RefreshUiToolkitView();
            })
            {
                name = "btn-autotune-urp",
                text = "Auto-Tune URP & RTs"
            };
            autoTuneBtn.AddToClassList("toolbar-btn");

            var mcpBtn = new Button(() =>
            {
                MobileThermalMcpLiveServer.ToggleSharedServerMenu();
                UpdateMcpStatusBadge();
            })
            {
                name = "btn-toggle-mcp",
                text = "Toggle Live MCP Server"
            };
            mcpBtn.AddToClassList("toolbar-btn");

            var hudBtn = new Button(AddHudToScene)
            {
                name = "btn-add-hud",
                text = "Add Runtime HUD"
            };
            hudBtn.AddToClassList("toolbar-btn");

            var exportBtn = new Button(ExportLiveReports)
            {
                name = "btn-export",
                text = "Export CSV / MD / JSON"
            };
            exportBtn.AddToClassList("toolbar-btn-last");

            toolbarRow.Add(auditBtn);
            toolbarRow.Add(autoTuneBtn);
            toolbarRow.Add(mcpBtn);
            toolbarRow.Add(hudBtn);
            toolbarRow.Add(exportBtn);
            root.Add(toolbarRow);

            _mcpStatusLabel = new Label { name = "mcp-status-label" };
            _mcpStatusLabel.AddToClassList("meta-label");
            root.Add(_mcpStatusLabel);
            UpdateMcpStatusBadge();

            var searchField = new TextField("Filter RenderTextures / Formats / Recommendations")
            {
                name = "search-field",
                value = _searchFilter
            };
            searchField.RegisterValueChangedCallback(evt =>
            {
                _searchFilter = evt.newValue ?? string.Empty;
                RefreshUiToolkitView();
            });
            root.Add(searchField);

            _sparklineGraph = new ThermalSparklineGraphElement();
            root.Add(_sparklineGraph);

            _heatmapContainer = new VisualElement { name = "heatmap-container" };
            root.Add(_heatmapContainer);

            _pipelineContainer = new VisualElement { name = "pipeline-container" };
            root.Add(_pipelineContainer);

            _rtTableView = BuildVirtualizedFindingsTable();
            root.Add(_rtTableView);

            RefreshUiToolkitView();
        }

        private MultiColumnListView BuildVirtualizedFindingsTable()
        {
            var table = new MultiColumnListView
            {
                name = "rt-findings-table",
                fixedItemHeight = 26f,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly
            };
            table.AddToClassList("virtualized-table");

            AddTableColumn(table, "name", "RenderTexture", 180f, true,
                i => _filteredCache[i].textureName);
            AddTableColumn(table, "res", "Resolution", 95f, false,
                i => $"{_filteredCache[i].width}x{_filteredCache[i].height}");
            AddTableColumn(table, "msaa", "MSAA", 56f, false,
                i => $"{_filteredCache[i].antiAliasing}x");
            AddTableColumn(table, "format", "Format / Memoryless", 170f, false,
                i => $"{_filteredCache[i].colorFormat} [{_filteredCache[i].memorylessMode}]");
            AddTableColumn(table, "traffic", "MB/f | mW @60", 130f, false,
                i => $"{_filteredCache[i].estimatedTileStoreMegabytesPerFrame:F2} MB ({_filteredCache[i].estimatedDramPowerMilliwattsAt60Fps:F0} mW)");
            AddTableColumn(table, "rec", "TBDR Recommendation", 260f, true,
                i => _filteredCache[i].recommendation);

            table.itemsSource = _filteredCache;
            return table;
        }

        private static void AddTableColumn(
            MultiColumnListView table,
            string colName,
            string title,
            float width,
            bool stretchable,
            Func<int, string> textSelector)
        {
            var col = new Column
            {
                name = colName,
                title = title,
                width = width,
                minWidth = 50f,
                stretchable = stretchable,
                makeCell = () =>
                {
                    var lbl = new Label();
                    lbl.AddToClassList("cell-label");
                    return lbl;
                },
                bindCell = (el, index) =>
                {
                    if (el is Label lbl && index >= 0 && table.itemsSource != null && index < table.itemsSource.Count)
                        lbl.text = textSelector(index) ?? string.Empty;
                }
            };
            table.columns.Add(col);
        }

        private void UpdateMcpStatusBadge()
        {
            if (_mcpStatusLabel == null) return;
            MobileThermalMcpLiveServer srv = MobileThermalMcpLiveServer.Shared;
            _mcpStatusLabel.text = srv.IsRunning
                ? $"Live Loopback MCP Server: ONLINE at {srv.EndpointUrl} (Origin/Bearer Protected)"
                : "Live Loopback MCP Server: Stopped (Click 'Toggle Live MCP Server' or use Unity 6 `unity mcp` CLI)";
        }

        private static void ApplyThemeStyleSheet(VisualElement root)
        {
            string[] guids = AssetDatabase.FindAssets("ThermalProfilerTheme t:StyleSheet");
            if (guids != null && guids.Length > 0)
            {
                var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath(guids[0]));
                if (sheet != null)
                    root.styleSheets.Add(sheet);
            }
        }

        public void SetCustomAuditReport(TbdrAuditReport report, UrpPipelineBandwidthEstimate? customPipeline = null)
        {
            _lastAuditReport = report ?? new TbdrAuditReport();
            if (customPipeline.HasValue)
                _pipelineEstimate = customPipeline.Value;
            RefreshUiToolkitView();
        }

        public void SetSearchFilter(string query)
        {
            _searchFilter = query ?? string.Empty;
            RefreshUiToolkitView();
        }

        public void ConfigurePipelineSimulator(
            int width,
            int height,
            int msaa,
            GraphicsFormat colorFormat,
            bool depthTex,
            bool opaqueTex,
            bool bloom,
            int shadowRes,
            MobileSoCTier tier)
        {
            _simWidth = width;
            _simHeight = height;
            _simMsaa = msaa;
            _simColorFormat = colorFormat;
            _simDepthTex = depthTex;
            _simOpaqueTex = opaqueTex;
            _simBloom = bloom;
            _simShadowRes = shadowRes;
            _simSocTier = tier;
            RecalculatePipelineSimulation();
            RefreshUiToolkitView();
        }

        public UrpPipelineAutoTuneReport ApplyPipelineAutoTune()
        {
            UrpPipelineAutoTuneReport report = MobileThermalProfilerMcpBridge.AutoTuneUrpPipelineForSoCTier(
                _simWidth, _simHeight, _simMsaa, _simColorFormat,
                _simDepthTex, _simOpaqueTex, _simBloom, _simShadowRes, _simSocTier);

            _simColorFormat = report.tunedColorFormat;
            _simDepthTex = report.tunedDepthTextureEnabled;
            _simOpaqueTex = report.tunedOpaqueTextureEnabled;
            _simBloom = report.tunedBloomEnabled;
            _simShadowRes = report.tunedShadowResolution;
            _pipelineEstimate = report.afterEstimate;
            return report;
        }

        public List<RenderTextureBandwidthFinding> GetFilteredFindings()
        {
            var list = new List<RenderTextureBandwidthFinding>();
            if (_lastAuditReport == null || _lastAuditReport.findings == null)
                return list;

            string q = (_searchFilter ?? string.Empty).Trim();
            for (int i = 0; i < _lastAuditReport.findings.Count; i++)
            {
                RenderTextureBandwidthFinding f = _lastAuditReport.findings[i];
                if (!string.IsNullOrEmpty(q))
                {
                    bool match =
                        (!string.IsNullOrEmpty(f.textureName) && f.textureName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(f.recommendation) && f.recommendation.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        f.colorFormat.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match)
                        continue;
                }
                list.Add(f);
            }
            return list;
        }

        public void RefreshUiToolkitView()
        {
            if (_heatmapContainer == null || _pipelineContainer == null)
                return;

            _heatmapContainer.Clear();
            _pipelineContainer.Clear();

            ThermalBandwidthHeatmapSummary heatmap = MobileThermalProfilerMcpBridge.ComputeBandwidthHeatmap(
                _lastAuditReport, _pipelineEstimate, _simSocTier);

            _heatmapContainer.Add(BuildBandwidthHeatmapCard(heatmap));
            _pipelineContainer.Add(BuildPipelineSimulationCard(_pipelineEstimate, _simSocTier));

            _filteredCache.Clear();
            _filteredCache.AddRange(GetFilteredFindings());
            if (_rtTableView != null)
            {
                _rtTableView.itemsSource = _filteredCache;
                _rtTableView.Rebuild();
            }

            RefreshSparklineFromSceneHudOrSynthetic();
        }

        private void RefreshSparklineFromSceneHudOrSynthetic()
        {
            if (_sparklineGraph == null) return;

            var activeHud = FindAnyObjectByType<MobileThermalHudOverlay>();
            if (activeHud != null && activeHud.Telemetry != null && activeHud.Telemetry.Count > 1)
            {
                int n = Math.Min(120, activeHud.Telemetry.Count);
                int start = activeHud.Telemetry.Count - n;
                var frames = new List<float>(n);
                var thermals = new List<float>(n);
                for (int i = 0; i < n; i++)
                {
                    FrameTelemetrySample s = activeHud.Telemetry.GetSampleChronological(start + i);
                    frames.Add(s.unscaledDeltaTimeMs);
                    thermals.Add(s.thermalHeadroomNormalized);
                }
                _sparklineGraph.SetSeries(frames, thermals, 1000f / Mathf.Max(30f, _simulatedTargetFps));
            }
            else
            {
                // Show projected bandwidth utilization baseline on sparkline when outside PlayMode
                float budgetGbps = TbdrBandwidthAuditor.GetSustainedBandwidthBudgetGbps(_simSocTier);
                float ratio = budgetGbps > 0.01f ? Mathf.Clamp01(_pipelineEstimate.bandwidthGbpsAt60Fps / (budgetGbps * 1.25f)) : 0.3f;
                float estFrameMs = 10f + ratio * 12f;
                _sparklineGraph.SetSeries(
                    new[] { estFrameMs, estFrameMs * 1.02f, estFrameMs * 0.99f, estFrameMs * 1.03f, estFrameMs },
                    new[] { ratio, ratio, ratio, ratio, ratio },
                    16.67f);
            }
        }

        public static VisualElement BuildBandwidthHeatmapCard(ThermalBandwidthHeatmapSummary h)
        {
            var card = new VisualElement { name = "bandwidth-heatmap-card" };
            card.AddToClassList("summary-card");
            card.AddToClassList(h.budgetUtilizationRatio > 1.0f ? "border-crit" : (h.budgetUtilizationRatio > 0.8f ? "border-warn" : "border-good"));

            var title = new Label(
                $"LPDDR Bandwidth & Thermal Envelope Heatmap [{h.socTier}] — Budget: {h.tierSustainedBudgetGbps:F1} GB/s")
            {
                name = "heatmap-title"
            };
            card.Add(title);

            var utilBar = new ProgressBar
            {
                name = "thermal-budget-gauge",
                lowValue = 0f,
                highValue = 100f,
                value = Mathf.Clamp01(h.budgetUtilizationRatio / 1.5f) * 100f,
                title = $"Pipeline Traffic: {h.pipelineBandwidthGbpsAt60Fps:F2} GB/s ({(h.budgetUtilizationRatio * 100f):F0}% of {h.tierSustainedBudgetGbps:F1} GB/s budget | ~{h.pipelinePowerMilliwattsAt60Fps:F0} mW DRAM Power)"
            };
            card.Add(utilBar);

            var summaryRow = new Label(
                $"Allocated RTs: {h.totalRenderTexturesAudited} ({h.renderTextureBandwidthGbpsAt60Fps:F2} GB/s) | " +
                $"Unresolved MSAA Hazards: {h.unresolvedMsaaCount} | Persistent Depth Stores: {h.persistentDepthStoreCount} | 64-Bit HDR Buffers: {h.heavy64BitHdrCount}");
            summaryRow.AddToClassList("meta-label");
            card.Add(summaryRow);

            return card;
        }

        private static VisualElement BuildPipelineSimulationCard(UrpPipelineBandwidthEstimate est, MobileSoCTier tier)
        {
            var card = new VisualElement { name = "urp-pipeline-card" };
            card.AddToClassList("summary-card");
            card.AddToClassList(est.exceedsTierThermalEnvelope ? "border-warn" : "border-good");

            var header = new Label(
                $"URP Camera Pipeline Breakdown ({est.width}x{est.height}, MSAA {est.msaaSamples}x): " +
                $"{est.totalMegabytesPerFrame:F2} MB/frame | {est.bandwidthGbpsAt60Fps:F2} GB/s @ 60 FPS | {est.bandwidthGbpsAt120Fps:F2} GB/s @ 120 FPS");
            card.Add(header);

            if (est.passBreakdown != null)
            {
                for (int i = 0; i < est.passBreakdown.Count; i++)
                {
                    var passLabel = new Label("• " + est.passBreakdown[i]);
                    passLabel.AddToClassList("meta-label");
                    card.Add(passLabel);
                }
            }

            if (est.exceedsTierThermalEnvelope)
            {
                var warn = new HelpBox(
                    $"THERMAL ENVELOPE EXCEEDED: {est.bandwidthGbpsAt60Fps:F2} GB/s exceeds the sustained budget ({TbdrBandwidthAuditor.GetSustainedBandwidthBudgetGbps(tier):F1} GB/s) for {tier}. Click 'Auto-Tune URP & RTs' to remediate.",
                    HelpBoxMessageType.Warning);
                card.Add(warn);
            }

            return card;
        }

        public static Color GetThermalBudgetColor(float utilizationRatio)
        {
            if (utilizationRatio > 1.0f)
                return new Color(0.88f, 0.24f, 0.24f, 1f);
            if (utilizationRatio > 0.8f)
                return new Color(0.92f, 0.62f, 0.16f, 1f);
            return new Color(0.24f, 0.76f, 0.42f, 1f);
        }

        private void OnGUI()
        {
            if (rootVisualElement != null && rootVisualElement.childCount > 0)
                return;

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Mobile Thermal, Frame-Pacing & TBDR Bandwidth Auditor", EditorStyles.boldLabel);
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);
            foreach (var f in GetFilteredFindings())
            {
                EditorGUILayout.LabelField($"{f.textureName} ({f.width}x{f.height}) — {f.recommendation}");
            }
            EditorGUILayout.EndScrollView();
        }

        private void RunTbdrAudit()
        {
            _lastAuditReport = TbdrBandwidthAuditor.AuditActiveRenderTextures();
        }

        private void SyncFromActiveUrpOrRecalculate()
        {
            LiveUrpAssetAuditResult live = MobileUrpAndAstcAuditor.AuditActiveUrpAsset(null, _simWidth, _simHeight, _simSocTier);
            if (live.hasActiveUrpAsset)
            {
                _simMsaa = live.msaaSampleCount;
                _simColorFormat = !live.supportsHdr
                    ? GraphicsFormat.R8G8B8A8_SRGB
                    : (live.is64BitHdrColorBuffer ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.B10G11R11_UFloatPack32);
                _simDepthTex = live.supportsCameraDepthTexture;
                _simOpaqueTex = live.supportsCameraOpaqueTexture;
                _simShadowRes = live.mainLightShadowmapResolution;
                _pipelineEstimate = live.estimatedBandwidth;
                return;
            }
            RecalculatePipelineSimulation();
        }

        private void RecalculatePipelineSimulation()
        {
            _pipelineEstimate = TbdrBandwidthAuditor.EstimateUrpCameraPipelineBandwidth(
                _simWidth,
                _simHeight,
                _simMsaa,
                _simColorFormat,
                _simDepthTex,
                _simOpaqueTex,
                _simBloom,
                _simShadowRes,
                _simSocTier);
        }

        private static void AddHudToScene()
        {
            var existing = FindAnyObjectByType<MobileThermalHudOverlay>();
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                return;
            }

            var go = new GameObject("MobileThermalProfilerHUD");
            Undo.RegisterCreatedObjectUndo(go, "Create MobileThermalProfilerHUD");
            go.AddComponent<MobileThermalHudOverlay>();
            Selection.activeGameObject = go;
        }

        private void ExportLiveReports()
        {
            string path = EditorUtility.SaveFilePanel("Export Mobile Thermal & TBDR Report", "", "mobile_thermal_report.md", "md");
            if (string.IsNullOrEmpty(path))
                return;

            if (_lastAuditReport == null)
                RunTbdrAudit();

            var activeHud = FindAnyObjectByType<MobileThermalHudOverlay>();
            TelemetrySummary? liveSum = (activeHud != null && activeHud.Telemetry != null && activeHud.Telemetry.Count > 0)
                ? activeHud.Telemetry.ComputeSummary(_simulatedTargetFps)
                : (TelemetrySummary?)null;

            File.WriteAllText(path, TbdrBandwidthAuditor.ExportTbdrAuditToMarkdown(_lastAuditReport, _pipelineEstimate), Encoding.UTF8);

            string jsonPath = Path.ChangeExtension(path, ".json");
            File.WriteAllText(jsonPath, MobileThermalProfilerMcpBridge.ExportMcpReportToJson(_lastAuditReport, _pipelineEstimate, _simSocTier, liveSum), Encoding.UTF8);

            if (activeHud != null && activeHud.Telemetry != null && activeHud.Telemetry.Count > 0)
            {
                string csvPath = Path.ChangeExtension(path, ".csv");
                activeHud.Telemetry.SaveCsvToFile(csvPath);
            }

            EditorUtility.RevealInFinder(path);
        }
    }
}
