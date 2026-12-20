using KKABMX.Core;
using KKAPI;
using KKAPI.Chara;
using KKAPI.MainGame;
using KKAPI.Studio;
using KKAPI.Utilities;
using Manager;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using static AniMorph.AniMorphPlugin;
using static LBUtils.LBUtilsPlugin;

#if VR
using KK.RootMotion.FinalIK;
#else
using RootMotion.FinalIK;
#endif

namespace AniMorph
{
    [DefaultExecutionOrder(12200)]
    internal class AniMorphCharaController : CharaCustomFunctionController
    {
        public AniMorphEffector BoneEffector => boneEffector;
        private static readonly List<AniMorphCharaController> _instances = [];

        private AniMorphEffector boneEffector;

#if DEBUG
        private Vector3 _devRotEuler = new Vector3(0f, 180f, 0f);
        private Vector3 _devRotOnceEuler = new Vector3(0f, 360f, 0f);
        private Vector3 _devRotBackForthEuler = new Vector3(0f, 60f, 0f);
        private float _devRotOnceRate = 0.5f;

        private ActionType _actionType;

        //public bool DevRotate
        //{
        //    get => _verbotenRotate;
        //    set
        //    {
        //        if (value)
        //        {
        //            DevRotateOnce = false;
        //        }
        //        _verbotenRotate = value;
        //    }
        //}
        public bool DevRotateOnce
        {
            get;
            set
            {
                if (value && field) return;

                if (value)
                {
                    //DevRotate = false;
                    _verbotenRotateAmount = 0f;
                    _verbotenStartRot = ChaControl.transform.rotation;
                }
                field = value;
            }
        }

        public bool DevRotateBackForth
        {
            get;
            set
            {
                if (value && field) return;

                if (value)
                {
                    _verbotenRotateAmount = 0f;
                    _verbotenStartRot = ChaControl.transform.rotation;
                }
                else
                {
                    ChaControl.transform.rotation = _verbotenStartRot;
                }
                field = value;
            }
        }

        private bool DevFollow
        {
            get;
            set  
            {
                if (value && field) return;

                _prevPosition = _bust.position; 
                _prevRotation = _bust.rotation;

                field = value;
            }
        }

        private Transform _bust;
        private Transform _camera;
        private Vector3 _prevPosition;
        private Quaternion _prevRotation;

        //private bool _verbotenRotate;
        private float _verbotenRotateAmount;
        private Quaternion _verbotenStartRot = Quaternion.identity;

        private Smoothing DevSmoothing {  get; set; }
        private enum Smoothing
        {
            Linear,
            Sq,
            Smooth,
            Smoother,
            Sine
        }
#endif

        protected override void Awake()
        {
            base.Awake();
            _instances.Add(this);
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            _instances.Remove(this);
        }

        private void OnDisable()
        {
            boneEffector?.OnDisable();
        }


        private bool IsProperScene(out Scn scene)
        {
            var setting = EnableScene.Value;

            var actScene =
#if KK
                Manager.Game.Instance.actScene;
#else
                ActionScene.instance;
#endif
            if ((setting & Scn.Adv) != 0 && actScene != null && actScene.AdvScene != null && actScene.AdvScene.isActiveAndEnabled)
            {
                scene = Scn.Adv;
                return true;
            }

            if ((setting & Scn.Talk) != 0
#if KK
                && IsSceneLoaded("Talk"))
#elif KKS
                && TalkScene.isPaly)
#endif
            {
                scene = Scn.Talk;
                return true;
            }

            if ((setting & Scn.HScene) != 0 && IsSceneLoaded("HProc"))
            {
                scene = Scn.HScene;
                return true;
            }
            scene = Scn.None;
            return false;
        }

        internal void HandleEnable(bool forceStart = false)
        {
            var setting = AniMorphPlugin.EnableSex.Value;

            var wasEnabled = enabled;

            // Enable if chara is male and male setting is selected, same for female.
            enabled = 
                (ChaControl.sex == 0 && (setting & AniMorphPlugin.Sex.Male) != 0) 
                || 
                (ChaControl.sex == 1 && (setting & AniMorphPlugin.Sex.Female) != 0);

            var boneController = ChaControl.GetComponent<BoneController>();
            if (boneController == null)
            {
                throw new Exception($"No ABMX BoneController on {ChaControl.name}");
            }


            if (forceStart || wasEnabled != enabled)
            {
                StopAllCoroutines();

                if (enabled)
                {
                    if (forceStart) RemoveBoneEffector();

                    if (boneEffector == null)
                    {
                        StartCoroutine(StartCo(boneController));
                    }
                }
                else
                {
                    RemoveBoneEffector();
                }
            }



            void RemoveBoneEffector()
            {
                if (boneEffector == null) return;

                boneController.RemoveBoneEffect(boneEffector);
                boneEffector = null;
                boneController.NeedsBaselineUpdate = true;
            }

        }

        private Quaternion ratRotation = Quaternion.Euler(0f, 10f, 0f);
        private bool rotateRat;
        private Transform rat;
        private Transform alpha;
        private Transform omega;
        private void SpawnRat()
        {
            if (rat == null)
            {
                rat = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                rat.gameObject.name = "Rat";
                rat.position = new Vector3(3f, 0f, 0f);
            }
            if (omega == null)
            {
                omega = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                omega.gameObject.name = "Omega";
                omega.position = new Vector3(1.5f, 0f, 0f);
            }
            if (alpha == null)
            {
                alpha = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                alpha.gameObject.name = "Alpha";
                alpha.position = new Vector3(0, 0f, 0f);
            }
            omega.parent = alpha;
            rat.parent = omega;

            var db = omega.gameObject.AddComponent<DynamicBone>();
            db.m_Root = omega;
            // lul
            db.m_notRolls = [];
            db.SetupParticles();
        }

        private IEnumerator StartCo(BoneController boneController)
        {
            // Wait for loading-scene-lag to avoid delta time spikes and chara teleportation.
            // Requires atleast a frame wait because we are ahead of ABMX init, 3 for a better measurement.
            var count = 3;
            var endOfFrame = CoroutineUtils.WaitForEndOfFrame;
            FullBodyBipedIK fbbik;

            while (count-- > 0 || IsLagSpike || ChaControl.objAnim == null || !TryGetFBBIK(ChaControl.objAnim, out fbbik))
            {
#if DEBUG
                AniMorphPlugin.Logger.LogDebug($"StartCo:deltaTime[{Time.deltaTime:F3}]");
#endif
                yield return endOfFrame;
            }
            boneEffector = new AniMorphEffector(ChaControl, fbbik);
            boneController.AddBoneEffect(boneEffector);


            static bool TryGetFBBIK(GameObject gameObject, out FullBodyBipedIK fbbik)
            {
                fbbik = gameObject.GetComponent<FullBodyBipedIK>();
                return fbbik != null;
            }
        }

        private float _devMoveRadius = 1f / 3f;
        private float _devMoveSpeed = 2.5f;
        private Vector3 _devMove = new(1f, 1f / 3f, 1f / 3f);

        private Vector3 _devMoveStartPos;
        private float _devMoveAngle = 0f;   
        private bool DevMove
        {
            get;
            set
            {
                if (value && field) return;

                if (value)
                {
                    _devMoveStartPos = transform.position;
                }
                else
                {
                    transform.position = _devMoveStartPos;
                }

                field = value;
            }
        }

#if DEBUG
        protected override void Update()
        {
            base.Update();
            //if (DevRotate) ChaControl.transform.rotation *= Quaternion.Euler(_devRotEuler * Time.deltaTime);

            if (Input.GetKeyDown(KeyCode.U))
            {
                if (_actionType == ActionType.RotOnce)
                {
                    DevRotateOnce = true;
                }
                else if (_actionType == ActionType.RotBackForth)
                {
                    DevRotateBackForth = true;
                }
                else if (_actionType == ActionType.PosMove)
                {
                    DevMove = true;
                }
            }

            if (DevRotateOnce)
            {
                _verbotenRotateAmount += Time.deltaTime * _devRotOnceRate;

                if (_verbotenRotateAmount >= 1f)
                {
                    ChaControl.transform.rotation = _verbotenStartRot;
                    DevRotateOnce = false;
                }
                else
                {
                    var t = _verbotenRotateAmount;
                    var amount = DevSmoothing switch
                    {
                        Smoothing.Linear => t,
                        Smoothing.Sq => t * t,
                        Smoothing.Smooth => t * t * (3f - 2f * t),
                        Smoothing.Smoother => t * t * t * (10f - 15f * t + 6f * t * t),
                        Smoothing.Sine => Mathf.Sin(t * (Mathf.PI * 0.5f)),
                        _ => t
                    };
                    ChaControl.transform.rotation = _verbotenStartRot * Quaternion.Euler(_devRotOnceEuler * amount);
                }
            }
            else if (DevRotateBackForth)
            {
                _verbotenRotateAmount += Time.deltaTime * _devRotOnceRate;

                if (_verbotenRotateAmount > 1f)
                {
                    _verbotenRotateAmount -= 1f;
                }
                var t = _verbotenRotateAmount;


                if (t < 0.25f)
                {
                    t *= 4f;
                }
                else if (t < 0.75f)
                {
                    t = (0.5f - t) * 4f;
                }
                else
                {
                    t = (-1f + t) * 4f;
                }

                var absT = Mathf.Abs(t);

                absT = DevSmoothing switch
                {
                    Smoothing.Linear => absT,
                    Smoothing.Sq => absT * absT,
                    Smoothing.Smooth => absT * absT * (3f - 2f * absT),
                    Smoothing.Smoother => absT * absT * absT * (10f - 15f * absT + 6f * absT * absT),
                    Smoothing.Sine => Mathf.Sin(absT * (Mathf.PI * 0.5f)),
                    _ => absT
                };

                if (t < 0f)
                    absT = -absT;

                ChaControl.transform.rotation = _verbotenStartRot * Quaternion.Euler(_devRotBackForthEuler * absT);
            }

            if (DevFollow)
            {
                //_camera.rotation *= Quaternion.Inverse(_prevRotation) * _bust.rotation;
                _camera.position += _bust.position - _prevPosition;

                _prevPosition = _bust.position;
                _prevRotation = _bust.rotation;
            }

            if (DevMove)
            {
                var degLimit = 360f * Mathf.Deg2Rad;
                _devMoveAngle += _devMoveSpeed * Time.deltaTime;
                if (_devMoveAngle > degLimit)
                {
                    _devMoveAngle = _devMoveAngle - degLimit;
                }

                var move = _devMove;
                var x = _devMoveStartPos.x + Mathf.Cos(_devMoveAngle) * _devMoveRadius * move.x;
                var sine = Mathf.Sin(_devMoveAngle);
                var y = _devMoveStartPos.y + sine * _devMoveRadius * move.y;
                var z = _devMoveStartPos.z + sine * _devMoveRadius * move.z;

                transform.position = new Vector3(x, y, z);
            }

            if (rotateRat)
            {
                alpha.rotation *= ratRotation;
            }
        }

#endif
        private void LateUpdate()
        {
            boneEffector?.OnLateUpdate();
        }

        public static void OnSettingChanged()
        {
            foreach (var inst in _instances)
            {
                inst.HandleEnable();
                inst.boneEffector?.OnSettingChanged();
            }
        }

        public static void OnEarlyUpdate()
        {
            // Should be called before IK returns transforms back,
            // this class executes at 12200 which is far too late.

            foreach (var inst in _instances)
                inst.boneEffector?.OnEarlyUpdate();
        }

        protected override void OnReload(GameMode currentGameMode)
        {
#if DEBUG
            AniMorphPlugin.Logger.LogWarning($"[{ChaControl.name}] OnReload");
#endif
            if (ChaControl != null && IsProperScene(out var _))
            {
                HandleEnable(forceStart: true);
            }
        }

        public void DevStart()
        {
            HandleEnable();
        }

        protected override void OnCardBeingSaved(GameMode currentGameMode)
        {

        }

        internal static void OnSetClothesState(ChaControl chara)
        {
            if (chara == null) return;

            foreach (var instance in _instances)
            {
                if (instance.ChaControl == chara)
                {
                    instance.boneEffector?.OnSetClothesState(chara);
                    return;
                }
            }
        }
#if DEBUG
        private enum ActionType
        {
            RotOnce,
            RotBackForth,
            PosMove
        }

#endif

    }
}
