using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KK_GlossyWhenPhysical
{
    [BepInPlugin(GUID, Name, Version)]
    [BepInProcess(KoikatuAPI.GameProcessName)]
#if KK
    [BepInProcess(KoikatuAPI.GameProcessNameSteam)]
#endif
    public class GlossyWhenPhysical : BaseUnityPlugin
    {
        public const string GUID = "koik.glossywhenphysical";
        public const string Name = "GlossyWhenPhysical";
        public const string Version = "1.0.0";


        #region Config


        public static ConfigEntry<float> GlossCeiling;


        #endregion


        private static GlossyWhenPhysical _instance;

        private readonly List<Gloss> _glossList = [];
        private const float OneThird = 1f / 3f;
        private const float TwoThirds = 2f / 3f;
        private const float OneSixth = 1f / 6f;

        private HFlag _hFlag;
        private bool _isIdle;
        private float _animMultiplier;
        private float _excPadding;

        private void Awake()
        {
            _instance = this;

            GlossCeiling = Config.Bind("", "GlossCeiling", 0.8f,
                new ConfigDescription("", new AcceptableValueRange<float>(0.5f, 1f),
                new ConfigurationManagerAttributes { Order = 100, ShowRangeAsPercent = false }));
            
            SceneManager.sceneUnloaded += OnSceneUnloaded;

            Harmony.CreateAndPatchAll(typeof(GlossyWhenPhysical));

            // Wait until HScene.
            enabled = false;
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            // Extra excitement padding that accumulates during active animations
            // and depletes during idle ones
            var padding = _excPadding;
            var biasedDt = _animMultiplier * dt;

            if (_isIdle)
            {
                padding -= dt * (1f / (60f * 12f));

                if (padding < -OneSixth)
                    padding = -OneSixth;
            }
            else
            {
                padding += biasedDt * (1f / (60f * 6f));

                if (padding > TwoThirds)
                    padding = TwoThirds;
            }

            var excitement = Mathf.Clamp01(padding + _hFlag.gaugeFemale * 0.01f) * 0.5f;

            var step = biasedDt *  (1f / (60f * 3f));

            foreach (var gloss in _glossList)
            {
                gloss.Update(excitement, step);
            }

            _excPadding = padding;
        }


        private void OnAnimReload(HSceneProc hSceneProc)
        {
            if (hSceneProc.flags == null || hSceneProc.lstFemale == null)
            {
                enabled = false;
                return;
            }

            enabled = true;
            _hFlag = hSceneProc.flags;


            if (_glossList.Count > 0) return;

            foreach (var chara in hSceneProc.lstFemale)
            {
                _glossList.Add(new Gloss(chara));
            }
        }

        private void OnAnimStateChange(string name)
        {
            if (name.Contains("Idle") && !name.EndsWith("_Idle", StringComparison.Ordinal))
            {
                _isIdle = true;
                _animMultiplier = 1f;
            }
            else
            {
                _isIdle = false;

                if (name.Contains("Strong") || name.Contains("OLoop"))
                {
                    _animMultiplier = 1f + TwoThirds;
                }
                else
                    _animMultiplier = 1f;
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (_hFlag != null) return;

            enabled = false;
            _excPadding = 0f;
            _glossList.Clear();

        }


        [HarmonyPostfix]
        [HarmonyPatch(typeof(HSceneProc), nameof(HSceneProc.ChangeAnimator))]
        public static void HSceneProc_ChangeAnimator_Postfix(HSceneProc __instance)
        {
            _instance.OnAnimReload(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(HActionBase), nameof(HActionBase.SetPlay))]
        public static void HActionBase_SetPlay_Postfix(string _nextAnimation)
        {
            _instance.OnAnimStateChange(_nextAnimation);
        }


        private class Gloss
        {
            internal Gloss(ChaControl chara)
            {
                if (chara == null || chara.customMatFace == null || chara.customMatBody == null) return;

                this.chara = chara;

                var faceStart = chara.customMatFace.GetFloat("_Glossiness");
                var bodyStart = chara.customMatBody.GetFloat("_Glossiness");

                var ceil = GlossCeiling.Value;

                if (faceStart < ceil)
                {
                    enableFace = true;

                    this.faceStart = this.faceCurr = faceStart;
                    faceRange = ceil - faceStart;
                }
                if (bodyStart < ceil)
                {
                    enableBody = true;

                    this.bodyStart = this.bodyCurr = bodyStart;
                    bodyRange = ceil - faceStart;
                }
                ceiling = ceil;
                enable = enableFace || enableBody;
            }

            internal void Update(float excitement, float step)
            {
                if (!enable) return;

                var state = chara.animBody.GetCurrentAnimatorStateInfo(0);
                // (0..0.5)
                var speed = (state.speedMultiplier - 1f) * (0.5f * 0.5f);
                var target = SmoothStepN(excitement + speed);

                if (enableFace)
                {
                    var curr = faceCurr;

                    //var target = Mathf.SmoothStep(faceStart, ceiling, excitement + speed);
                    var stepF = 1f - (target * (curr < target ? TwoThirds : OneThird));
                    var valueN = Mathf.MoveTowards(curr, target, step * stepF);

                    chara.customMatFace.SetFloat("_Glossiness", faceStart + valueN * faceRange);

                    faceCurr = valueN;
                }
                if (enableBody)
                {
                    var curr = bodyCurr;


                    var stepF = 1f - (target * (curr < target ? TwoThirds : OneThird));
                    var valueN = Mathf.MoveTowards(curr, target, step * stepF);

                    //var bodyTarget = Mathf.SmoothStep(bodyStart, ceiling, excitement + speed);

                    //var bodyNew = Mathf.MoveTowards(bodyCurr, bodyTarget, step * faceRange);

                    chara.customMatBody.SetFloat("_Glossiness", bodyStart + valueN * bodyRange);

                    bodyCurr = valueN;
                }
            }

            internal void Reset()
            {
                if (chara == null) return;

                if (chara.customMatFace != null)
                    chara.customMatFace.SetFloat("_Glossiness", faceStart);

                if (chara.customMatBody != null)
                    chara.customMatBody.SetFloat("_Glossiness", bodyStart);
            }
            float SmoothStepN(float t) => t * t * (3f - 2f * t);

            private readonly bool enable;
            private readonly bool enableFace;
            private readonly bool enableBody;

            private readonly ChaControl chara;
            private readonly float bodyStart;
            private readonly float faceStart;
            private readonly float ceiling;
            private readonly float bodyRange;
            private readonly float faceRange;
            private float bodyCurr;
            private float faceCurr;
        }
    }
}
