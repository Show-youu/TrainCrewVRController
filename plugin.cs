using System;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace TrainCrewVRProbe
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BasePlugin
    {
        public const string PluginGuid = "com.traincrew.vrcontroller";
        public const string PluginName = "TrainCrewVRController";
        public const string PluginVersion = "1.0.7";

        internal static ManualLogSource LogSource;

        // BepInEx 設定項目（デフォルト値は v0.9.18 確定値）
        internal static ConfigEntry<float> CfgMoveSpeed;
        internal static ConfigEntry<float> CfgTurnSpeedDeg;
        internal static ConfigEntry<float> CfgVerticalSpeed;
        internal static ConfigEntry<float> CfgStickDeadzone;

        internal static ConfigEntry<float> CfgHandleGrabRadius;
        internal static ConfigEntry<float> CfgOneHandleStepMeters;
        internal static ConfigEntry<float> CfgTwoHandlePowerArcStepMeters;
        internal static ConfigEntry<float> CfgTwoHandlePowerWristDegPerNotch;
        internal static ConfigEntry<float> CfgTwoHandleBrakeArcStepMeters;
        internal static ConfigEntry<float> CfgTwoHandleBrakeWristDegPerNotch;
        internal static ConfigEntry<float> CfgPowerOffDetentFactor;
        internal static ConfigEntry<bool> CfgInvertOneHandleDirection;

        internal static ConfigEntry<float> CfgHudDistanceMeters;
        internal static ConfigEntry<float> CfgHudWidthMeters;
        internal static ConfigEntry<bool> CfgEnableDebugLogs;

        public override void Load()
        {
            LogSource = Log;

            CfgMoveSpeed = Config.Bind("Locomotion", "MoveSpeed", 1.15f, "左スティック水平移動速度 (m/s)");
            CfgTurnSpeedDeg = Config.Bind("Locomotion", "TurnSpeedDeg", 95f, "右スティック左右の旋回速度 (deg/s)");
            CfgVerticalSpeed = Config.Bind("Locomotion", "VerticalSpeed", 0.85f, "右スティック上下の高さ調整速度 (m/s)");
            CfgStickDeadzone = Config.Bind("Locomotion", "StickDeadzone", 0.18f, "スティック入力のデッドゾーン (0.0〜0.5)");

            CfgHandleGrabRadius = Config.Bind("Handles", "HandleGrabRadius", 0.16f, "ハンドルを掴める判定半径 (m)");
            CfgOneHandleStepMeters = Config.Bind("Handles", "OneHandleStepMeters", 0.032f, "ワンハンドル：1ノッチあたりの前後移動量 (m)");
            CfgTwoHandlePowerArcStepMeters = Config.Bind("Handles", "TwoHandlePowerArcStepMeters", 0.042f, "ツーハンドル力行：1ノッチあたりの弧移動量 (m)");
            CfgTwoHandlePowerWristDegPerNotch = Config.Bind("Handles", "TwoHandlePowerWristDegPerNotch", 26.0f, "ツーハンドル力行：1ノッチあたりの手首ひねり角 (deg)");
            CfgTwoHandleBrakeArcStepMeters = Config.Bind("Handles", "TwoHandleBrakeArcStepMeters", 0.036f, "ツーハンドルブレーキ：1ノッチあたりの弧移動量 (m)");
            CfgTwoHandleBrakeWristDegPerNotch = Config.Bind("Handles", "TwoHandleBrakeWristDegPerNotch", 24.0f, "ツーハンドルブレーキ：1ノッチあたりの手首ひねり角 (deg)");
            CfgPowerOffDetentFactor = Config.Bind("Handles", "PowerOffDetentFactor", 2.5f, "ツーハンドル切(P=0)から抑速/電制(-1)へ入るストッパー倍率");
            CfgInvertOneHandleDirection = Config.Bind("Handles", "InvertOneHandleDirection", false, "ワンハンドルの前後操作方向を反転する");

            CfgHudDistanceMeters = Config.Bind("Hud", "HudDistanceMeters", 0.45f, "両手グリップVR HUDの表示距離 (m)");
            CfgHudWidthMeters = Config.Bind("Hud", "HudWidthMeters", 0.38f, "両手グリップVR HUDの横幅 (m)");
            CfgEnableDebugLogs = Config.Bind("Debug", "EnableDebugLogs", false, "詳細なデバッグログ（カメラ・スイッチ・掴み状態）を出力する");

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded.");

            ClassInjector.RegisterTypeInIl2Cpp<VRControllerBehaviour>();

            var go = new GameObject("TrainCrewVRController_Host");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<VRControllerBehaviour>();
        }
    }

    public class VRControllerBehaviour : MonoBehaviour
    {
        public VRControllerBehaviour(IntPtr ptr) : base(ptr) { }

        // ============================================================
        // 調整パラメータ（BepInEx/config/com.traincrew.vrcontroller.cfg から読み込み）
        // ============================================================
        private static float MoveSpeed => Plugin.CfgMoveSpeed != null ? Plugin.CfgMoveSpeed.Value : 1.15f;
        private static float TurnSpeedDeg => Plugin.CfgTurnSpeedDeg != null ? Plugin.CfgTurnSpeedDeg.Value : 95f;
        private static float VerticalSpeed => Plugin.CfgVerticalSpeed != null ? Plugin.CfgVerticalSpeed.Value : 0.85f;
        private static float StickDeadzone => Plugin.CfgStickDeadzone != null ? Plugin.CfgStickDeadzone.Value : 0.18f;

        private static float HandleGrabRadius => Plugin.CfgHandleGrabRadius != null ? Plugin.CfgHandleGrabRadius.Value : 0.16f;
        private static float OneHandleStepMeters => Plugin.CfgOneHandleStepMeters != null ? Plugin.CfgOneHandleStepMeters.Value : 0.032f;

        // ツーハンドル感度
        private static float TwoHandlePowerArcStepMeters => Plugin.CfgTwoHandlePowerArcStepMeters != null ? Plugin.CfgTwoHandlePowerArcStepMeters.Value : 0.042f;
        private static float TwoHandlePowerWristDegPerNotch => Plugin.CfgTwoHandlePowerWristDegPerNotch != null ? Plugin.CfgTwoHandlePowerWristDegPerNotch.Value : 26.0f;
        private static float TwoHandleBrakeArcStepMeters => Plugin.CfgTwoHandleBrakeArcStepMeters != null ? Plugin.CfgTwoHandleBrakeArcStepMeters.Value : 0.036f;
        private static float TwoHandleBrakeWristDegPerNotch => Plugin.CfgTwoHandleBrakeWristDegPerNotch != null ? Plugin.CfgTwoHandleBrakeWristDegPerNotch.Value : 24.0f;

        // 切(P=0)から抑速(-1)へ入るためのストッパー倍率
        private static float PowerOffDetentFactor => Plugin.CfgPowerOffDetentFactor != null ? Plugin.CfgPowerOffDetentFactor.Value : 2.5f;
        private static bool InvertOneHandleDirection => Plugin.CfgInvertOneHandleDirection != null && Plugin.CfgInvertOneHandleDirection.Value;

        // 回し終え・リリース時の1段ズレ防止
        private const float IdleDecayDelaySec = 0.05f;
        private const float IdleDecayRate = 14.0f;
        private const float MicroJitterDeadzone = 0.025f;
        private const float GripStepActiveThreshold = 0.82f;
        private const float GripHoldThreshold = 0.45f;

        private const float TouchRadius = 0.045f;
        private const float GuideBeamLength = 0.40f;
        private const float HitBeamMaxDist = 1.20f;
        private const float DoorSwitchAssistRadius = 0.032f;

        private const float LeftXLongPressSec = 0.60f;

        private static float HudDistanceMeters => Plugin.CfgHudDistanceMeters != null ? Plugin.CfgHudDistanceMeters.Value : 0.45f;
        private static float HudWidthMeters => Plugin.CfgHudWidthMeters != null ? Plugin.CfgHudWidthMeters.Value : 0.38f;
        private static bool DebugLogs => Plugin.CfgEnableDebugLogs != null && Plugin.CfgEnableDebugLogs.Value;

        // ============================================================
        // 内部状態
        // ============================================================
        private bool _openXrChecked;
        private bool _switchApiDumped;
        private string _lastSceneName = "";
        private string _lastCamSig = "";
        private float _nextSceneScanTime;
        private int _handLayer = 16;

        private DrivingTrain _drivingTrain;
        private Transform _cabRefTransform;
        private Transform _lastKnownMasconTr;
        private bool _isConductorMode;
        private MethodInfo _trainSwitchOnClickMethod;

        // ハンドル検出
        private bool _isTwoHandle;
        private Transform _oneHandleTr;
        private Transform _twoHandlePowerPivot;
        private Transform _twoHandlePowerGrip;
        private Transform _twoHandleBrakePivot;

        // 掴み状態 (0=なし, 1=ワンハンドル, 2=ツーハン力行, 3=ツーハンブレーキ)
        private int _leftGrabMode;
        private int _rightGrabMode;
        private Vector3 _leftPrevHandLocalPos;
        private Vector3 _rightPrevHandLocalPos;
        private Quaternion _leftPrevHandLocalRot;
        private Quaternion _rightPrevHandLocalRot;
        private float _leftGrabAccum;
        private float _rightGrabAccum;
        private float _leftLastMoveTime;
        private float _rightLastMoveTime;

        // 最新トラッキングキャッシュ（LateUpdate 同期用）
        private bool _hasHmdPose;
        private Vector3 _hmdLocalPos;
        private Quaternion _hmdLocalRot;
        private bool _hasLeftPose;
        private Vector3 _leftLocalPos;
        private Quaternion _leftLocalRot;
        private bool _hasRightPose;
        private Vector3 _rightLocalPos;
        private Quaternion _rightLocalRot;

        // 移動・視点オフセット
        private Transform _cameraOffsetTr;

        // 入力キャッシュ（エッジ検出用）
        private bool _prevLeftTrigger;
        private bool _prevRightTrigger;
        private bool _prevRightA;
        private bool _prevRightB;
        private bool _prevLeftStickClick;
        private bool _prevRightStickClick;
        private bool _prevLeftX;
        private float _leftXDownTime;
        private bool _leftXLongTriggered;
        private bool _buzzerHeld;

        // 3Dハンドビジュアル
        private class HandVisual
        {
            public GameObject Root;
            public Transform IndexPivot;
            public Transform GripFingersPivot;
            public Transform BeamOrigin;
            public LineRenderer BeamLine;
            public GameObject AimDot;
            public Transform TipMarker;
        }

        private HandVisual _leftHandVis;
        private HandVisual _rightHandVis;
        private bool _templateCaptured;
        private Material _gloveMat;
        private Material _cuffMat;
        private Material _beamIdleMat;
        private Material _beamHitMat;
        private Material _dotMat;

        // VR HUD 状態
        private bool _hudActive;
        private Canvas _hudCanvas;
        private RenderMode _hudOrigRenderMode;
        private Transform _hudOrigParent;
        private Vector3 _hudOrigLocalPos;
        private Quaternion _hudOrigLocalRot;
        private Vector3 _hudOrigLocalScale;
        private CanvasScaler _hudScaler;
        private bool _hudOrigScalerEnabled;
        private Camera _hudCamera;
        private int _hudOrigCullingMask;

        private readonly Il2CppSystem.Collections.Generic.List<XRNodeState> _nodeStates =
            new Il2CppSystem.Collections.Generic.List<XRNodeState>();

        private void Start()
        {
            TryEnableOculusTouchProfile();
            _trainSwitchOnClickMethod = typeof(TrainSwitch).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            DumpTrainSwitchApiOnce();
        }

        private void OnDestroy()
        {
            RestoreHudIfActive();
            DestroyHands();
        }

        private void DumpTrainSwitchApiOnce()
        {
            if (_switchApiDumped || !DebugLogs) return;
            _switchApiDumped = true;
            try
            {
                var t = typeof(TrainSwitch);
                var sbM = new StringBuilder();
                var methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                for (int i = 0; i < methods.Length; i++)
                {
                    var m = methods[i];
                    if (m.IsSpecialName) continue;
                    var ps = m.GetParameters();
                    sbM.Append(m.Name).Append("(");
                    for (int p = 0; p < ps.Length; p++)
                    {
                        if (p > 0) sbM.Append(",");
                        sbM.Append(ps[p].ParameterType.Name);
                    }
                    sbM.Append("), ");
                }

                var sbP = new StringBuilder();
                var props = t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                for (int i = 0; i < props.Length; i++)
                {
                    sbP.Append(props[i].PropertyType.Name).Append(" ").Append(props[i].Name).Append(", ");
                }

                Plugin.LogSource.LogInfo($"[TrainSwitchAPI] Methods: {sbM}");
                Plugin.LogSource.LogInfo($"[TrainSwitchAPI] Props: {sbP}");
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"[TrainSwitchAPI] Dump error: {ex.Message}");
            }
        }

        private void Update()
        {
            if (!_openXrChecked)
            {
                TryEnableOculusTouchProfile();
                _openXrChecked = true;
            }

            string sceneName = SceneManager.GetActiveScene().name;
            if (sceneName != _lastSceneName)
            {
                _lastSceneName = sceneName;
                _lastCamSig = "";
                RestoreHudIfActive();
                DestroyHands();
                _templateCaptured = false;
                _gloveMat = null;
                _drivingTrain = null;
                _cabRefTransform = null;
                _lastKnownMasconTr = null;
                _isTwoHandle = false;
                _oneHandleTr = null;
                _twoHandlePowerPivot = null;
                _twoHandlePowerGrip = null;
                _twoHandleBrakePivot = null;
                _leftGrabMode = 0;
                _rightGrabMode = 0;
                _nextSceneScanTime = 0f;
            }

            if (Time.unscaledTime >= _nextSceneScanTime)
            {
                _nextSceneScanTime = Time.unscaledTime + 1.0f;
                RefreshSceneReferences();
            }

            Camera mainCam = GetActiveVRCamera();
            if (mainCam == null) return;

            EnsureAllSceneCamerasRenderHands();
            LogCamerasIfChanged();
            UpdateRigReferences(mainCam);

            // XRノード姿勢取得
            GetXRNodePose(XRNode.CenterEye, out _hmdLocalPos, out _hmdLocalRot, out _hasHmdPose);
            GetXRNodePose(XRNode.LeftHand, out _leftLocalPos, out _leftLocalRot, out _hasLeftPose);
            GetXRNodePose(XRNode.RightHand, out _rightLocalPos, out _rightLocalRot, out _hasRightPose);

            // コントローラー入力取得
            ReadControllerInputs(
                out Vector2 leftStick, out Vector2 rightStick,
                out float leftTriggerVal, out float rightTriggerVal,
                out float leftGripVal, out float rightGripVal,
                out bool leftX, out bool leftY,
                out bool rightA, out bool rightB,
                out bool leftStickClick, out bool rightStickClick);

            bool leftTrigger = leftTriggerVal > 0.6f;
            bool rightTrigger = rightTriggerVal > 0.6f;
            bool leftGrip = leftGripVal > GripHoldThreshold;
            bool rightGrip = rightGripVal > GripHoldThreshold;

            // 車両ロード完了後にマテリアル＆レイヤーを取得してハンド生成
            if (!_templateCaptured && _drivingTrain != null && _drivingTrain.masconTr != null)
            {
                EnsureMaterialsFromCab(mainCam);
            }
            if (_templateCaptured && _gloveMat != null)
            {
                if (_leftHandVis == null) CreateHandVisual(true);
                if (_rightHandVis == null) CreateHandVisual(false);
            }

            // HMD相対でハンドのワールド姿勢を計算
            ComputeHmdRelativeWorldPose(mainCam, _hasHmdPose, _hmdLocalPos, _hmdLocalRot, _leftLocalPos, _leftLocalRot, out Vector3 leftWorldPos, out Quaternion leftWorldRot);
            ComputeHmdRelativeWorldPose(mainCam, _hasHmdPose, _hmdLocalPos, _hmdLocalRot, _rightLocalPos, _rightLocalRot, out Vector3 rightWorldPos, out Quaternion rightWorldRot);

            // ハンドル掴み更新
            UpdateHandleGrab(true, _hasLeftPose, leftGripVal, leftWorldPos, leftWorldRot);
            UpdateHandleGrab(false, _hasRightPose, rightGripVal, rightWorldPos, rightWorldRot);

            bool anyGrabbing = (_leftGrabMode != 0 || _rightGrabMode != 0);

            // 両手グリップVR HUD
            bool wantHud = leftGrip && rightGrip && !anyGrabbing;
            if (wantHud && !_hudActive)
            {
                ShowVrHud(mainCam);
            }
            else if (!wantHud && _hudActive)
            {
                RestoreHudIfActive();
            }

            // 移動・回転（ハンドルを掴んでいない時のみ）
            if (!anyGrabbing)
            {
                UpdateLocomotion(mainCam, leftStick, rightStick);
            }

            // Left X（運転士：リセンター／車掌：短押し=乗降促進、長押し=リセンター）
            HandleLeftXButton(leftX, _hasHmdPose, _hmdLocalPos, _hmdLocalRot);

            // 汽笛・ブザー・車掌タブレット
            HandleTrainAuxButtons(leftY, rightA, rightB, leftStickClick, rightStickClick);

            // ハンド視覚更新＆スイッチ・ドア操作
            UpdateHandAndInteraction(true, _hasLeftPose, leftWorldPos, leftWorldRot, leftTriggerVal, leftGripVal, leftTrigger, leftGrip);
            UpdateHandAndInteraction(false, _hasRightPose, rightWorldPos, rightWorldRot, rightTriggerVal, rightGripVal, rightTrigger, rightGrip);

            // エッジ更新
            _prevLeftTrigger = leftTrigger;
            _prevRightTrigger = rightTrigger;
            _prevRightA = rightA;
            _prevRightB = rightB;
            _prevLeftStickClick = leftStickClick;
            _prevRightStickClick = rightStickClick;
            _prevLeftX = leftX;
        }

        private void LateUpdate()
        {
            Camera cam = GetActiveVRCamera();
            if (cam == null) return;

            EnsureAllSceneCamerasRenderHands();

            if (_leftHandVis != null && _leftHandVis.Root != null && _hasLeftPose)
            {
                ComputeHmdRelativeWorldPose(cam, _hasHmdPose, _hmdLocalPos, _hmdLocalRot, _leftLocalPos, _leftLocalRot, out Vector3 wp, out Quaternion wr);
                _leftHandVis.Root.transform.position = GetSnappedHandPos(true, wp);
                _leftHandVis.Root.transform.rotation = wr;
            }
            if (_rightHandVis != null && _rightHandVis.Root != null && _hasRightPose)
            {
                ComputeHmdRelativeWorldPose(cam, _hasHmdPose, _hmdLocalPos, _hmdLocalRot, _rightLocalPos, _rightLocalRot, out Vector3 wp, out Quaternion wr);
                _rightHandVis.Root.transform.position = GetSnappedHandPos(false, wp);
                _rightHandVis.Root.transform.rotation = wr;
            }

            if (_hudActive && _hudCanvas != null)
            {
                PositionVrHud(cam);
            }
        }

        // ============================================================
        // OpenXR / シーン参照 / カメラ
        // ============================================================
        private void TryEnableOculusTouchProfile()
        {
            try
            {
                var settings = OpenXRSettings.Instance;
                if (settings == null) return;
                var feature = settings.GetFeature<OculusTouchControllerProfile>();
                if (feature != null && !feature.enabled)
                {
                    feature.enabled = true;
                    Plugin.LogSource.LogInfo("Enabled OpenXR feature: OculusTouchControllerProfile");
                }
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"OpenXR profile check: {ex.Message}");
            }
        }

        private void RefreshSceneReferences()
        {
            if (_drivingTrain == null)
            {
                _drivingTrain = UnityEngine.Object.FindObjectOfType<DrivingTrain>();
                if (_drivingTrain != null)
                {
                    _isConductorMode = (ConductorUI.ins != null && ConductorUI.ins.gameObject.activeInHierarchy);
                    var switches = UnityEngine.Object.FindObjectsOfType<TrainSwitch>();
                    Plugin.LogSource.LogInfo(
                        $"Found DrivingTrain. Switches={(switches != null ? switches.Length : 0)}, ConductorMode={_isConductorMode}");
                    if (_drivingTrain.masconTr != null)
                    {
                        DetectCabHandles();
                    }
                }
            }
            else
            {
                _isConductorMode = (ConductorUI.ins != null && ConductorUI.ins.gameObject.activeInHierarchy);
                if (_cabRefTransform == null)
                {
                    UpdateCabRefTransform();
                }
                if (_drivingTrain.masconTr != null && _drivingTrain.masconTr != _lastKnownMasconTr)
                {
                    DetectCabHandles();
                }
            }
        }

        private void UpdateCabRefTransform()
        {
            if (_drivingTrain == null) return;
            if (_drivingTrain.nowOperationCar != null)
            {
                _cabRefTransform = _drivingTrain.nowOperationCar.transform;
            }
            else if (_drivingTrain.masconTr != null && _drivingTrain.masconTr.parent != null)
            {
                _cabRefTransform = _drivingTrain.masconTr.parent;
            }
        }

        private void DetectCabHandles()
        {
            _isTwoHandle = false;
            _oneHandleTr = null;
            _twoHandlePowerPivot = null;
            _twoHandlePowerGrip = null;
            _twoHandleBrakePivot = null;

            if (_drivingTrain == null || _drivingTrain.masconTr == null) return;
            _lastKnownMasconTr = _drivingTrain.masconTr;
            UpdateCabRefTransform();

            Transform mascon = _drivingTrain.masconTr;
            Transform searchRoot = _cabRefTransform != null ? _cabRefTransform : mascon.root;

            if (searchRoot != null)
            {
                var allTr = searchRoot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < allTr.Length; i++)
                {
                    Transform t = allTr[i];
                    if (t == null) continue;
                    string n = t.name;
                    if (_twoHandlePowerPivot == null && n.Contains("ツーハンマスコン_左"))
                    {
                        _twoHandlePowerPivot = t;
                    }
                    else if (_twoHandlePowerGrip == null && n.Contains("ツーハンマスコン_Totte"))
                    {
                        _twoHandlePowerGrip = t;
                    }
                }
            }

            if (_twoHandlePowerPivot != null)
            {
                _isTwoHandle = true;
                if (_twoHandlePowerGrip == null) _twoHandlePowerGrip = _twoHandlePowerPivot;
                _twoHandleBrakePivot = mascon;
                Plugin.LogSource.LogInfo(
                    $"[Handles] Two-Handle Mode detected! Power={_twoHandlePowerGrip.name}, Brake={_twoHandleBrakePivot.name}");
            }
            else
            {
                _isTwoHandle = false;
                _oneHandleTr = mascon;
                Plugin.LogSource.LogInfo(
                    $"[Handles] One-Handle Mode detected! Mascon={mascon.name}");
            }
        }

        private Camera GetActiveVRCamera()
        {
            Camera trainCam = null;
            Camera trainCamW = null;
            var cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera c = cams[i];
                if (c == null || !c.isActiveAndEnabled) continue;
                if (c.name == "TrainCamera") { trainCam = c; break; }
                if (c.name == "TrainCameraW") trainCamW = c;
            }
            if (trainCam != null) return trainCam;
            if (trainCamW != null) return trainCamW;

            Camera main = Camera.main;
            if (main != null && main.isActiveAndEnabled) return main;
            return null;
        }

        private void EnsureAllSceneCamerasRenderHands()
        {
            int bit = 1 << _handLayer;
            var cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera c = cams[i];
                if (c == null || !c.isActiveAndEnabled) continue;
                if (c.cullingMask == (1 << 5)) continue;
                if ((c.cullingMask & bit) == 0)
                {
                    c.cullingMask |= bit;
                }
            }
        }

        private void LogCamerasIfChanged()
        {
            if (!_templateCaptured || !DebugLogs) return;
            var cams = Camera.allCameras;
            var sb = new StringBuilder();
            for (int i = 0; i < cams.Length; i++)
            {
                Camera c = cams[i];
                if (c == null || !c.isActiveAndEnabled) continue;
                sb.Append($"{c.name}(d={c.depth:F0},m=0x{c.cullingMask:X},eye={c.stereoTargetEye},near={c.nearClipPlane:F2}); ");
            }
            string sig = sb.ToString();
            if (sig != _lastCamSig)
            {
                _lastCamSig = sig;
                Plugin.LogSource.LogInfo($"[CamDump] {sig}");
            }
        }

        private void UpdateRigReferences(Camera cam)
        {
            if (cam == null) return;
            Transform cur = cam.transform.parent;
            while (cur != null)
            {
                if (cur.name == "Camera Offset")
                {
                    _cameraOffsetTr = cur;
                    return;
                }
                cur = cur.parent;
            }
            if (cam.transform.parent != null)
            {
                _cameraOffsetTr = cam.transform.parent;
            }
        }

        private static void ComputeHmdRelativeWorldPose(
            Camera cam, bool hasHmd, Vector3 hmdPos, Quaternion hmdRot,
            Vector3 handPos, Quaternion handRot,
            out Vector3 worldPos, out Quaternion worldRot)
        {
            if (hasHmd)
            {
                Quaternion invHmd = Quaternion.Inverse(hmdRot);
                Vector3 relPos = invHmd * (handPos - hmdPos);
                Quaternion relRot = invHmd * handRot;
                worldPos = cam.transform.TransformPoint(relPos);
                worldRot = cam.transform.rotation * relRot;
            }
            else
            {
                Transform space = cam.transform.parent != null ? cam.transform.parent : cam.transform;
                worldPos = space.TransformPoint(handPos);
                worldRot = space.rotation * handRot;
            }
        }

        // ============================================================
        // 移動・回転・リセンター
        // ============================================================
        private void UpdateLocomotion(Camera cam, Vector2 leftStick, Vector2 rightStick)
        {
            if (_cameraOffsetTr == null) return;
            Transform baseSpace = _cameraOffsetTr.parent;
            if (baseSpace == null) return;

            float dt = Time.unscaledDeltaTime;
            if (dt > 0.1f) dt = 0.016f;

            if (leftStick.magnitude > StickDeadzone)
            {
                Vector3 fwd = cam.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
                fwd.Normalize();

                Vector3 right = cam.transform.right;
                right.y = 0f;
                if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
                right.Normalize();

                Vector3 worldDelta = (fwd * leftStick.y + right * leftStick.x) * (MoveSpeed * dt);
                Vector3 localDelta = baseSpace.InverseTransformVector(worldDelta);
                localDelta.y = 0f;
                _cameraOffsetTr.localPosition += localDelta;
            }

            if (Mathf.Abs(rightStick.x) > StickDeadzone)
            {
                float yawDelta = rightStick.x * TurnSpeedDeg * dt;
                Vector3 headWorldBefore = cam.transform.position;
                _cameraOffsetTr.RotateAround(headWorldBefore, baseSpace.up, yawDelta);
            }

            if (Mathf.Abs(rightStick.y) > StickDeadzone)
            {
                float dy = rightStick.y * VerticalSpeed * dt;
                _cameraOffsetTr.localPosition += new Vector3(0f, dy, 0f);
            }
        }

        private void HandleLeftXButton(bool leftX, bool hasHmd, Vector3 hmdLocalPos, Quaternion hmdLocalRot)
        {
            if (!_isConductorMode)
            {
                if (leftX && !_prevLeftX)
                {
                    RecenterHMD(hasHmd, hmdLocalPos, hmdLocalRot);
                }
                return;
            }

            if (leftX && !_prevLeftX)
            {
                _leftXDownTime = Time.unscaledTime;
                _leftXLongTriggered = false;
            }
            else if (leftX && !_leftXLongTriggered)
            {
                if (Time.unscaledTime - _leftXDownTime >= LeftXLongPressSec)
                {
                    _leftXLongTriggered = true;
                    RecenterHMD(hasHmd, hmdLocalPos, hmdLocalRot);
                    SendHaptic(true, 0.45f, 0.08f);
                }
            }
            else if (!leftX && _prevLeftX)
            {
                if (!_leftXLongTriggered && _drivingTrain != null)
                {
                    try
                    {
                        _drivingTrain.PlayJoukouSokusin();
                        SendHaptic(true, 0.35f, 0.05f);
                        if (DebugLogs) Plugin.LogSource.LogInfo("[Conductor] PlayJoukouSokusin()");
                    }
                    catch (Exception ex)
                    {
                        Plugin.LogSource.LogWarning($"PlayJoukouSokusin error: {ex.Message}");
                    }
                }
            }
        }

        private void RecenterHMD(bool hasHmd, Vector3 hmdLocalPos, Quaternion hmdLocalRot)
        {
            if (_cameraOffsetTr == null || !hasHmd) return;

            float hmdYaw = hmdLocalRot.eulerAngles.y;
            _cameraOffsetTr.localRotation = Quaternion.Euler(0f, -hmdYaw, 0f);

            Vector3 rotatedHmdOffset = _cameraOffsetTr.localRotation * hmdLocalPos;
            _cameraOffsetTr.localPosition = new Vector3(-rotatedHmdOffset.x, -rotatedHmdOffset.y, -rotatedHmdOffset.z);

            if (DebugLogs) Plugin.LogSource.LogInfo("[VR] Recentered HMD.");
        }

        // ============================================================
        // ハンドル操作（ワンハンドル＆ツーハンドル）
        // ============================================================
        private void UpdateHandleGrab(bool isLeft, bool hasHand, float gripVal, Vector3 handWorldPos, Quaternion handWorldRot)
        {
            bool gripHeld = gripVal > GripHoldThreshold;
            bool gripFirm = gripVal > GripStepActiveThreshold;

            int mode = isLeft ? _leftGrabMode : _rightGrabMode;
            int otherMode = isLeft ? _rightGrabMode : _leftGrabMode;

            if (!hasHand || _drivingTrain == null || _cabRefTransform == null)
            {
                if (mode != 0) ReleaseHandle(isLeft);
                return;
            }

            if (mode == 0)
            {
                if (!gripFirm) return;

                if (!_isTwoHandle)
                {
                    if (_oneHandleTr != null)
                    {
                        Vector3 anchor = GetHandleVisualAnchor(_oneHandleTr);
                        if (Vector3.Distance(handWorldPos, anchor) <= HandleGrabRadius)
                        {
                            BeginGrab(isLeft, 1, handWorldPos, handWorldRot);
                        }
                    }
                }
                else
                {
                    float distPower = float.MaxValue;
                    float distBrake = float.MaxValue;

                    if (_twoHandlePowerGrip != null && otherMode != 2)
                        distPower = Vector3.Distance(handWorldPos, GetHandleVisualAnchor(_twoHandlePowerGrip));
                    if (_twoHandleBrakePivot != null && otherMode != 3)
                        distBrake = Vector3.Distance(handWorldPos, GetHandleVisualAnchor(_twoHandleBrakePivot));

                    if (distPower <= HandleGrabRadius && distPower <= distBrake)
                    {
                        BeginGrab(isLeft, 2, handWorldPos, handWorldRot);
                    }
                    else if (distBrake <= HandleGrabRadius)
                    {
                        BeginGrab(isLeft, 3, handWorldPos, handWorldRot);
                    }
                }
                return;
            }

            if (!gripHeld)
            {
                ReleaseHandle(isLeft);
                return;
            }

            Transform refSpace = GetOneHandleSpace();
            if (refSpace == null) refSpace = _cabRefTransform;
            Vector3 handLocal = refSpace.InverseTransformPoint(handWorldPos);
            Quaternion handLocalRot = Quaternion.Inverse(refSpace.rotation) * handWorldRot;

            Vector3 prevPos = isLeft ? _leftPrevHandLocalPos : _rightPrevHandLocalPos;
            Quaternion prevRot = isLeft ? _leftPrevHandLocalRot : _rightPrevHandLocalRot;
            float accum = isLeft ? _leftGrabAccum : _rightGrabAccum;
            float lastMoveTime = isLeft ? _leftLastMoveTime : _rightLastMoveTime;
            float now = Time.unscaledTime;

            if (!gripFirm)
            {
                accum = 0f;
            }
            else if (mode == 1)
            {
                // 車両ローカルZ軸 (handLocal.z) を使用（_cameraOffsetTr.parent は90度ずれているため使わない）
                float dz = handLocal.z - prevPos.z;
                float dirSign = InvertOneHandleDirection ? 1f : -1f;
                float rawStepDelta = (dz * dirSign) / OneHandleStepMeters;

                bool bothHandsOneHandle = (_leftGrabMode == 1 && _rightGrabMode == 1);
                if (bothHandsOneHandle && isLeft)
                {
                    // 両手持ち時：左手は半分の移動量だけ蓄積し、同フレームの右手側で合算してノッチ判定
                    _leftPrevHandLocalPos = handLocal;
                    _leftPrevHandLocalRot = handLocalRot;
                    _leftGrabAccum = ApplyStepWithIdleDecay(_leftGrabAccum, rawStepDelta * 0.5f, now, ref _leftLastMoveTime);
                    return;
                }

                if (bothHandsOneHandle && !isLeft)
                {
                    // 右手側で左手の蓄積と合算（両手平均 = 1.0倍速）
                    accum = ApplyStepWithIdleDecay(_leftGrabAccum, rawStepDelta * 0.5f, now, ref _leftLastMoveTime);
                    lastMoveTime = _leftLastMoveTime;
                }
                else
                {
                    accum = ApplyStepWithIdleDecay(accum, rawStepDelta, now, ref lastMoveTime);
                }

                int safety = 0;
                // 手前へ引く (accum >= 1.0): ブレーキ中なら BrakeDw() で緩め、B=0 なら NotchUp() で力行増
                while (accum >= 1.0f && safety++ < 3)
                {
                    int bBefore = _drivingTrain.Bnotch;
                    if (bBefore > 0)
                    {
                        _drivingTrain.BrakeDw();
                        accum -= 1.0f;
                        if (_drivingTrain.Bnotch == 0)
                        {
                            accum = 0f;
                            SendHaptic(isLeft, 0.60f, 0.05f);
                            if (bothHandsOneHandle) SendHaptic(!isLeft, 0.60f, 0.05f);
                            break;
                        }
                    }
                    else
                    {
                        _drivingTrain.NotchUp();
                        accum -= 1.0f;
                    }
                    SendHaptic(isLeft, 0.35f, 0.03f);
                    if (bothHandsOneHandle) SendHaptic(!isLeft, 0.35f, 0.03f);
                }
                // 奥へ押す (accum <= -1.0): 力行中なら NotchDw() で戻し、P=0 なら BrakeUp() でブレーキ増
                while (accum <= -1.0f && safety++ < 3)
                {
                    int pBefore = _drivingTrain.Pnotch;
                    if (pBefore > 0)
                    {
                        _drivingTrain.NotchDw();
                        accum += 1.0f;
                        if (_drivingTrain.Pnotch == 0)
                        {
                            accum = 0f;
                            SendHaptic(isLeft, 0.60f, 0.05f);
                            if (bothHandsOneHandle) SendHaptic(!isLeft, 0.60f, 0.05f);
                            break;
                        }
                    }
                    else
                    {
                        _drivingTrain.BrakeUp();
                        accum += 1.0f;
                    }
                    SendHaptic(isLeft, 0.35f, 0.03f);
                    if (bothHandsOneHandle) SendHaptic(!isLeft, 0.35f, 0.03f);
                }

                if (bothHandsOneHandle && !isLeft)
                {
                    _leftGrabAccum = accum;
                }
            }
            else if (mode == 2)
            {
                Vector3 pivotLocal = refSpace.InverseTransformPoint(_twoHandlePowerPivot.position);
                Vector3 gripLocal = refSpace.InverseTransformPoint(GetHandleVisualAnchor(_twoHandlePowerGrip));

                Vector2 radial = new Vector2(gripLocal.x - pivotLocal.x, gripLocal.z - pivotLocal.z);
                if (radial.sqrMagnitude < 0.0002f)
                {
                    Vector3 fwdLocal = refSpace.InverseTransformDirection(_twoHandlePowerPivot.forward);
                    radial = new Vector2(fwdLocal.x, fwdLocal.z);
                }
                if (radial.sqrMagnitude < 0.0001f) radial = new Vector2(0.5f, 0.86f);
                radial.Normalize();

                // refSpace (Y-up/Z-forward) 上での真の時計回り接線ベクトル
                Vector2 tangentCW = new Vector2(radial.y, -radial.x);
                Vector2 handDeltaXZ = new Vector2(handLocal.x - prevPos.x, handLocal.z - prevPos.z);
                float deltaArcCW = Vector2.Dot(handDeltaXZ, tangentCW);
                float deltaWristCW = ComputeClockwiseYawDeltaDeg(prevRot, handLocalRot);

                float stepDelta = (deltaArcCW / TwoHandlePowerArcStepMeters) + (deltaWristCW / TwoHandlePowerWristDegPerNotch);
                accum = ApplyStepWithIdleDecay(accum, stepDelta, now, ref lastMoveTime);

                int safety = 0;
                // 時計回り (accum >= +1.0): 制動 -> OFF -> 力行 (NotchUp2)
                while (accum >= 1.0f && safety++ < 3)
                {
                    int before = _drivingTrain.Pnotch;
                    _drivingTrain.NotchUp2();
                    accum -= 1.0f;
                    if (before < 0 && _drivingTrain.Pnotch == 0)
                    {
                        accum = 0f;
                        SendHaptic(isLeft, 0.65f, 0.06f);
                        break;
                    }
                    SendHaptic(isLeft, 0.35f, 0.03f);
                }

                // 反時計回り (accum <= -threshold): 力行 -> OFF -> 制動 (NotchDw2)
                while (safety++ < 3)
                {
                    float threshold = (_drivingTrain.Pnotch == 0) ? PowerOffDetentFactor : 1.0f;
                    if (accum > -threshold) break;

                    int before = _drivingTrain.Pnotch;
                    _drivingTrain.NotchDw2();
                    accum += threshold;

                    if (before > 0 && _drivingTrain.Pnotch == 0)
                    {
                        accum = 0f;
                        SendHaptic(isLeft, 0.65f, 0.06f);
                        break;
                    }
                    SendHaptic(isLeft, 0.35f, 0.03f);
                }
            }
            else if (mode == 3)
            {
                Vector3 pivotLocal = refSpace.InverseTransformPoint(_twoHandleBrakePivot.position);
                Vector3 gripLocal = refSpace.InverseTransformPoint(GetHandleVisualAnchor(_twoHandleBrakePivot));

                Vector2 radial = new Vector2(gripLocal.x - pivotLocal.x, gripLocal.z - pivotLocal.z);
                if (radial.sqrMagnitude < 0.0002f)
                {
                    Vector3 fwdLocal = refSpace.InverseTransformDirection(_twoHandleBrakePivot.forward);
                    radial = new Vector2(fwdLocal.x, fwdLocal.z);
                }
                if (radial.sqrMagnitude < 0.0001f) radial = new Vector2(0f, 1f);
                radial.Normalize();

                Vector2 tangentCW = new Vector2(radial.y, -radial.x);
                Vector2 handDeltaXZ = new Vector2(handLocal.x - prevPos.x, handLocal.z - prevPos.z);
                float deltaArcCW = Vector2.Dot(handDeltaXZ, tangentCW);
                float deltaWristCW = ComputeClockwiseYawDeltaDeg(prevRot, handLocalRot);

                float stepDelta = (deltaArcCW / TwoHandleBrakeArcStepMeters) + (deltaWristCW / TwoHandleBrakeWristDegPerNotch);
                accum = ApplyStepWithIdleDecay(accum, stepDelta, now, ref lastMoveTime);

                int safety = 0;
                while (accum >= 1.0f && safety++ < 3)
                {
                    _drivingTrain.BrakeUp();
                    accum -= 1.0f;
                    SendHaptic(isLeft, 0.35f, 0.03f);
                }
                while (accum <= -1.0f && safety++ < 3)
                {
                    _drivingTrain.BrakeDw();
                    accum += 1.0f;
                    SendHaptic(isLeft, 0.35f, 0.03f);
                }
            }

            if (isLeft)
            {
                _leftPrevHandLocalPos = handLocal;
                _leftPrevHandLocalRot = handLocalRot;
                _leftGrabAccum = accum;
                _leftLastMoveTime = lastMoveTime;
            }
            else
            {
                _rightPrevHandLocalPos = handLocal;
                _rightPrevHandLocalRot = handLocalRot;
                _rightGrabAccum = accum;
                _rightLastMoveTime = lastMoveTime;
            }
        }

        private Transform GetOneHandleSpace()
        {
            if (_cameraOffsetTr != null && _cameraOffsetTr.parent != null) return _cameraOffsetTr.parent;
            Camera cam = GetActiveVRCamera();
            if (cam != null && cam.transform.parent != null) return cam.transform.parent;
            return _cabRefTransform;
        }

        private Vector3 GetCabForwardLocal()
        {
            if (_cabRefTransform == null) return Vector3.forward;

            Vector3 seatFwdWorld = Vector3.zero;
            if (_cameraOffsetTr != null && _cameraOffsetTr.parent != null)
            {
                seatFwdWorld = _cameraOffsetTr.parent.forward;
            }
            else
            {
                Camera cam = GetActiveVRCamera();
                if (cam != null) seatFwdWorld = cam.transform.forward;
            }

            if (seatFwdWorld.sqrMagnitude < 0.0001f) return Vector3.forward;

            Vector3 fwdLocal = _cabRefTransform.InverseTransformDirection(seatFwdWorld);
            fwdLocal.y = 0f;
            if (fwdLocal.sqrMagnitude < 0.0001f) return Vector3.forward;
            return fwdLocal.normalized;
        }

        private static float ApplyStepWithIdleDecay(float accum, float stepDelta, float now, ref float lastMoveTime)
        {
            if (Mathf.Abs(stepDelta) > MicroJitterDeadzone)
            {
                accum += stepDelta;
                lastMoveTime = now;
            }
            else if (now - lastMoveTime >= IdleDecayDelaySec)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                accum = Mathf.MoveTowards(accum, 0f, IdleDecayRate * dt);
            }
            return accum;
        }

        private void BeginGrab(bool isLeft, int mode, Vector3 handWorldPos, Quaternion handWorldRot)
        {
            Transform refSpace = GetOneHandleSpace();
            if (refSpace == null) refSpace = _cabRefTransform;
            Vector3 localPos = refSpace.InverseTransformPoint(handWorldPos);
            Quaternion localRot = Quaternion.Inverse(refSpace.rotation) * handWorldRot;
            float now = Time.unscaledTime;

            if (isLeft)
            {
                _leftGrabMode = mode;
                _leftPrevHandLocalPos = localPos;
                _leftPrevHandLocalRot = localRot;
                _leftGrabAccum = 0f;
                _leftLastMoveTime = now;
            }
            else
            {
                _rightGrabMode = mode;
                _rightPrevHandLocalPos = localPos;
                _rightPrevHandLocalRot = localRot;
                _rightGrabAccum = 0f;
                _rightLastMoveTime = now;
            }

            SendHaptic(isLeft, 0.5f, 0.05f);
            string tag = mode == 1 ? "OneHandle" : (mode == 2 ? "TwoHandle Power" : "TwoHandle Brake");
            if (DebugLogs)
                Plugin.LogSource.LogInfo(
                    $"[{tag}] Grabbed ({(isLeft ? "L" : "R")}) P={_drivingTrain.Pnotch} B={_drivingTrain.Bnotch}");
        }

        private void ReleaseHandle(bool isLeft)
        {
            int mode = isLeft ? _leftGrabMode : _rightGrabMode;
            if (isLeft)
            {
                _leftGrabMode = 0;
                _leftGrabAccum = 0f;
            }
            else
            {
                _rightGrabMode = 0;
                _rightGrabAccum = 0f;
            }

            if (_drivingTrain != null && mode != 0)
            {
                string tag = mode == 1 ? "OneHandle" : (mode == 2 ? "TwoHandle Power" : "TwoHandle Brake");
                if (DebugLogs)
                    Plugin.LogSource.LogInfo(
                        $"[{tag}] Released ({(isLeft ? "L" : "R")}) P={_drivingTrain.Pnotch} B={_drivingTrain.Bnotch}");
            }
        }

        private Vector3 GetSnappedHandPos(bool isLeft, Vector3 fallbackPos)
        {
            int grabMode = isLeft ? _leftGrabMode : _rightGrabMode;
            if (grabMode == 1 && _oneHandleTr != null)
            {
                Vector3 center = GetHandleVisualAnchor(_oneHandleTr);
                Transform oneSpace = GetOneHandleSpace();
                if (_leftGrabMode == 1 && _rightGrabMode == 1 && oneSpace != null)
                {
                    float sideOffset = isLeft ? -0.065f : 0.065f;
                    return center + oneSpace.right * sideOffset;
                }
                return center;
            }
            if (grabMode == 2 && _twoHandlePowerGrip != null)
                return GetHandleVisualAnchor(_twoHandlePowerGrip);
            if (grabMode == 3 && _twoHandleBrakePivot != null)
                return GetHandleVisualAnchor(_twoHandleBrakePivot);
            return fallbackPos;
        }

        private static float ComputeClockwiseYawDeltaDeg(Quaternion prevLocalRot, Quaternion currLocalRot)
        {
            Vector3 pVec = prevLocalRot * Vector3.forward;
            Vector3 cVec = currLocalRot * Vector3.forward;

            Vector2 a = new Vector2(pVec.x, pVec.z);
            Vector2 b = new Vector2(cVec.x, cVec.z);

            if (a.sqrMagnitude < 0.08f || b.sqrMagnitude < 0.08f)
            {
                pVec = prevLocalRot * Vector3.right;
                cVec = currLocalRot * Vector3.right;
                a = new Vector2(pVec.x, pVec.z);
                b = new Vector2(cVec.x, cVec.z);
                if (a.sqrMagnitude < 0.05f || b.sqrMagnitude < 0.05f) return 0f;
            }

            a.Normalize();
            b.Normalize();
            float crossCW = a.y * b.x - a.x * b.y;
            float dot = a.x * b.x + a.y * b.y;
            return Mathf.Atan2(crossCW, dot) * Mathf.Rad2Deg;
        }

        private Vector3 GetHandleVisualAnchor(Transform tr)
        {
            if (tr == null) return Vector3.zero;
            var renderers = tr.GetComponentsInChildren<Renderer>(true);
            if (renderers != null && renderers.Length > 0)
            {
                Bounds combined = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                {
                    if (renderers[i] != null) combined.Encapsulate(renderers[i].bounds);
                }
                return combined.center;
            }
            return tr.position;
        }

        // ============================================================
        // 汽笛・ブザー・車掌タブレット
        // ============================================================
        private void HandleTrainAuxButtons(bool leftY, bool rightA, bool rightB, bool l3, bool r3)
        {
            if (_drivingTrain == null) return;

            if (leftY)
            {
                _drivingTrain.buzzer = true;
                if (_isConductorMode) _drivingTrain.buzzerC = true;
                else _drivingTrain.buzzerM = true;
                _buzzerHeld = true;
            }
            else if (_buzzerHeld)
            {
                _drivingTrain.buzzer = false;
                _drivingTrain.buzzerC = false;
                _drivingTrain.buzzerM = false;
                _buzzerHeld = false;
            }

            if (!_isConductorMode)
            {
                _drivingTrain.hwHornEle = rightA;
                _drivingTrain.hwHornAir = rightB ? 1.0f : 0.0f;
            }
            else if (Tablet.Ins != null)
            {
                if (rightA && !_prevRightA)
                {
                    Tablet.Ins.PushBtn("play");
                    SendHaptic(false, 0.3f, 0.04f);
                }
                if (rightB && !_prevRightB)
                {
                    Tablet.Ins.PushBtn("stop");
                    SendHaptic(false, 0.3f, 0.04f);
                }
                if (l3 && !_prevLeftStickClick)
                {
                    Tablet.Ins.PushBtn("prev");
                    SendHaptic(true, 0.25f, 0.04f);
                }
                if (r3 && !_prevRightStickClick)
                {
                    Tablet.Ins.PushBtn("next");
                    SendHaptic(false, 0.25f, 0.04f);
                }
            }
        }

        // ============================================================
        // ハンド表示・指差し確認・スイッチ／ドア操作
        // ============================================================
        private void UpdateHandAndInteraction(
            bool isLeft, bool hasHand, Vector3 worldPos, Quaternion worldRot,
            float triggerVal, float gripVal, bool triggerHeld, bool gripHeld)
        {
            HandVisual vis = isLeft ? _leftHandVis : _rightHandVis;
            if (vis == null || vis.Root == null) return;

            vis.Root.SetActive(hasHand);
            if (!hasHand) return;

            int grabMode = isLeft ? _leftGrabMode : _rightGrabMode;
            vis.Root.transform.position = GetSnappedHandPos(isLeft, worldPos);
            vis.Root.transform.rotation = worldRot;

            if (vis.IndexPivot != null)
            {
                float indexAngle = (grabMode != 0) ? 55f : (triggerVal * 55f);
                vis.IndexPivot.localRotation = Quaternion.Euler(indexAngle, 0f, 0f);
            }
            if (vis.GripFingersPivot != null)
            {
                float gripAngle = (grabMode != 0) ? 75f : (gripVal * 75f);
                vis.GripFingersPivot.localRotation = Quaternion.Euler(gripAngle, 0f, 0f);
            }

            if (grabMode != 0)
            {
                SetBeamHidden(isLeft);
                return;
            }

            Transform originTr = vis.BeamOrigin != null ? vis.BeamOrigin : vis.Root.transform;
            Vector3 rayOrigin = originTr.position;
            Vector3 rayDir = originTr.forward;
            Vector3 tipPos = vis.TipMarker != null ? vis.TipMarker.position : rayOrigin;

            TrainSwitch hitSwitch = FindSwitchTarget(tipPos, rayOrigin, rayDir, gripHeld, out Vector3 hitPoint, out bool isHit);

            if (gripHeld)
            {
                SetBeamHidden(isLeft);
            }
            else if (vis.BeamLine != null)
            {
                vis.BeamLine.enabled = true;
                vis.BeamLine.SetPosition(0, rayOrigin);
                if (isHit)
                {
                    vis.BeamLine.SetPosition(1, hitPoint);
                    vis.BeamLine.sharedMaterial = _beamHitMat;
                    vis.BeamLine.startWidth = 0.0045f;
                    vis.BeamLine.endWidth = 0.0025f;
                    if (vis.AimDot != null)
                    {
                        vis.AimDot.SetActive(true);
                        vis.AimDot.transform.position = hitPoint;
                    }
                }
                else
                {
                    vis.BeamLine.SetPosition(1, rayOrigin + rayDir * GuideBeamLength);
                    vis.BeamLine.sharedMaterial = _beamIdleMat;
                    vis.BeamLine.startWidth = 0.0025f;
                    vis.BeamLine.endWidth = 0.0012f;
                    if (vis.AimDot != null) vis.AimDot.SetActive(false);
                }
            }

            bool prevTrigger = isLeft ? _prevLeftTrigger : _prevRightTrigger;
            if (triggerHeld && !prevTrigger)
            {
                if (hitSwitch != null)
                {
                    InvokeTrainSwitch(hitSwitch, isLeft, gripHeld);
                }
                else
                {
                    LogRawRayHits(rayOrigin, rayDir);
                }
            }
        }

        private static void LogRawRayHits(Vector3 rayOrigin, Vector3 rayDir)
        {
            if (!DebugLogs) return;
            var hits = Physics.RaycastAll(rayOrigin, rayDir, HitBeamMaxDist);
            if (hits == null || hits.Length == 0) return;

            int len = hits.Length;
            bool[] used = new bool[len];
            int count = Mathf.Min(len, 3);

            for (int k = 0; k < count; k++)
            {
                int bestIdx = -1;
                float bestDist = float.MaxValue;
                for (int i = 0; i < len; i++)
                {
                    if (used[i]) continue;
                    if (hits[i].distance < bestDist)
                    {
                        bestDist = hits[i].distance;
                        bestIdx = i;
                    }
                }
                if (bestIdx < 0) break;
                used[bestIdx] = true;

                var h = hits[bestIdx];
                if (h.collider == null) continue;
                GameObject go = h.collider.gameObject;
                string parentName = go.transform.parent != null ? go.transform.parent.name : "null";
                var comps = go.GetComponents<Component>();
                var sb = new StringBuilder();
                if (comps != null)
                {
                    for (int c = 0; c < comps.Length; c++)
                    {
                        if (comps[c] == null) continue;
                        if (sb.Length > 0) sb.Append(",");
                        try { sb.Append(comps[c].GetIl2CppType().Name); }
                        catch { sb.Append(comps[c].GetType().Name); }
                    }
                }
                Plugin.LogSource.LogInfo(
                    $"[RawHit #{k}] dist={h.distance:F2}m name='{go.name}' parent='{parentName}' layer={go.layer} comps=[{sb}]");
            }
        }

        private void InvokeTrainSwitch(TrainSwitch sw, bool isLeft, bool isDoorMode)
        {
            if (sw == null) return;
            try
            {
                if (_trainSwitchOnClickMethod != null)
                {
                    _trainSwitchOnClickMethod.Invoke(sw, null);
                }
                else
                {
                    sw.gameObject.SendMessage("OnClick", SendMessageOptions.DontRequireReceiver);
                }
                SendHaptic(isLeft, 0.35f, 0.04f);
                if (DebugLogs) Plugin.LogSource.LogInfo($"[Switch {(isDoorMode ? "Door" : "Beam")}] Clicked: {sw.name}");
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"[Switch] OnClick error on {sw.name}: {ex.Message}");
            }
        }

        private TrainSwitch FindSwitchTarget(
            Vector3 tipPos, Vector3 rayOrigin, Vector3 rayDir, bool onlyDoors,
            out Vector3 hitPoint, out bool isHit)
        {
            hitPoint = Vector3.zero;
            isHit = false;

            var overlaps = Physics.OverlapSphere(tipPos, TouchRadius);
            if (overlaps != null && overlaps.Length > 0)
            {
                float bestDist = float.MaxValue;
                TrainSwitch bestSw = null;
                for (int i = 0; i < overlaps.Length; i++)
                {
                    Collider col = overlaps[i];
                    if (col == null) continue;
                    TrainSwitch candidate = ResolveSwitch(col.gameObject, onlyDoors);
                    if (candidate == null) continue;

                    Vector3 cp = col.ClosestPoint(tipPos);
                    float d = Vector3.Distance(tipPos, cp);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestSw = candidate;
                        hitPoint = cp;
                    }
                }
                if (bestSw != null)
                {
                    isHit = true;
                    return bestSw;
                }
            }

            var hits = Physics.RaycastAll(rayOrigin, rayDir, HitBeamMaxDist);
            if (hits != null && hits.Length > 0)
            {
                float bestDist = float.MaxValue;
                TrainSwitch bestSw = null;
                for (int i = 0; i < hits.Length; i++)
                {
                    var h = hits[i];
                    if (h.collider == null) continue;
                    TrainSwitch candidate = ResolveSwitch(h.collider.gameObject, onlyDoors);
                    if (candidate == null) continue;

                    if (h.distance < bestDist)
                    {
                        bestDist = h.distance;
                        bestSw = candidate;
                        hitPoint = h.point;
                    }
                }
                if (bestSw != null)
                {
                    isHit = true;
                    return bestSw;
                }
            }

            if (!onlyDoors)
            {
                var sphereHits = Physics.SphereCastAll(rayOrigin, DoorSwitchAssistRadius, rayDir, HitBeamMaxDist);
                if (sphereHits != null && sphereHits.Length > 0)
                {
                    float bestDist = float.MaxValue;
                    TrainSwitch bestSw = null;
                    for (int i = 0; i < sphereHits.Length; i++)
                    {
                        var h = sphereHits[i];
                        if (h.collider == null) continue;
                        TrainSwitch candidate = ResolveSwitch(h.collider.gameObject, false);
                        if (candidate == null) continue;
                        if (!IsDoorSwitchName(candidate.name)) continue;

                        if (h.distance < bestDist)
                        {
                            bestDist = h.distance;
                            bestSw = candidate;
                            hitPoint = h.point;
                        }
                    }
                    if (bestSw != null)
                    {
                        isHit = true;
                        return bestSw;
                    }
                }
            }

            return null;
        }

        private static TrainSwitch ResolveSwitch(GameObject go, bool onlyDoors)
        {
            Transform cur = go.transform;
            int depth = 0;
            while (cur != null && depth++ < 4)
            {
                TrainSwitch sw = cur.GetComponent<TrainSwitch>();
                if (sw != null)
                {
                    bool isCabDoor = IsCabDoorName(cur.name);
                    if (onlyDoors) return isCabDoor ? sw : null;
                    return isCabDoor ? null : sw;
                }
                cur = cur.parent;
            }
            return null;
        }

        private static bool IsCabDoorName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("CrewDoor", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("sikiri_door", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDoorSwitchName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.Contains("車掌SW") || name.Contains("開扉") || name.Contains("閉扉") || name.Contains("ドア");
        }

        private void SetBeamHidden(bool isLeft)
        {
            HandVisual vis = isLeft ? _leftHandVis : _rightHandVis;
            if (vis == null) return;
            if (vis.BeamLine != null) vis.BeamLine.enabled = false;
            if (vis.AimDot != null) vis.AimDot.SetActive(false);
        }

        // ============================================================
        // 両手グリップ VR HUD
        // ============================================================
        private void ShowVrHud(Camera cam)
        {
            Canvas target = FindMainHudCanvas();
            if (target == null) return;

            _hudCanvas = target;
            _hudOrigRenderMode = target.renderMode;
            _hudOrigParent = target.transform.parent;
            _hudOrigLocalPos = target.transform.localPosition;
            _hudOrigLocalRot = target.transform.localRotation;
            _hudOrigLocalScale = target.transform.localScale;

            _hudScaler = target.GetComponent<CanvasScaler>();
            if (_hudScaler != null)
            {
                _hudOrigScalerEnabled = _hudScaler.enabled;
                _hudScaler.enabled = false;
            }

            _hudCamera = cam;
            _hudOrigCullingMask = cam.cullingMask;
            cam.cullingMask |= (1 << 5);

            target.renderMode = RenderMode.WorldSpace;
            target.worldCamera = cam;
            PositionVrHud(cam);

            _hudActive = true;
            RectTransform rt = target.GetComponent<RectTransform>();
            Vector2 sz = rt != null ? rt.rect.size : new Vector2(1600f, 900f);
            float scale = HudWidthMeters / Mathf.Max(1f, sz.x);
            if (DebugLogs)
                Plugin.LogSource.LogInfo(
                    $"[VR HUD] Shown: cam={cam.name} mask=0x{cam.cullingMask:X} rect={sz.x:F0}x{sz.y:F0} scale={scale:F5}");
        }

        private void PositionVrHud(Camera cam)
        {
            if (_hudCanvas == null || cam == null) return;
            RectTransform rt = _hudCanvas.GetComponent<RectTransform>();
            float widthPx = (rt != null && rt.rect.width > 10f) ? rt.rect.width : 1600f;
            float scale = HudWidthMeters / widthPx;

            Transform ct = _hudCanvas.transform;
            ct.position = cam.transform.position + cam.transform.forward * HudDistanceMeters;
            ct.rotation = cam.transform.rotation;
            ct.localScale = new Vector3(scale, scale, scale);
        }

        private void RestoreHudIfActive()
        {
            if (!_hudActive) return;

            if (_hudCamera != null)
            {
                _hudCamera.cullingMask = _hudOrigCullingMask;
            }
            if (_hudCanvas != null)
            {
                _hudCanvas.renderMode = _hudOrigRenderMode;
                _hudCanvas.transform.SetParent(_hudOrigParent, false);
                _hudCanvas.transform.localPosition = _hudOrigLocalPos;
                _hudCanvas.transform.localRotation = _hudOrigLocalRot;
                _hudCanvas.transform.localScale = _hudOrigLocalScale;
                if (_hudScaler != null) _hudScaler.enabled = _hudOrigScalerEnabled;
            }

            _hudActive = false;
            _hudCanvas = null;
            _hudScaler = null;
            _hudCamera = null;
        }

        private Canvas FindMainHudCanvas()
        {
            var canvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
            if (canvases == null) return null;

            Canvas best = null;
            float bestArea = 0f;
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null || !c.isActiveAndEnabled || !c.isRootCanvas) continue;
                if (c.renderMode != RenderMode.ScreenSpaceOverlay && c.renderMode != RenderMode.ScreenSpaceCamera) continue;

                RectTransform rt = c.GetComponent<RectTransform>();
                float area = rt != null ? (rt.rect.width * rt.rect.height) : 1f;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = c;
                }
            }
            return best;
        }

        // ============================================================
        // 3D白手袋ハンド生成＆マテリアル（運転台ロード後のみ実行）
        // ============================================================
        private void EnsureMaterialsFromCab(Camera cam)
        {
            if (_templateCaptured || _drivingTrain == null || _drivingTrain.masconTr == null) return;

            MeshRenderer src = null;
            var masconRenderers = _drivingTrain.masconTr.GetComponentsInChildren<MeshRenderer>(true);
            if (masconRenderers != null && masconRenderers.Length > 0)
            {
                for (int i = 0; i < masconRenderers.Length; i++)
                {
                    if (masconRenderers[i] != null && masconRenderers[i].sharedMaterial != null)
                    {
                        src = masconRenderers[i];
                        break;
                    }
                }
            }
            if (src == null && _cabRefTransform != null)
            {
                var cabRenderers = _cabRefTransform.GetComponentsInChildren<MeshRenderer>(true);
                if (cabRenderers != null)
                {
                    for (int i = 0; i < cabRenderers.Length; i++)
                    {
                        if (cabRenderers[i] != null && cabRenderers[i].sharedMaterial != null)
                        {
                            src = cabRenderers[i];
                            break;
                        }
                    }
                }
            }

            if (src == null || src.sharedMaterial == null) return;

            _handLayer = src.gameObject.layer;
            EnsureAllSceneCamerasRenderHands();

            Material template = src.sharedMaterial;
            _templateCaptured = true;
            Plugin.LogSource.LogInfo(
                $"[HandInit] cam={cam.name} mask=0x{cam.cullingMask:X} handLayer={_handLayer} src={src.name} shader={template.shader?.name ?? "null"}");

            _gloveMat = MakeSolidMat(template, new Color(0.95f, 0.95f, 0.97f, 1f));
            _cuffMat = MakeSolidMat(template, new Color(0.12f, 0.14f, 0.18f, 1f));
            _beamIdleMat = MakeSolidMat(template, new Color(0.75f, 0.90f, 1.0f, 0.7f));
            _beamHitMat = MakeSolidMat(template, new Color(0.10f, 0.95f, 1.0f, 1f));
            _dotMat = MakeSolidMat(template, new Color(1.0f, 0.15f, 0.75f, 1f));
        }

        private static Material MakeSolidMat(Material template, Color color)
        {
            Material m = new Material(template);
            m.mainTexture = null;
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", null);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.color = color;
            return m;
        }

        private void DestroyHands()
        {
            if (_leftHandVis != null)
            {
                if (_leftHandVis.Root != null) UnityEngine.Object.Destroy(_leftHandVis.Root);
                if (_leftHandVis.BeamLine != null) UnityEngine.Object.Destroy(_leftHandVis.BeamLine.gameObject);
                if (_leftHandVis.AimDot != null) UnityEngine.Object.Destroy(_leftHandVis.AimDot);
                _leftHandVis = null;
            }
            if (_rightHandVis != null)
            {
                if (_rightHandVis.Root != null) UnityEngine.Object.Destroy(_rightHandVis.Root);
                if (_rightHandVis.BeamLine != null) UnityEngine.Object.Destroy(_rightHandVis.BeamLine.gameObject);
                if (_rightHandVis.AimDot != null) UnityEngine.Object.Destroy(_rightHandVis.AimDot);
                _rightHandVis = null;
            }
        }

        private void CreateHandVisual(bool isLeft)
        {
            float mirror = isLeft ? -1f : 1f;
            var vis = new HandVisual();

            vis.Root = new GameObject(isLeft ? "VRHand_Left" : "VRHand_Right");
            vis.Root.layer = _handLayer;

            CreatePart("Palm", PrimitiveType.Cube, vis.Root.transform,
                new Vector3(0f, 0f, 0f), new Vector3(0.072f, 0.024f, 0.085f), _gloveMat);

            CreatePart("Cuff", PrimitiveType.Cube, vis.Root.transform,
                new Vector3(0f, 0f, -0.058f), new Vector3(0.068f, 0.030f, 0.042f), _cuffMat);

            var thumb = CreatePart("Thumb", PrimitiveType.Cube, vis.Root.transform,
                new Vector3(-0.042f * mirror, -0.004f, 0.015f), new Vector3(0.018f, 0.018f, 0.052f), _gloveMat);
            thumb.transform.localRotation = Quaternion.Euler(8f, -28f * mirror, 0f);

            var idxPivotGo = new GameObject("IndexPivot");
            idxPivotGo.transform.SetParent(vis.Root.transform, false);
            idxPivotGo.transform.localPosition = new Vector3(-0.024f * mirror, 0.002f, 0.042f);
            idxPivotGo.layer = _handLayer;
            vis.IndexPivot = idxPivotGo.transform;

            CreatePart("IndexFinger", PrimitiveType.Cube, vis.IndexPivot,
                new Vector3(0f, 0f, 0.036f), new Vector3(0.016f, 0.016f, 0.072f), _gloveMat);

            var tipGo = new GameObject("TipMarker");
            tipGo.transform.SetParent(vis.IndexPivot, false);
            tipGo.transform.localPosition = new Vector3(0f, 0f, 0.074f);
            vis.TipMarker = tipGo.transform;

            var beamOrigGo = new GameObject("BeamOrigin");
            beamOrigGo.transform.SetParent(vis.Root.transform, false);
            beamOrigGo.transform.localPosition = new Vector3(-0.024f * mirror, 0.002f, 0.115f);
            beamOrigGo.transform.localRotation = Quaternion.identity;
            vis.BeamOrigin = beamOrigGo.transform;

            var gripPivotGo = new GameObject("GripFingersPivot");
            gripPivotGo.transform.SetParent(vis.Root.transform, false);
            gripPivotGo.transform.localPosition = new Vector3(0.012f * mirror, 0.002f, 0.042f);
            gripPivotGo.layer = _handLayer;
            vis.GripFingersPivot = gripPivotGo.transform;

            CreatePart("MiddleRingPinky", PrimitiveType.Cube, vis.GripFingersPivot,
                new Vector3(0f, 0f, 0.032f), new Vector3(0.048f, 0.016f, 0.066f), _gloveMat);

            var beamGo = new GameObject(isLeft ? "VRBeam_L" : "VRBeam_R");
            beamGo.layer = _handLayer;
            var lr = beamGo.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.sharedMaterial = _beamIdleMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            vis.BeamLine = lr;

            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = isLeft ? "VRAimDot_L" : "VRAimDot_R";
            var col = dot.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            dot.transform.localScale = new Vector3(0.010f, 0.010f, 0.010f);
            dot.layer = _handLayer;
            var r = dot.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = _dotMat;
            dot.SetActive(false);
            vis.AimDot = dot;

            if (isLeft) _leftHandVis = vis;
            else _rightHandVis = vis;
        }

        private GameObject CreatePart(string name, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.layer = _handLayer;
            var r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return go;
        }

        // ============================================================
        // XR姿勢・入力・ハプティクス
        // ============================================================
        private void GetXRNodePose(XRNode node, out Vector3 pos, out Quaternion rot, out bool found)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            found = false;

            _nodeStates.Clear();
            InputTracking.GetNodeStates(_nodeStates);
            for (int i = 0; i < _nodeStates.Count; i++)
            {
                XRNodeState st = _nodeStates[i];
                if (st.nodeType != node) continue;
                bool hasPos = st.TryGetPosition(out Vector3 p);
                bool hasRot = st.TryGetRotation(out Quaternion q);
                if (hasPos || hasRot)
                {
                    pos = p;
                    rot = q;
                    found = true;
                    return;
                }
            }
        }

        private void ReadControllerInputs(
            out Vector2 leftStick, out Vector2 rightStick,
            out float leftTrigger, out float rightTrigger,
            out float leftGrip, out float rightGrip,
            out bool leftX, out bool leftY,
            out bool rightA, out bool rightB,
            out bool leftStickClick, out bool rightStickClick)
        {
            leftStick = Vector2.zero;
            rightStick = Vector2.zero;
            leftTrigger = 0f;
            rightTrigger = 0f;
            leftGrip = 0f;
            rightGrip = 0f;
            leftX = false;
            leftY = false;
            rightA = false;
            rightB = false;
            leftStickClick = false;
            rightStickClick = false;

            var leftDev = UnityEngine.InputSystem.XR.XRController.leftHand;
            if (leftDev != null && leftDev.added)
            {
                leftStick = ReadStick(leftDev, "thumbstick");
                leftTrigger = ReadAxis(leftDev, "trigger");
                leftGrip = ReadAxis(leftDev, "grip");
                leftX = ReadButton(leftDev, "primaryButton");
                leftY = ReadButton(leftDev, "secondaryButton");
                leftStickClick = ReadButton(leftDev, "thumbstickClicked");
            }

            var rightDev = UnityEngine.InputSystem.XR.XRController.rightHand;
            if (rightDev != null && rightDev.added)
            {
                rightStick = ReadStick(rightDev, "thumbstick");
                rightTrigger = ReadAxis(rightDev, "trigger");
                rightGrip = ReadAxis(rightDev, "grip");
                rightA = ReadButton(rightDev, "primaryButton");
                rightB = ReadButton(rightDev, "secondaryButton");
                rightStickClick = ReadButton(rightDev, "thumbstickClicked");
            }
        }

        private static Vector2 ReadStick(UnityEngine.InputSystem.InputDevice dev, string name)
        {
            var ctrl = dev.TryGetChildControl(name);
            var stick = ctrl != null ? ctrl.TryCast<StickControl>() : null;
            return stick != null ? stick.ReadValue() : Vector2.zero;
        }

        private static float ReadAxis(UnityEngine.InputSystem.InputDevice dev, string name)
        {
            var ctrl = dev.TryGetChildControl(name);
            var axis = ctrl != null ? ctrl.TryCast<AxisControl>() : null;
            return axis != null ? axis.ReadValue() : 0f;
        }

        private static bool ReadButton(UnityEngine.InputSystem.InputDevice dev, string name)
        {
            var ctrl = dev.TryGetChildControl(name);
            var btn = ctrl != null ? ctrl.TryCast<ButtonControl>() : null;
            return btn != null && btn.isPressed;
        }

        private static void SendHaptic(bool isLeft, float amplitude, float duration)
        {
            try
            {
                var dev = InputDevices.GetDeviceAtXRNode(isLeft ? XRNode.LeftHand : XRNode.RightHand);
                if (dev.isValid)
                {
                    dev.SendHapticImpulse(0, amplitude, duration);
                }
            }
            catch { }
        }
    }
}