using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using SiNiSistar2.Obj;
using SiNiSistar2.Obj.Animation;

namespace Dafish.Sin2.EnemyHP
{
    public enum OffscreenMode { Off = 0, Edge = 1 }

    [BepInPlugin("dafish.sin2.enemyhp", "EnemyHPBar", "9.4.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L;
        internal static ConfigEntry<bool> ShowBars;
        internal static ConfigEntry<float> BarScale;
        internal static ConfigEntry<float> HeightOffset;
        internal static ConfigEntry<bool> HideFull;
        internal static ConfigEntry<bool> ShowNumber;
        internal static ConfigEntry<bool> DistanceScale;
        internal static ConfigEntry<float> ScaleNear;
        internal static ConfigEntry<float> ScaleFar;
        internal static ConfigEntry<float> MinScale;
        internal static ConfigEntry<float> MaxDist;
        internal static ConfigEntry<OffscreenMode> Offscreen;
        internal static ConfigEntry<float> AnchorPixelOffset;
        internal static ConfigEntry<bool> DebugLog;
        internal static ConfigEntry<bool> CancelRecovery;
        internal static ConfigEntry<float> PortraitScale;
        internal static ConfigEntry<float> PortraitX;
        internal static ConfigEntry<float> PortraitY;
        internal static ConfigEntry<bool> ShowPortrait;

        public override void Load()
        {
            L = Log;
            const string S = "Bar";
            ShowBars = Config.Bind(S, "ShowBars", true, "master switch");
            BarScale = Config.Bind(S, "BarScale", 1.25f, new ConfigDescription("overall size", new AcceptableValueRange<float>(0.3f, 4f)));
            HeightOffset = Config.Bind(S, "HeightOffset", 1.15f, "fallback offset above enemy position");
            HideFull = Config.Bind(S, "HideFull", false, "hide at full hp");
            ShowNumber = Config.Bind(S, "ShowNumber", true, "show cur/max text");
            DistanceScale = Config.Bind(S, "DistanceScale", true, "shrink with distance");
            ScaleNear = Config.Bind(S, "ScaleNear", 6f, "distance where shrinking starts");
            ScaleFar = Config.Bind(S, "ScaleFar", 26f, "distance of minimal scale");
            MinScale = Config.Bind(S, "MinScale", 0.55f, "min scale at far distance");
            MaxDist = Config.Bind(S, "MaxDist", 45f, "don't draw beyond");
            Offscreen = Config.Bind(S, "Offscreen", OffscreenMode.Off, "Off / Edge");
            AnchorPixelOffset = Config.Bind(S, "AnchorPixelOffset", 0f, "extra pixels above the sprite top");
            DebugLog = Config.Bind(S, "DebugLog", false, "print diagnostics every 2s");
            CancelRecovery = Config.Bind("Combat", "CancelRecovery", true,
                "攻击后摇期间按移动或跳跃可立即取消后摇");
            PortraitScale = Config.Bind("Display", "PortraitScale", 0.42f,
                new ConfigDescription("左侧人物立绘缩放（1=原大）", new AcceptableValueRange<float>(0.1f, 2f)));
            PortraitX = Config.Bind("Display", "PortraitX", 0.105f, "左侧人物立绘左下角在父容器宽度的比例位置");
            PortraitY = Config.Bind("Display", "PortraitY", 0.01f, "左侧人物立绘左下角在父容器高度的比例位置（从底往上）");
            ShowPortrait = Config.Bind("Display", "ShowPortrait", true, "左侧立绘缩小开关（关闭恢复原大小）");
            Config.SaveOnConfigSet = true;
            L.LogInfo("[HPBar] loaded v9.4.0");
            try
            {
                var h = Harmony.CreateAndPatchAll(typeof(RecoveryState));
                L.LogInfo("[Combat] harmony patched " + (h == null ? "?" : "ok"));
            }
            catch (Exception ex)
            {
                L.LogWarning("[Combat] harmony failed " + ex.GetType().Name + " " + ex.Message);
            }
            var c = AddComponent<Overlay>();
            if (c != null) UnityEngine.Object.DontDestroyOnLoad(c.gameObject);
            L.LogInfo("[HPBar] Overlay = " + (c == null ? "null" : "ok"));
        }
    }

    // 标记攻击动作进入「收招阶段」：判定关闭事件之后算后摇
    public static class RecoveryState
    {
        public static bool Recovery;
        public static int CancelCount;

        [HarmonyPatch(typeof(SiNiSistar2.Obj.LeliaAnimationEvent), "OnAttackCollisionON")]
        [HarmonyPostfix]
        static void OnCollisionOn()
        {
            Recovery = false;
        }

        [HarmonyPatch(typeof(SiNiSistar2.Obj.LeliaAnimationEvent), "OnAttackCollisionOFF")]
        [HarmonyPostfix]
        static void OnCollisionOff()
        {
            Recovery = true;
        }
    }

    public class Overlay : MonoBehaviour
    {
        private static bool _combatErrLogged;
        private static bool _portraitLogged;
        private static bool _portraitErrLogged;
        private static int _injectedGpId;
        private static bool _injectErrLogged;
        private static float _settingsT;
        private static UnityEngine.UI.Toggle _togBars, _togRecovery, _togPortrait;
        private static int _portraitOrigId;
        private static bool _portraitOrigCaptured;
        private static Vector3 _portraitOrigScale = Vector3.one;
        private static Vector2 _portraitOrigAnchorMin, _portraitOrigAnchorMax, _portraitOrigPivot, _portraitOrigPos;

        private static void TryInjectSettings()
        {
            try
            {
                var gps = UnityEngine.Resources.FindObjectsOfTypeAll<SiNiSistar2.UI.Pause.GamePlayUI>();
                if (gps == null) return;
                for (int g = 0; g < gps.Length; g++)
                {
                    var gp = gps[g];
                    if (gp == null) continue;
                    var sc = gp.gameObject.scene;
                    if (!sc.IsValid()) continue;
                    int id = gp.GetInstanceID();
                    if (id == _injectedGpId) { SyncModToggles(); EnsureCompactLayout(gp); return; }
                    if (gp.transform.Find("Content/List/Mod_ShowBars") != null)
                    {
                        _injectedGpId = id;
                        RefreshToggleRefs(gp.transform.Find("Content/List"));
                        SyncModToggles();
                        EnsureCompactLayout(gp);
                        return;
                    }
                    if (InjectIntoSettings(gp))
                    {
                        _injectedGpId = id;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_injectErrLogged)
                {
                    _injectErrLogged = true;
                    Plugin.L.LogWarning("[Settings] inject " + ex.GetType().Name + " " + ex.Message);
                }
            }
        }

        private static void RefreshToggleRefs(Transform list)
        {
            if (list == null) return;
            var a = list.Find("Mod_ShowBars");
            var b = list.Find("Mod_CancelRecovery");
            var c = list.Find("Mod_ShowPortrait");
            _togBars = a != null ? a.GetComponent<UnityEngine.UI.Toggle>() : null;
            _togRecovery = b != null ? b.GetComponent<UnityEngine.UI.Toggle>() : null;
            _togPortrait = c != null ? c.GetComponent<UnityEngine.UI.Toggle>() : null;
        }

        private static void SyncModToggles()
        {
            if (_togBars != null)
            {
                bool v = _togBars.isOn;
                if (v != Plugin.ShowBars.Value) Plugin.ShowBars.Value = v;
            }
            if (_togRecovery != null)
            {
                bool v = _togRecovery.isOn;
                if (v != Plugin.CancelRecovery.Value) Plugin.CancelRecovery.Value = v;
            }
            if (_togPortrait != null)
            {
                bool v = _togPortrait.isOn;
                if (v != Plugin.ShowPortrait.Value) Plugin.ShowPortrait.Value = v;
            }
        }

        // 每 0.5 秒强制压缩一次行距，防止游戏 SetUp/OnSetNavigation 把布局重置回原行距
        private static bool _compactLogged;
        private static Vector2 _rowAnchorMin = new Vector2(0f, 1f);
        private static Vector2 _rowAnchorMax = new Vector2(0f, 1f);
        private static Vector2 _rowPivot = new Vector2(0.5f, 0.5f);
        private static float _rowX = 360f;
        private static float _rowTopY = -28.83f;
        private static void EnsureCompactLayout(SiNiSistar2.UI.Pause.GamePlayUI gp)
        {
            try
            {
                var tpl = gp.m_EnableGuroFilter;
                if (tpl == null) return;
                var list = tpl.transform.parent;
                if (list == null) return;
                var vlg = list.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
                if (vlg != null && vlg.enabled) vlg.enabled = false;
                var toggles = gp.m_Toggles;
                if (toggles == null) return;
                float y = _rowTopY + 278f;
                for (int i = 0; i < toggles.Length; i++)
                {
                    var tg = toggles[i];
                    if (tg == null) continue;
                    var rt = tg.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        Vector2 want = new Vector2(_rowX, y);
                        if ((rt.anchorMin - _rowAnchorMin).sqrMagnitude > 0.0001f) rt.anchorMin = _rowAnchorMin;
                        if ((rt.anchorMax - _rowAnchorMax).sqrMagnitude > 0.0001f) rt.anchorMax = _rowAnchorMax;
                        if ((rt.pivot - _rowPivot).sqrMagnitude > 0.0001f) rt.pivot = _rowPivot;
                        if ((rt.anchoredPosition - want).sqrMagnitude > 0.01f)
                            rt.anchoredPosition = want;
                        if (Mathf.Abs(rt.sizeDelta.y - 50f) > 0.01f)
                            rt.sizeDelta = new Vector2(419f, 50f);
                    }
                    y -= 55f;
                }
                if (!_compactLogged)
                {
                    _compactLogged = true;
                    string dbg = "";
                    for (int i = 0; i < toggles.Length && i < 3; i++)
                    {
                        var rt2 = toggles[i] != null ? toggles[i].GetComponent<RectTransform>() : null;
                        dbg += " [" + i + "]=" + (rt2 != null ? rt2.anchoredPosition.ToString() : "null");
                    }
                    var listRt2 = list.GetComponent<RectTransform>();
                    string ldbg = "";
                    if (listRt2 != null)
                    {
                        ldbg += " list(anchor=" + listRt2.anchorMin + ".." + listRt2.anchorMax + ",pivot=" + listRt2.pivot
                            + ",ap=" + listRt2.anchoredPosition + ",size=" + listRt2.sizeDelta + ",pos=" + listRt2.position
                            + ",rect=" + listRt2.rect + ")";
                        var parentRt = listRt2.parent != null ? listRt2.parent.GetComponent<RectTransform>() : null;
                        if (parentRt != null) ldbg += " parent(anchor=" + parentRt.anchorMin + ".." + parentRt.anchorMax + ",pivot=" + parentRt.pivot
                            + ",ap=" + parentRt.anchoredPosition + ",size=" + parentRt.sizeDelta + ",pos=" + parentRt.position + ")";
                    }
                    Plugin.L.LogInfo("[Settings] compact applied, toggles=" + toggles.Length + ", vlgEnabled=" + (vlg != null && vlg.enabled) + dbg + ldbg + " screen=" + Screen.width + "x" + Screen.height);
                }
            }
            catch (Exception ex)
            {
                if (!_compactLogged) { _compactLogged = true; Plugin.L.LogWarning("[Settings] compact " + ex.GetType().Name + " " + ex.Message); }
            }
        }

        private static UnityEngine.UI.Toggle CloneModRow(Transform list, UnityEngine.UI.Toggle template, string name, string label, bool value)
        {
            var go = UnityEngine.Object.Instantiate<GameObject>(template.gameObject);
            go.name = name;
            go.transform.SetParent(list, false);
            var rt = go.GetComponent<RectTransform>();
            if (rt != null)
            {
                var trt = template.GetComponent<RectTransform>();
                rt.anchorMin = trt != null ? trt.anchorMin : _rowAnchorMin;
                rt.anchorMax = trt != null ? trt.anchorMax : _rowAnchorMax;
                rt.pivot = trt != null ? trt.pivot : _rowPivot;
                rt.sizeDelta = new Vector2(419f, 50f);
                rt.anchoredPosition = new Vector2(trt != null ? trt.anchoredPosition.x : _rowX,
                                                  trt != null ? trt.anchoredPosition.y : _rowTopY);
            }
            var tog = go.GetComponent<UnityEngine.UI.Toggle>();
            if (tog != null) tog.SetIsOnWithoutNotify(value);
            var lts = go.GetComponentsInChildren<SiNiSistar2.Lc.LocalizeText>(true);
            if (lts != null) for (int i = 0; i < lts.Length; i++) { if (lts[i] != null) lts[i].enabled = false; }
            var tb = go.transform.Find("TextBase");
            var txt = tb != null ? tb.GetComponentInChildren<UnityEngine.UI.Text>(true) : null;
            if (txt == null) txt = go.GetComponentInChildren<UnityEngine.UI.Text>(true);
            if (txt != null) txt.text = label;
            return tog;
        }

        private static bool InjectIntoSettings(SiNiSistar2.UI.Pause.GamePlayUI gp)
        {
            var template = gp.m_EnableGuroFilter;
            var setDefault = gp.m_SetDefault;
            var ut = gp.UsingToggles;
            if (template == null || ut == null || ut.Length < 6) return false;
            var list = template.transform.parent;
            if (list == null) return false;
            var tb = CloneModRow(list, template, "Mod_ShowBars", "怪物血条", Plugin.ShowBars.Value);
            var tr = CloneModRow(list, template, "Mod_CancelRecovery", "取消后摇", Plugin.CancelRecovery.Value);
            var tp = CloneModRow(list, template, "Mod_ShowPortrait", "左侧立绘缩小", Plugin.ShowPortrait.Value);
            if (tb == null || tr == null || tp == null) return false;
            _togBars = tb; _togRecovery = tr; _togPortrait = tp;

            var rows = new List<UnityEngine.UI.Toggle>();
            for (int i = 0; i < ut.Length; i++)
            {
                var x = ut[i];
                if (x == null || x == setDefault) continue;
                rows.Add(x);
            }
            rows.Add(tb); rows.Add(tr); rows.Add(tp);
            if (setDefault != null) rows.Add(setDefault);

            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.UI.Toggle>(rows.ToArray());
            gp.m_Toggles = arr;
            if (setDefault != null) setDefault.transform.SetAsLastSibling();

            var vlg = list.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            var listRt = list.GetComponent<RectTransform>();
            if (vlg != null) vlg.enabled = false;
            {
                var frt = ut[0].GetComponent<RectTransform>();
                if (frt != null)
                {
                    _rowAnchorMin = frt.anchorMin;
                    _rowAnchorMax = frt.anchorMax;
                    _rowPivot = frt.pivot;
                    _rowX = frt.anchoredPosition.x;
                    _rowTopY = frt.anchoredPosition.y;
                }
                float y = _rowTopY + 278f;
                for (int i = 0; i < rows.Count; i++)
                {
                    var rt = rows[i].GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = _rowAnchorMin;
                        rt.anchorMax = _rowAnchorMax;
                        rt.pivot = _rowPivot;
                        rt.sizeDelta = new Vector2(419f, 50f);
                        rt.anchoredPosition = new Vector2(_rowX, y);
                    }
                    y -= 55f;
                }
                if (listRt != null) listRt.sizeDelta = new Vector2(720f, 545.98f);
            }
            try { gp.UnSubScriptToggles(); } catch (Exception) { }
            try { gp.SubscriptToggles(); } catch (Exception) { }
            try { gp.OnSetNavigation(); } catch (Exception) { }
            Plugin.L.LogInfo("[Settings] injected 3 toggles rows=" + rows.Count + " layout=" + (vlg == null ? "manual" : "vlg"));
            return true;
        }

        // 左侧人物立绘缩放
        private void LateUpdate()
        {
            try
            {
                float s = Plugin.PortraitScale.Value;
                var p = UnityEngine.Object.FindObjectOfType<SiNiSistar2.UI.Portrait>();
                if (p == null) return;
                var t = p.transform;
                int pid = p.GetInstanceID();
                if (pid != _portraitOrigId)
                {
                    _portraitOrigId = pid;
                    _portraitOrigScale = t.localScale;
                    var origRt = t.GetComponent<RectTransform>();
                    if (origRt != null)
                    {
                        _portraitOrigAnchorMin = origRt.anchorMin;
                        _portraitOrigAnchorMax = origRt.anchorMax;
                        _portraitOrigPivot = origRt.pivot;
                        _portraitOrigPos = origRt.anchoredPosition;
                    }
                    _portraitOrigCaptured = true;
                }
                if (!_portraitLogged)
                {
                    _portraitLogged = true;
                    string chain = t.name;
                    var q = t.parent;
                    for (int i = 0; q != null && i < 6; i++) { chain = q.name + "/" + chain; q = q.parent; }
                    var rt = t.GetComponent<RectTransform>();
                    var prt = t.parent != null ? t.parent.GetComponent<RectTransform>() : null;
                    Plugin.L.LogInfo("[Portrait] found chain=" + chain + " scale=" + t.localScale.x.ToString("0.00") +
                        " rect=" + (rt != null ? (rt.rect.width + "x" + rt.rect.height) : "none") +
                        " parentRect=" + (prt != null ? (prt.rect.width + "x" + prt.rect.height) : "none") +
                        " anchor=" + (rt != null ? (rt.anchorMin + "/" + rt.anchorMax) : "") +
                        " pivot=" + (rt != null ? rt.pivot.ToString() : "") +
                        " pos=" + (rt != null ? rt.anchoredPosition.ToString() : ""));
                }
                if (!Plugin.ShowPortrait.Value)
                {
                    if (t.localScale != _portraitOrigScale) t.localScale = _portraitOrigScale;
                    var rt0 = t.GetComponent<RectTransform>();
                    if (rt0 != null && _portraitOrigCaptured)
                    {
                        if (rt0.anchorMin != _portraitOrigAnchorMin) rt0.anchorMin = _portraitOrigAnchorMin;
                        if (rt0.anchorMax != _portraitOrigAnchorMax) rt0.anchorMax = _portraitOrigAnchorMax;
                        if (rt0.pivot != _portraitOrigPivot) rt0.pivot = _portraitOrigPivot;
                        if ((rt0.anchoredPosition - _portraitOrigPos).sqrMagnitude > 0.01f) rt0.anchoredPosition = _portraitOrigPos;
                    }
                    return;
                }
                if (Mathf.Abs(t.localScale.x - s) > 0.001f || Mathf.Abs(t.localScale.y - s) > 0.001f)
                {
                    t.localScale = new Vector3(s, s, 1f);
                }
                var rt2 = t.GetComponent<RectTransform>();
                var prt2 = t.parent != null ? t.parent.GetComponent<RectTransform>() : null;
                if (rt2 != null && prt2 != null)
                {
                    Vector2 want = new Vector2(prt2.rect.width * Plugin.PortraitX.Value, prt2.rect.height * Plugin.PortraitY.Value);
                    if (rt2.anchorMin.x != 0f || rt2.anchorMin.y != 0f) { rt2.anchorMin = Vector2.zero; rt2.anchorMax = Vector2.zero; }
                    if (rt2.pivot.x != 0f || rt2.pivot.y != 0f) rt2.pivot = Vector2.zero;
                    if ((rt2.anchoredPosition - want).sqrMagnitude > 0.01f) rt2.anchoredPosition = want;
                }
            }
            catch (Exception ex)
            {
                if (!_portraitErrLogged)
                {
                    _portraitErrLogged = true;
                    Plugin.L.LogWarning("[Portrait] scale " + ex.GetType().Name + " " + ex.Message);
                }
            }
        }

        // 后摇期间：动画进入收招阶段且玩家按移动/跳跃，直接取消近战动作
        // 动画事件走的是原生侧，Harmony 拦不到，所以每帧看动画状态 + 归一化时间
        private static void TryCancelRecovery()
        {
            try
            {
                var lelia = UnityEngine.Object.FindObjectOfType<Lelia>();
                if (lelia == null) return;
                var melee = lelia.Melee;
                if (melee == null) return;
                var anim = lelia.LeliaAnimation;
                if (anim == null) return;
                var st = anim.CurrentAnimState;
                bool inMelee = st == AnimState.Melee || st == AnimState.Melee_Fall || st == AnimState.Melee_Sit;
                if (!inMelee || !melee.IsAction)
                {
                    RecoveryState.Recovery = false;
                    return;
                }
                float nt = anim.GetNormalizedTime();
                bool recovery = RecoveryState.Recovery || nt >= 0.55f;
                if (!recovery) return;
                RecoveryState.Recovery = true;
                var inp = lelia.Input;
                if (inp == null) return;
                bool jump = inp.WasPressedThisFrameJump || inp.IsPressedJump;
                bool move = Mathf.Abs(inp.MoveValue) > 0.3f;
                if (jump || move)
                {
                    melee.CancelAction();
                    RecoveryState.Recovery = false;
                    RecoveryState.CancelCount++;
                    if (Plugin.DebugLog.Value)
                        Plugin.L.LogInfo("[Combat] cancel recovery #" + RecoveryState.CancelCount +
                            " nt=" + nt.ToString("0.00") + " jump=" + jump + " move=" + move);
                }
            }
            catch (Exception ex)
            {
                if (!_combatErrLogged)
                {
                    _combatErrLogged = true;
                    Plugin.L.LogWarning("[Combat] cancel failed " + ex.GetType().Name + " " + ex.Message);
                }
            }
        }

        private class Bar
        {
            public RawImage left, trail, mid, right;
            public float lastPct = 1f;
            public float ghostPct = 1f;
            public float flash;
        }

        private static Texture2D _tex;
        private static bool _texTried, _uiReady, _dumped;
        private static Canvas _canvas;
        private static readonly List<Bar> _bars = new List<Bar>();
        private static float _wellStart = 0.0968f, _wellEnd = 0.9032f;
        private static GUIStyle _num;
        private static int _numSize = -1;
        private static float _diagT;
        private static int _dEnemies, _dNoHp, _dOff, _dBehind, _dDrawn, _dThrow, _dOnGui;
        private static string _lastHpErr = "";
        private static int _errLogs;
        private static int _lastCur = -1, _lastMax = -1;

        private static string DataDir()
        {
            string d = Path.Combine(Paths.PluginPath, "EnemyHPBar");
            if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            return d;
        }

        private static void EnsureTexture()
        {
            if (_tex != null || _texTried) return;
            _texTried = true;
            try
            {
                string raw = Path.Combine(DataDir(), "bar256.raw");
                if (!File.Exists(raw)) { Plugin.L.LogWarning("[HPBar] missing " + raw); return; }
                byte[] bytes = File.ReadAllBytes(raw);
                int w = BitConverter.ToInt32(bytes, 0);
                int h = BitConverter.ToInt32(bytes, 4);
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
                var pix = new Color32[w * h];
                int off = 8;
                for (int i = 0; i < pix.Length; i++)
                {
                    pix[i] = new Color32(bytes[off], bytes[off + 1], bytes[off + 2], bytes[off + 3]);
                    off += 4;
                }
                t.SetPixels32(pix);
                t.Apply(false, false);
                t.wrapMode = TextureWrapMode.Clamp;
                t.filterMode = FilterMode.Bilinear;
                _tex = t;
                Plugin.L.LogInfo("[HPBar] texture loaded " + w + "x" + h);
            }
            catch (Exception ex)
            {
                Plugin.L.LogWarning("[HPBar] texture failed " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static RawImage NewImage()
        {
            var go = new GameObject("hpimg");
            go.transform.SetParent(_canvas.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            var img = go.AddComponent<RawImage>();
            img.enabled = false;
            if (_tex != null) img.texture = _tex;
            return img;
        }

        private static void EnsureUI()
        {
            if (_uiReady) return;
            try
            {
                var go = new GameObject("Sin2HPBarCanvas");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _canvas = go.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _canvas.sortingOrder = 5000;
                for (int i = 0; i < 16; i++)
                {
                    var b = new Bar();
                    b.left = NewImage();
                    b.trail = NewImage();
                    b.mid = NewImage();
                    b.right = NewImage();
                    _bars.Add(b);
                }
                _uiReady = true;
                Plugin.L.LogInfo("[HPBar] canvas ready, pool " + _bars.Count);
            }
            catch (Exception ex)
            {
                Plugin.L.LogWarning("[HPBar] canvas failed " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private class HpInfo
        {
            public int curOff = -1;
            public int maxOff = -1;
            public int hpObjOff = -1;
            public string summary = "";
        }

        private static readonly Dictionary<IntPtr, HpInfo> _infoCache = new Dictionary<IntPtr, HpInfo>();

        private static HpInfo Resolve(IntPtr obj)
        {
            IntPtr k0 = Native.il2cpp_object_get_class(obj);
            if (k0 == IntPtr.Zero) return null;
            HpInfo info;
            if (_infoCache.TryGetValue(k0, out info)) return info;

            info = new HpInfo();
            IntPtr k = k0;
            int depth = 0;
            while (k != IntPtr.Zero && depth < 6)
            {
                IntPtr it = IntPtr.Zero;
                int n = 0;
                while (n++ < 400)
                {
                    IntPtr f = Native.il2cpp_class_get_fields(k, ref it);
                    if (f == IntPtr.Zero) break;
                    string fn = (Marshal.PtrToStringAnsi(Native.il2cpp_field_get_name(f)) ?? "").ToLowerInvariant();
                    string tn = Marshal.PtrToStringAnsi(Native.il2cpp_type_get_name(Native.il2cpp_field_get_type(f))) ?? "";
                    int off = Native.il2cpp_field_get_offset(f);
                    if (info.curOff < 0 && fn.Contains("currenthp")) info.curOff = off;
                    else if (info.curOff < 0 && (fn == "hp" || fn == "m_hp")) info.curOff = off;
                    if (info.maxOff < 0 && fn.Contains("maxhp")) info.maxOff = off;
                    if (info.hpObjOff < 0 && !tn.StartsWith("System.") && tn.Contains("HP")) info.hpObjOff = off;
                }
                k = Native.il2cpp_class_get_parent(k);
                depth++;
            }
            info.summary = "cur=" + info.curOff + " max=" + info.maxOff + " hpObj=" + info.hpObjOff;
            _infoCache[k0] = info;
            Plugin.L.LogInfo("[HPBar] hp fields " + ClassName(obj) + " -> " + info.summary);
            return info;
        }

        private static bool TryGetHp(IntPtr p, out int cur, out int max)
        {
            cur = 0; max = 0;
            var info = Resolve(p);
            if (info == null) { _lastHpErr = "no class"; return false; }
            if (info.hpObjOff >= 0)
            {
                IntPtr hpObj = Marshal.ReadIntPtr(p, info.hpObjOff);
                if (hpObj != IntPtr.Zero)
                {
                    try
                    {
                        var hp = new HP(hpObj);
                        int c = hp.Current, m = hp.Max;
                        if (m > 0 && c >= 0) { cur = c; max = m; return true; }
                    }
                    catch (Exception ex) { _lastHpErr = ex.GetType().Name; }
                }
            }
            if (info.curOff >= 0 && info.maxOff >= 0)
            {
                int c = Marshal.ReadInt32(p, info.curOff);
                int m = Marshal.ReadInt32(p, info.maxOff);
                if (m > 0 && c >= 0 && c <= m * 100) { cur = c; max = m; return true; }
            }
            _lastHpErr = "no hp " + info.summary;
            return false;
        }

        private static string ClassName(IntPtr obj)
        {
            IntPtr k = Native.il2cpp_object_get_class(obj);
            if (k == IntPtr.Zero) return "?";
            string ns = Marshal.PtrToStringAnsi(Native.il2cpp_class_get_namespace(k));
            string nm = Marshal.PtrToStringAnsi(Native.il2cpp_class_get_name(k));
            return string.IsNullOrEmpty(ns) ? nm : ns + "." + nm;
        }

        private static void DumpOnce(EnemyObject e)
        {
            if (_dumped) return;
            _dumped = true;
            try
            {
                // 几何诊断：屏幕/相机尺寸 + 各精灵包围盒与投影，用来核对条高
                try
                {
                    var cam = Camera.main;
                    Plugin.L.LogInfo("[geo] Screen=" + Screen.width + "x" + Screen.height +
                        " camPx=" + (cam == null ? -1 : cam.pixelWidth) + "x" + (cam == null ? -1 : cam.pixelHeight) +
                        " pos=" + e.transform.position.ToString());
                    var srs = e.GetComponentsInChildren<SpriteRenderer>();
                    if (srs != null)
                    {
                        for (int i = 0; i < srs.Length && i < 16; i++)
                        {
                            var s = srs[i];
                            if (s == null) continue;
                            var b = s.bounds;
                            var top = cam == null ? Vector3.zero : cam.WorldToScreenPoint(b.center + Vector3.up * b.extents.y);
                            var c = cam == null ? Vector3.zero : cam.WorldToScreenPoint(b.center);
                            string sn = "";
                            try { sn = s.sprite == null ? "null" : s.sprite.name; } catch { }
                            Plugin.L.LogInfo("[geo] " + (i + 1) + " " + sn + " en=" + s.enabled + " a=" + s.color.a.ToString("0.00") +
                                " size=" + b.size.x.ToString("0.0") + "x" + b.size.y.ToString("0.0") +
                                " ctrY=" + b.center.y.ToString("0.00") + " topScr=" + top.y.ToString("0") + " ctrScr=" + c.y.ToString("0"));
                            try
                            {
                                if (s.sprite != null)
                                {
                                    var vs = s.sprite.vertices;
                                    if (vs != null && vs.Length > 0)
                                    {
                                        float mn = float.MaxValue, mx = float.MinValue;
                                        for (int vi = 0; vi < vs.Length; vi++) { if (vs[vi].y < mn) mn = vs[vi].y; if (vs[vi].y > mx) mx = vs[vi].y; }
                                        var wTop = s.transform.TransformPoint(new Vector3(0f, mx, 0f));
                                        var wBot = s.transform.TransformPoint(new Vector3(0f, mn, 0f));
                                        var pT = cam == null ? Vector3.zero : cam.WorldToScreenPoint(wTop);
                                        var pB = cam == null ? Vector3.zero : cam.WorldToScreenPoint(wBot);
                                        Plugin.L.LogInfo("[geo]    verts=" + vs.Length + " localY=" + mn.ToString("0.00") + ".." + mx.ToString("0.00") +
                                            " meshTopScr=" + pT.y.ToString("0") + " meshBotScr=" + pB.y.ToString("0"));
                                    }
                                }
                            }
                            catch (Exception ex2) { Plugin.L.LogInfo("[geo]    verts fail " + ex2.GetType().Name); }
                        }
                    }
                    try
                    {
                        var cols = e.GetComponentsInChildren<Collider2D>();
                        if (cols != null)
                        {
                            for (int ci = 0; ci < cols.Length && ci < 8; ci++)
                            {
                                var co = cols[ci];
                                if (co == null) continue;
                                var cb = co.bounds;
                                var pT = cam == null ? Vector3.zero : cam.WorldToScreenPoint(cb.center + Vector3.up * cb.extents.y);
                                Plugin.L.LogInfo("[geo] collider " + (ci + 1) + " " + co.GetType().Name + " trig=" + co.isTrigger +
                                    " size=" + cb.size.x.ToString("0.00") + "x" + cb.size.y.ToString("0.00") +
                                    " topScr=" + pT.y.ToString("0"));
                            }
                        }
                    }
                    catch { }
                }
                catch (Exception ex) { Plugin.L.LogWarning("[geo] fail " + ex.GetType().Name + " " + ex.Message); }
                var comps = e.gameObject.GetComponents<MonoBehaviour>();
                Plugin.L.LogInfo("[dump] enemy=" + ClassName(e.Pointer) + " comps=" + (comps == null ? 0 : comps.Length));
                if (comps == null) return;
                for (int ci = 0; ci < comps.Length && ci < 24; ci++)
                {
                    var c = comps[ci];
                    if (c == null) continue;
                    IntPtr cp = c.Pointer;
                    IntPtr k = Native.il2cpp_object_get_class(cp);
                    if (k == IntPtr.Zero) continue;
                    string ns = Marshal.PtrToStringAnsi(Native.il2cpp_class_get_namespace(k));
                    string nm = Marshal.PtrToStringAnsi(Native.il2cpp_class_get_name(k));
                    Plugin.L.LogInfo("[dump] - comp " + (string.IsNullOrEmpty(ns) ? nm : ns + "." + nm));
                    IntPtr it = IntPtr.Zero;
                    int n = 0;
                    while (n++ < 60)
                    {
                        IntPtr f = Native.il2cpp_class_get_fields(k, ref it);
                        if (f == IntPtr.Zero) break;
                        string fn = Marshal.PtrToStringAnsi(Native.il2cpp_field_get_name(f));
                        string tn = Marshal.PtrToStringAnsi(Native.il2cpp_type_get_name(Native.il2cpp_field_get_type(f))) ?? "";
                        string l = (fn ?? "").ToLowerInvariant();
                        if (!(l.Contains("hp") || l.Contains("damage") || tn.Contains("HP"))) continue;
                        int off = Native.il2cpp_field_get_offset(f);
                        string v = "";
                        try
                        {
                            if (tn == "System.Int32" || tn == "System.Single") v = " raw=" + Marshal.ReadInt32(cp, off);
                            else if (!tn.StartsWith("System.")) v = " ptr=" + Marshal.ReadIntPtr(cp, off).ToString("X");
                        }
                        catch { v = " ?"; }
                        Plugin.L.LogInfo("[dump]     " + fn + " : " + tn + " @" + off + v);
                    }
                }
            }
            catch (Exception ex) { Plugin.L.LogWarning("[dump] fail " + ex.GetType().Name + " " + ex.Message); }
        }

        private static readonly Dictionary<int, SpriteRenderer[]> _sprCache = new Dictionary<int, SpriteRenderer[]>();

        private static SpriteRenderer[] GetSprites(EnemyObject e)
        {
            try
            {
                int id = e.GetInstanceID();
                SpriteRenderer[] arr;
                if (!_sprCache.TryGetValue(id, out arr))
                {
                    try { arr = e.GetComponentsInChildren<SpriteRenderer>(); } catch { arr = null; }
                    _sprCache[id] = arr;
                }
                return arr;
            }
            catch { return null; }
        }

        // Screen-space anchor: Unity screen y grows upwards, so the bigger y of the
        // two projected bound ends is the visual top. Anchor sits just above it.
        private static bool AnchorScreen(EnemyObject e, Camera cam, out Vector3 sp)
        {
            sp = Vector3.zero;
            var arr = GetSprites(e);
            if (arr == null || arr.Length == 0) return false;
            // 用精灵自己的网格顶点估算真实轮廓（避开贴图透明边），无顶点时退回包围盒
            int cnt = 0;
            float[] heights = new float[arr.Length];
            for (int i = 0; i < arr.Length; i++)
            {
                var s = arr[i];
                if (s == null || !s.enabled) continue;
                if (s.color.a < 0.05f) continue;
                float hh;
                if (!TrySpriteLocalBox(s, out hh)) continue;
                heights[cnt++] = hh;
            }
            if (cnt == 0) return false;
            var sorted = new float[cnt];
            Array.Copy(heights, sorted, cnt);
            Array.Sort(sorted);
            float med = sorted[cnt / 2];
            float lo = med * 0.45f, hi = med * 1.9f;

            float topY = float.MinValue;
            float cx = 0f;
            int n = 0;
            float bestArea = -1f;
            for (int i = 0; i < arr.Length; i++)
            {
                var s = arr[i];
                if (s == null || !s.enabled) continue;
                if (s.color.a < 0.05f) continue;
                Vector3 wTop, wCenter;
                float area;
                if (!SpriteWorldAnchor(s, out wTop, out wCenter, out area)) continue;
                if (area < 0.0001f) continue;
                var pT = cam.WorldToScreenPoint(wTop);
                var pC = cam.WorldToScreenPoint(wCenter);
                if (pT.z < 0f || pC.z < 0f) continue;
                float t = pT.y;
                if (t > topY) topY = t;
                if (area > bestArea) { bestArea = area; cx = pC.x; }
                n++;
            }
            if (n == 0) return false;
            sp = new Vector3(cx, topY + 2f + Plugin.AnchorPixelOffset.Value, 1f);
            return true;
        }

        // 精灵本地空间轮廓（网格顶点）→ 本地高/宽；没顶点就用 bounds 尺寸
        private static bool TrySpriteLocalBox(SpriteRenderer s, out float height)
        {
            height = 0f;
            try
            {
                if (s.sprite != null)
                {
                    var vs = s.sprite.vertices;
                    if (vs != null && vs.Length > 0)
                    {
                        float mn = float.MaxValue, mx = float.MinValue;
                        for (int vi = 0; vi < vs.Length; vi++) { if (vs[vi].y < mn) mn = vs[vi].y; if (vs[vi].y > mx) mx = vs[vi].y; }
                        height = mx - mn;
                        return height > 0.001f;
                    }
                }
            }
            catch { }
            var b = s.bounds;
            height = b.size.y;
            return height > 0.001f;
        }

        // 精灵世界空间轮廓顶点 + 中心 + 近似面积（用于挑主身体）
        private static bool SpriteWorldAnchor(SpriteRenderer s, out Vector3 wTop, out Vector3 wCenter, out float area)
        {
            wTop = Vector3.zero; wCenter = Vector3.zero; area = 0f;
            try
            {
                if (s.sprite != null)
                {
                    var vs = s.sprite.vertices;
                    if (vs != null && vs.Length > 0)
                    {
                        float mnX = float.MaxValue, mxX = float.MinValue, mnY = float.MaxValue, mxY = float.MinValue;
                        for (int vi = 0; vi < vs.Length; vi++)
                        {
                            var v = vs[vi];
                            if (v.x < mnX) mnX = v.x; if (v.x > mxX) mxX = v.x;
                            if (v.y < mnY) mnY = v.y; if (v.y > mxY) mxY = v.y;
                        }
                        var tf = s.transform;
                        wTop = tf.TransformPoint(new Vector3((mnX + mxX) * 0.5f, mxY, 0f));
                        wCenter = tf.TransformPoint(new Vector3((mnX + mxX) * 0.5f, (mnY + mxY) * 0.5f, 0f));
                        float sx = Mathf.Abs(tf.lossyScale.x), sy = Mathf.Abs(tf.lossyScale.y);
                        area = (mxX - mnX) * (mxY - mnY) * sx * sy;
                        return area > 0.0001f;
                    }
                }
            }
            catch { }
            var b = s.bounds;
            if (b.size.x <= 0.001f || b.size.y <= 0.001f) return false;
            wTop = b.center + Vector3.up * b.extents.y;
            wCenter = b.center;
            area = b.size.x * b.size.y;
            return area > 0.0001f;
        }

        private static float ScaleFor(float dist)
        {
            float s = Plugin.BarScale.Value;
            if (!Plugin.DistanceScale.Value) return s;
            float a = Plugin.ScaleNear.Value, b = Plugin.ScaleFar.Value;
            if (b <= a) return s;
            float t = Mathf.Clamp01((dist - a) / (b - a));
            return s * Mathf.Lerp(1f, Plugin.MinScale.Value, t);
        }

        private static void SetImg(RawImage img, float x, float yBottom, float w, float h, float u0, float u1, Color col)
        {
            if (w <= 0.5f || h <= 0.5f) { img.enabled = false; return; }
            img.enabled = true;
            if (img.texture == null) img.texture = _tex;
            var rt = img.rectTransform;
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, yBottom);
            img.uvRect = new Rect(u0, 0f, Mathf.Max(0.0001f, u1 - u0), 1f);
            img.color = col;
        }

        private static void HideBar(Bar b)
        {
            b.left.enabled = false;
            b.trail.enabled = false;
            b.mid.enabled = false;
            b.right.enabled = false;
        }

        private static void DrawBar(Bar b, float x, float yBottom, float w, float h, float pct, float dt)
        {
            if (pct < b.lastPct - 0.001f) b.flash = 0.14f;
            if (pct < b.lastPct) b.ghostPct = Mathf.Min(b.ghostPct, b.lastPct);
            b.lastPct = pct;
            if (b.ghostPct > pct)
            {
                b.ghostPct -= dt * 1.6f;
                if (b.ghostPct < pct) b.ghostPct = pct;
            }
            if (b.flash > 0f) b.flash -= dt;

            float cut = _wellStart + (_wellEnd - _wellStart) * pct;
            float ghost = _wellStart + (_wellEnd - _wellStart) * Mathf.Max(pct, b.ghostPct);
            float ghostEnd = ghost > cut + 0.0005f ? ghost : 0f;

            float lw = w * cut;
            Color fill = b.flash > 0f ? new Color(1f, 0.85f, 0.75f, 1f) : Color.white;
            Color trailCol = new Color(0.72f, 0.16f, 0.14f, 0.85f);
            Color dim = new Color(0.34f, 0.33f, 0.36f, 1f);

            SetImg(b.left, x, yBottom, lw, h, 0f, cut, fill);
            if (ghostEnd > 0f)
            {
                SetImg(b.trail, x + lw, yBottom, w * (ghostEnd - cut), h, cut, ghostEnd, trailCol);
                SetImg(b.mid, x + w * ghostEnd, yBottom, w * (_wellEnd - ghostEnd), h, ghostEnd, _wellEnd, dim);
            }
            else
            {
                b.trail.enabled = false;
                SetImg(b.mid, x + lw, yBottom, w * (_wellEnd - cut), h, cut, _wellEnd, dim);
            }
            SetImg(b.right, x + w * _wellEnd, yBottom, w * (1f - _wellEnd), h, _wellEnd, 1f, Color.white);
        }

        void Update()
        {
            try
            {
                EnsureTexture();
                EnsureUI();
                _settingsT += Time.unscaledDeltaTime;
                if (_settingsT > 0.5f) { _settingsT = 0f; TryInjectSettings(); }
                if (Plugin.CancelRecovery.Value) TryCancelRecovery();
                if (!_uiReady || _tex == null) return;
                if (!Plugin.ShowBars.Value) { foreach (var bb in _bars) HideBar(bb); return; }
                var cam = Camera.main;
                if (cam == null) { foreach (var bb in _bars) HideBar(bb); return; }

                var arr = UnityEngine.Object.FindObjectsOfType<EnemyObject>();
                _dEnemies = arr.Length;
                float dt = Time.unscaledDeltaTime;

                int used = 0;
                for (int i = 0; i < arr.Length && used < _bars.Count; i++)
                {
                    var e = arr[i];
                    if (e == null) continue;
                    try
                    {
                        if (!_dumped) DumpOnce(e);
                        int cur, max;
                        if (!TryGetHp(e.Pointer, out cur, out max))
                        {
                            _dNoHp++;
                            if (_errLogs < 6)
                            {
                                _errLogs++;
                                Plugin.L.LogInfo("[enemy] " + ClassName(e.Pointer) + " err=" + _lastHpErr);
                            }
                            continue;
                        }
                        // 打空后怪物进入死亡/擦除阶段（对象还活着一会儿），别把 0/0 的血条留在场上
                        if (cur <= 0 || max <= 0) continue;
                        float pct = Mathf.Clamp01(cur / (float)max);
                        if (Plugin.HideFull.Value && pct >= 0.999f) continue;
                        float dist = Vector3.Distance(cam.transform.position, e.transform.position);
                        if (dist > Plugin.MaxDist.Value) { _dThrow++; continue; }
                        Vector3 sp;
                        if (!AnchorScreen(e, cam, out sp)) sp = cam.WorldToScreenPoint(e.transform.position + Vector3.up * Plugin.HeightOffset.Value);
                        if (sp.z < 0f) { _dBehind++; continue; }
                        bool offscreen = sp.x < 0f || sp.y < 8f || sp.x > Screen.width || sp.y > Screen.height;
                        if (offscreen && Plugin.Offscreen.Value == OffscreenMode.Off) { _dOff++; continue; }

                        float sc = ScaleFor(dist);
                        float w = 150f * sc;
                        float h = w * (_tex.height / (float)_tex.width);
                        float x = sp.x - w * 0.5f;
                        float yb = sp.y + 2f;
                        if (yb > Screen.height - h - 4f) yb = Screen.height - h - 4f;
                        if (yb < 4f) yb = 4f;
                        if (offscreen)
                        {
                            x = Mathf.Clamp(x, 4f, Screen.width - w - 4f);
                        }
                        DrawBar(_bars[used], x, yb, w, h, pct, dt);
                        used++;
                        _dDrawn++;
                        if (_lastCur < 0 && i == 0) { _lastCur = cur; _lastMax = max; }
                    }
                    catch (Exception ex)
                    {
                        _dThrow++;
                        if (_errLogs < 6) { _errLogs++; Plugin.L.LogInfo("[ex] " + ClassName(e.Pointer) + " " + ex.GetType().Name + " " + ex.Message); }
                    }
                }
                for (int i = used; i < _bars.Count; i++) HideBar(_bars[i]);
                _lastCur = -1; _lastMax = -1;

                if (Plugin.DebugLog.Value)
                {
                    _diagT += dt;
                    if (_diagT >= 2f)
                    {
                        _diagT = 0f;
                        Plugin.L.LogInfo("[diag] enemies=" + _dEnemies + " noHp=" + _dNoHp + " offscreen=" + _dOff + " behind=" + _dBehind + " thrown=" + _dThrow + " bars=" + used);
                        _dNoHp = 0; _dOff = 0; _dBehind = 0; _dThrow = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.L.LogWarning("[HPBar] update " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static void EnsureNumStyle()
        {
            int fs = Mathf.Max(9, Mathf.RoundToInt(12 * Plugin.BarScale.Value));
            if (_num == null || _numSize != fs)
            {
                _numSize = fs;
                _num = new GUIStyle();
                _num.fontSize = fs;
                _num.alignment = TextAnchor.UpperCenter;
                _num.normal.textColor = new Color(0.95f, 0.9f, 0.82f, 0.95f);
            }
        }

        void OnGUI()
        {
            try
            {
                _dOnGui++;
                if (_dOnGui <= 2) Plugin.L.LogInfo("[HPBar] OnGUI " + _dOnGui);
                if (!Plugin.ShowBars.Value || !Plugin.ShowNumber.Value) return;
                var cam = Camera.main;
                if (cam == null) return;
                EnsureNumStyle();
                var arr = UnityEngine.Object.FindObjectsOfType<EnemyObject>();
                for (int i = 0; i < arr.Length; i++)
                {
                    var e = arr[i];
                    if (e == null) continue;
                    int cur, max;
                    if (!TryGetHp(e.Pointer, out cur, out max)) continue;
                    if (cur <= 0 || max <= 0) continue;
                    float pct = Mathf.Clamp01(cur / (float)max);
                    if (Plugin.HideFull.Value && pct >= 0.999f) continue;
                    Vector3 sp;
                    if (!AnchorScreen(e, cam, out sp)) sp = cam.WorldToScreenPoint(e.transform.position + Vector3.up * Plugin.HeightOffset.Value);
                    if (sp.z < 0f) continue;
                    if (sp.x < 0f || sp.y < 0f || sp.x > Screen.width || sp.y > Screen.height) continue;
                    float sc = ScaleFor(Vector3.Distance(cam.transform.position, e.transform.position));
                    float w = 150f * sc;
                    GUI.Label(new Rect(sp.x - w * 0.5f, Screen.height - sp.y + 2f, w, 18f), cur + "/" + max, _num);
                }
            }
            catch { }
        }
    }

    internal static class Native
    {
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_object_get_class(IntPtr obj);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_class_get_fields(IntPtr klass, ref IntPtr iter);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_field_get_name(IntPtr field);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_field_get_type(IntPtr field);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int il2cpp_field_get_offset(IntPtr field);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_type_get_name(IntPtr type);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_class_get_name(IntPtr klass);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_class_get_namespace(IntPtr klass);
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr il2cpp_class_get_parent(IntPtr klass);
    }
}
