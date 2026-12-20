using ADV.Commands.Base;
using KKABMX.Core;
using KKAPI.Studio;
#if VR
using KK.RootMotion.FinalIK;
#else
using RootMotion.FinalIK;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UniRx.Operators;
using UnityEngine;
using static ADV.Program;
using static AniMorph.AniMorphPlugin;
using static AniMorph.MotionModifier;
using static LBUtils.LBUtilsPlugin;

namespace AniMorph
{
    internal class AniMorphEffector : BoneEffect
    {
        #region Fields


        // --- Cheeks ---
        //private const string Cheeks  = "cf_J_CheekUpBase";

        // --- Head ---
        private const string Head = "cf_s_head";
        private const string Neck_S = "cf_s_neck";

        // --- Chest ---
        private const string Spine3 = "cf_s_spine03";
        private const string Spine2 = "cf_s_spine02";
        private const string Spine1 = "cf_s_spine01";

        private const string Neck_J = "cf_j_neck";

        // --- Shoulders ---
        private const string ShldrL_S = "cf_s_shoulder02_L";
        private const string ShldrL_J = "cf_j_shoulder_L";
        private const string Arm1L  = "cf_s_arm01_L";
        private const string Arm2L  = "cf_s_arm02_L";
        private const string Arm3L  = "cf_s_arm03_L";
        private const string FArm1L = "cf_s_forearm01_L";
        private const string FArm2L = "cf_s_forearm02_L";

        private const string ShldrR_S = "cf_s_shoulder02_R";
        private const string ShldrR_J = "cf_j_shoulder_R";
        private const string Arm1R  = "cf_s_arm01_R";
        private const string Arm2R  = "cf_s_arm02_R";
        private const string Arm3R  = "cf_s_arm03_R";
        private const string FArm1R = "cf_s_forearm01_R";
        private const string FArm2R = "cf_s_forearm02_R";

        // --- Breast ---
        private const string Bust   = "cf_d_bust00";
        private const string Bust1L = "cf_d_bust01_L";
        private const string Bust1R = "cf_d_bust01_R";

        // --- Tummy ---
        private const string Waist1 = "cf_s_waist01";        // Position reset by the HScene xyz(false, true, true)

        // --- Pelvis ---
        private const string Waist2 = "cf_s_waist02";        // Position reset by the HScene xyz(false, false, true)
        private const string Kokan  = "cf_d_kokan";
        private const string Ana    = "cf_d_ana";
        private const string ButtL  = "cf_s_siri_L";         // Reset by the HScene xyz(true, true, true)
        private const string ButtR  = "cf_s_siri_R";         // Reset by the HScene xyz(true, true, true)

        // --- Legs ---
        // For Tethering based on waist02 movements.
        // Rot (main, aux, aux), rot noise (little?, full, full)
        //private const string Thigh0R = "cf_j_thigh00_R";
        private const string Thigh1R = "cf_s_thigh01_R";
        private const string Thigh2R = "cf_s_thigh02_R";
        private const string Thigh3R = "cf_s_thigh03_R";
        // For Tethering + Y offset based on waist02 movements.
        // Rot (main, aux, aux), rot noise (little?, full, full)
        //private const string Leg1_R  = "cf_j_leg01_R";
        private const string Leg2_R  = "cf_s_leg02_R";


        private const string Thigh1L = "cf_s_thigh01_L";
        private const string Thigh2L = "cf_s_thigh02_L";
        private const string Thigh3L = "cf_s_thigh03_L";
        private const string Leg2_L  = "cf_s_leg02_L";


        private readonly ChaControl _chara;

        //private readonly Dictionary<string, BoneData> _mainDic = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MotionModifier> _mainDic = [with(StringComparer.Ordinal)];

        private readonly List<string> _effectsToReturn = [];
        private readonly List<MotionModifier> _effectsToUpdate = [];


        private readonly Dictionary<Body, float> _bodyPartSizeDic = [];

        private bool _lateUpdated;
        private bool _animChange;
        private float _animChangeTimestamp;

        private float _prevAnimNormTime = 1f;
        private int _animLoopFrameCount;

        private readonly Animator _animator;

        private bool _ikSecondPass;

        private readonly List<MotionModifierMaster> _devMasterList = [];



        private readonly AniMorphBaseProcessHelper _processHelper;
        private readonly IKSolverFullBodyBiped _ikSolver;
        private bool _animStateChange;
        private bool HasTeleported
        {
            get
            {
                var currPos = _chara.transform.position;

                var sqrLen = Vector3.SqrMagnitude(currPos - _prevPos);

                _prevPos = currPos;

#if DEBUG
                if (sqrLen > 1f)
                    AniMorphPlugin.Logger.LogInfo($"[{_chara.name}] HasTeleported!");
#endif
                return sqrLen > 1f;
            }
        }
        private Vector3 _prevPos;

        #endregion


        #region CollectionInit


        private static readonly BaseConfig[] _soloInitList =
            [
            // --- Arms ---
            new(
                name:           ShldrL_S,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                posAppNegative: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                isLeft: true
                ),
            new(
                name:           ShldrR_S,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                posAppNegative: new Vector3(TwoThirds, TwoThirds, TwoThirds)
                ),
            new (
                name:           Arm1L,
                allowedEffects: Effect.Pos | Effect.Rot,
                posAppPositive: new Vector3(TwoThirds, TwoThirds, 1f),
                posAppNegative: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                isLeft: true,
                rotApplication: new Vector3(1f, 0f, 0f)       
                ),
            new (
                name:           Arm1R,
                allowedEffects: Effect.Pos | Effect.Rot,
                posAppPositive: new Vector3(TwoThirds, TwoThirds, 1f),
                posAppNegative: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                rotApplication: new Vector3(1f, 0f, 0f)
                ),
            new (
                name:           Arm2L,
                allowedEffects: Effect.Pos | Effect.Rot,
                posAppPositive: new Vector3(0.5f, 0.5f, 0.5f),
                posAppNegative: new Vector3(0.5f, 0.5f, 0.5f),
                isLeft: true,
                rotApplication: new Vector3(1f, 0f, 0f)
                ),
            new (
                name:           Arm2R,
                allowedEffects: Effect.Pos | Effect.Rot,
                posAppPositive: new Vector3(0.5f, 0.5f, 0.5f),
                posAppNegative: new Vector3(0.5f, 0.5f, 0.5f),
                rotApplication: new Vector3(1f, 0f, 0f)
                ),
            new (
                name:           Arm3L,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(OneThird, OneThird, OneThird),
                posAppNegative: new Vector3(OneThird, OneThird, OneThird),
                isLeft: true
                ),
            new (
                name:           Arm3R,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(OneThird, OneThird, OneThird),
                posAppNegative: new Vector3(OneThird, OneThird, OneThird)
                ),
            new (
                name:           FArm1L,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(OneThird, OneThird, OneThird),
                posAppNegative: new Vector3(OneThird ,OneThird, OneThird),
                isLeft: true
                ),
            new (
                name:           FArm1R,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(OneThird, OneThird, OneThird),
                posAppNegative: new Vector3(OneThird ,OneThird, OneThird)
                ),
            new (
                name:           FArm2L,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(0.25f, 0.25f, 0.25f),
                posAppNegative: new Vector3(0.25f, 0.25f, 0.25f),
                isLeft: true
                ),
            new (
                name:           FArm2R,
                allowedEffects: Effect.Pos,
                posAppPositive: new Vector3(0.25f, 0.25f, 0.25f),
                posAppNegative: new Vector3(0.25f, 0.25f, 0.25f)
                ),
            // Children of 'Bust'   
            new (
                name:           Bust1L,
                allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.Tether | Effect.PosOffset | Effect.RotOffset | Effect.SclOffset,
                posAppPositive: new Vector3(TwoThirds, 1f, 1f),
                posAppNegative: new Vector3(1f, 1f, 0f),
                isLeft: true
                ),
            new (
                name:           Bust1R,
                allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.Tether | Effect.PosOffset | Effect.RotOffset | Effect.SclOffset,
                posAppPositive: Vector3.one,
                posAppNegative: new Vector3(TwoThirds, 1f, 0f)
                ),

            // Those 2 inherit position directly from Neck_J transform, which is a part of ribcage tandem.
            //new (
            //    name:           Neck_S,
            //    allowedEffects: Effect.Pos,
            //    posAppPositive: new Vector3(OneThird, OneThird, OneThird),
            //    posAppNegative: new Vector3(OneThird, OneSixth, OneThird),
            //    rotApplication: Vector3.one,
            //    sclApplication: Vector3.one
            //    ),
            new (
                name:           Head,
                allowedEffects: Effect.Rot,
                posAppPositive: Vector3.one,
                posAppNegative: Vector3.one,
                rotApplication: Vector3.one,
                sclApplication: Vector3.one,
                noiseRotF: new Vector3(1f, 1f, TwoThirds)
                ),

            ];

        private readonly Dictionary<BaseConfig, BaseConfig[]> _masterSlaveInitDic = new()
        {
            {
                new (
                    name:           Spine2,
                    allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl,
                    noiseRotF: new Vector3(1f, 1f, TwoThirds),


                    posFxAutoChoice: PosFx.Impulse
                    ),
                    [
                        new (
                            name:           Spine1,
                            // Why those effects?
                            // Pos - to ~simulate movement of 8 - 10(12?) ribs as they float around, contract and expand.
                            // Rot - 
                            allowedEffects: Effect.Pos | Effect.Rot,
                            inheritEffects: Effect.Pos | Effect.Rot | Effect.Scl,

                            posAppPositive: new Vector3(0.67f, 0.67f, 0.67f),
                            posAppNegative: new Vector3(0.67f, 1f, 0.67f),


                            posFxAutoChoice: PosFx.Impulse



                            ),

                        new (
                            name:           Spine3,
                            allowedEffects: Effect.Pos,
                            inheritEffects: Effect.Pos | Effect.Rot,

                            posAppPositive: new Vector3(0.33f, 0.67f, 0.33f),
                            posAppNegative: new Vector3(0.33f, 1f, 0.67f),

                            posInhPositive: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                            posInhNegative: new Vector3(TwoThirds, 1f, /*OneThird*/TwoThirds),

                            posFxAutoChoice: PosFx.Impulse
                            ),

                        new (
                            name:           Neck_J,
                            allowedEffects: Effect.Pos,
                            inheritEffects: Effect.Pos,

                            posAppPositive: new Vector3(0.5f, 0.5f, 1f),
                            posAppNegative: new Vector3(0.5f, 0.33f, 1f),

                            posInhPositive: new Vector3(1f, 1f, 1f),
                            posInhNegative: new Vector3(1f, 1f, 1f),

                            noiseRotF:      new Vector3(1f, 1f, TwoThirds),
                            initAnimRot:    true,

                            posFxAutoChoice:   PosFx.Slow
                            ),

                        new(
                            name:           ShldrL_J,
                            allowedEffects: Effect.Pos,
                            inheritEffects: Effect.Pos,

                            posAppPositive: new Vector3(OneThird, OneThird, TwoThirds),
                            posAppNegative: new Vector3(OneThird, OneThird, OneThird),

                            posInhPositive: new Vector3(1f, 1f, 1f),
                            posInhNegative: new Vector3(1f, TwoThirds, TwoThirds),

                            isLeft: true,

                            posFxAutoChoice: PosFx.None,

                            ik_posOffsetBodyPart: IK_BodyPart.ShoulderL,
                            ik_posOffsetWeight:   0.33f
                            ),

                        new (
                            name:           ShldrR_J,
                            allowedEffects: Effect.Pos,
                            inheritEffects: Effect.Pos,

                            posAppPositive: new Vector3(OneThird, OneThird, TwoThirds),
                            posAppNegative: new Vector3(OneThird, OneThird, OneThird),

                            posInhPositive: new Vector3(1f, 1f, 1f),
                            posInhNegative: new Vector3(1f, TwoThirds, TwoThirds),

                            posFxAutoChoice: PosFx.None,

                            ik_posOffsetBodyPart: IK_BodyPart.ShoulderR,
                            ik_posOffsetWeight:   0.33f
                            ),

                        new (
                            // An extra layer of rotational lag/noise gives breast more chaotic, haphazard feel.
                            name:           Bust,
                            allowedEffects: Effect.Pos,
                            inheritEffects: Effect.Pos | Effect.Rot,

                            posAppPositive: new Vector3(0.5f, 0.5f, 0.5f),
                            posAppNegative: new Vector3(0.5f, 0.5f, 0.5f),

                            posInhPositive: new Vector3(1f, 1f, 1f),
                            posInhNegative: new Vector3(1f, 1f, OneThird),

                            posFxAutoChoice:      PosFx.Slow
                            ),
                    ]
            },
            {
                new (
                    name:           Waist2,
                    allowedEffects: Effect.Pos | Effect.Rot,
                    //rotDampingScl: 0.25f,

                    rotFxForbidden: RotFx.Wobble
                    ),
                    [
                        new (
                            // This is pretty much the iliac crest/spines, (+ obliques and abs from navel and down to the iliac crest)
                            // so it rotates in place only, as is's the lumbar vertebrae region and they don't really bend.
                            name:           Waist1,
                            allowedEffects: Effect.Pos,
                            inheritEffects: Effect.Pos | Effect.Rot,

                            posAppPositive: new Vector3(0.5f, 0.5f, 0.5f),
                            posAppNegative: new Vector3(0.5f, 0.5f, 0.5f),

                            overrideMasterIsParent: true,

                            posFxForbidden: PosFx.Impulse | PosFx.Freeze,

                            ik_posOffsetBodyPart: IK_BodyPart.Core,
                            ik_posOffsetWeight:   0.67f
                            ),
                        new (
                            name:           ButtL,
                            //allowedEffects: Effect.None,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.PosOffset | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos | Effect.Rot,
                            posAppPositive: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                            posAppNegative: new Vector3(1f, 1f, 1f),

                            velSpringBase:      0.5f,
                            velSpringScl:   1f,
                            velDampingBase:     0.5f,
                            velDampingScl:  1f,

                            rotSpringScl:   TwoThirds,
                            rotRateCfg:     1f + TwoThirds,

                            dotFlipSign:    true
                            ),
                        new (
                            name:           ButtR,
                            //allowedEffects: Effect.None,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.PosOffset | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos | Effect.Rot,
                            posAppPositive: new Vector3(1f, TwoThirds, TwoThirds),
                            posAppNegative: new Vector3(TwoThirds, 1f, 1f),
                            dotFlipSign:    true,
                            velSpringBase:      0.5f,
                            velSpringScl:   1f,
                            velDampingBase:     0.5f,
                            velDampingScl:  1f,

                            rotSpringScl:   TwoThirds,
                            rotRateCfg:     1f + TwoThirds

                            //rotSpring:   1f + TwoThirds,
                            //rotDamping:   TwoThirds,
                            ),
                        new (
                            name:           Kokan,
                            allowedEffects: Effect.Pos | Effect.Rot,
                            inheritEffects: Effect.Pos | Effect.Rot,
                            posAppPositive: new Vector3(OneThird, OneThird, TwoThirds),
                            posAppNegative: new Vector3(OneThird, 1f, TwoThirds),

                            rotFxForbidden: RotFx.Wobble
                            ),
                        new (
                            name:           Ana,
                            allowedEffects: Effect.None,
                            inheritEffects: Effect.Pos | Effect.Rot,
                            posAppPositive: new Vector3(1f, 1f, 1f),
                            posAppNegative: Vector3.one,

                            rotFxForbidden: RotFx.Wobble
                            ),


                        // --- Thighs ---

                        new (
                            name:           Thigh1L,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos,

                            posAppPositive: new Vector3(0.5f, OneThird, TwoThirds),
                            posAppNegative: new Vector3(0.5f, OneThird, 1f),
                            posInhPositive: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                            posInhNegative: new Vector3(TwoThirds, TwoThirds, TwoThirds),

                            sclApplication: new Vector3(1f, 0f, 1f),
                            dotScl_pos: new(0f, 0f, 0.0825f),
                            overrideMasterIsParent: true,
                            isLeft: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: 1f,

                            ik_posOffsetBodyPart: IK_BodyPart.HipL,
                            ik_posOffsetWeight:   1f
                            ),
                        new (
                            name:           Thigh2L,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos,

                            posAppPositive: new Vector3(0.4f, OneThird, TwoThirds),
                            posAppNegative: new Vector3(0.4f, OneThird, 1f),
                            posInhPositive: new Vector3(0.5f, 0.5f, 0.5f),
                            posInhNegative: new Vector3(0.5f, 0.5f, 0.5f),

                            sclApplication: new Vector3(1f, 0f, 1f),
                            dotScl_pos: new(0f, 0f, 0.0375f),
                            overrideMasterIsParent: true,
                            isLeft: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: 1f
                            ),
                        new (
                            name:           Thigh3L,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos,

                            posAppPositive: new Vector3(0.3f, OneThird, OneThird),
                            posAppNegative: new Vector3(0.3f, OneThird, OneSixth),
                            posInhPositive: new Vector3(OneThird, OneThird, OneThird),
                            posInhNegative: new Vector3(OneThird, OneThird, OneThird),

                            sclApplication: new Vector3(OneThird, 0f, OneThird),

                            dotScl_pos: new(0f, 0f, 0.0125f), //0.0625f
                            overrideMasterIsParent: true,
                            isLeft: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: OneThird
                            ),
                        new (
                            name:           Leg2_L,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.None,

                            posAppPositive: new Vector3(0.3f, OneThird, OneSixth),
                            posAppNegative: new Vector3(0.3f, OneThird, OneThird),

                            isLeft: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: 1f
                            ),

                        //new (
                        //    name:           Thigh0R,
                        //    allowedEffects: Effect.Tether
                        //    ),
                        new (
                            name:           Thigh1R,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos,
                            posAppPositive: new Vector3(0.5f, OneThird, TwoThirds),
                            posAppNegative: new Vector3(0.5f, OneThird, 1f),
                            posInhPositive: new Vector3(TwoThirds, TwoThirds, TwoThirds),
                            posInhNegative: new Vector3(TwoThirds, TwoThirds, TwoThirds),

                            sclApplication: new Vector3(1f, 0f, 1f),

                            dotScl_pos: new Vector3(0f, 0f, 0.0825f),
                            overrideMasterIsParent: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: 1f,

                            ik_posOffsetBodyPart: IK_BodyPart.HipR,
                            ik_posOffsetWeight:   1f
                            ),
                        new (
                            name:           Thigh2R,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos,
                            posAppPositive: new Vector3(0.4f, OneThird, TwoThirds),
                            posAppNegative: new Vector3(0.4f, OneThird, 1f),
                            posInhPositive: new Vector3(0.5f, 0.5f, 0.5f),
                            posInhNegative: new Vector3(0.5f, 0.5f, 0.5f),

                            sclApplication: new Vector3(1f, 0f, 1f),
                            velSpringScl: 0.5f,

                            dotScl_pos: new(0f, 0f, 0.0375f),
                            overrideMasterIsParent: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: 1f
                            ),
                        new (
                            name:           Thigh3R,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.Pos,
                            posAppPositive: new Vector3(0.3f, OneThird, OneThird),
                            posAppNegative: new Vector3(0.3f, OneThird, OneSixth),
                            posInhPositive: new Vector3(OneThird, OneThird, OneThird),
                            posInhNegative: new Vector3(OneThird, OneThird, OneThird),

                            sclApplication: new Vector3(OneThird, 0f, OneThird),



                            dotScl_pos: new(0f, 0f, 0.0125f), //0.0625f
                            overrideMasterIsParent: true,
                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: OneThird
                            ),
                        new (
                            name:           Leg2_R,
                            allowedEffects: Effect.Pos | Effect.Rot | Effect.Scl | Effect.RotOffset | Effect.SclOffset,
                            inheritEffects: Effect.None,

                            posAppPositive: new Vector3(0.3f, OneThird, OneSixth),
                            posAppNegative: new Vector3(0.3f, OneThird, OneThird),

                            rotApplication: new Vector3(0f, 1f, 0f),
                            rotFxStr: 1f
                            ),
                    ]
            },
            //{

            //    new (
            //        name:           Neck_S,
            //        allowedEffects: Effect.Pos,
            //        posAppPositive: new Vector3(OneThird, OneThird, OneThird),
            //        posAppNegative: new Vector3(OneThird, OneSixth, OneThird),
            //        rotApplication: Vector3.one,
            //        sclApplication: Vector3.one
            //        ),
            //        [
            //            new (
            //                name:           Head,
            //                allowedEffects: Effect.Rot,
            //                inheritEffects: Effect.Pos,
            //                posAppPositive: Vector3.one,
            //                posAppNegative: Vector3.one,
            //                rotApplication: Vector3.one,
            //                sclApplication: Vector3.one,
            //                noiseRotF: new Vector3(1f, 1f, TwoThirds)
            //                ),
            //        ]
            //},
            //{

            //    new (
            //        name:           Spine1,
            //        allowedEffects: Effect.DevAnything,
            //        posApplication: Vector3.one,
            //        posAppPositive: new Vector3(1f, TwoThirds, 1f),
            //        posAppNegative: Vector3.one,
            //        rotApplication: Vector3.one,
            //        sclApplication: Vector3.one,
            //        noiseRotFactor: new Vector3(1f, 1f, OneThird)

            //        ),
            //        [
            //            new (
            //                name:           Waist1,
            //                allowedEffects: Effect.None,
            //                inheritEffects: Effect.Pos | Effect.Rot | Effect.Scl,
            //                posApplication: new Vector3(1f, 1f, 1f),
            //                posAppPositive: new Vector3(1f, 1f, 1f),
            //                posAppNegative: new Vector3(1f, 1f, TwoThirds),
            //                rotApplication: Vector3.one,
            //                sclApplication: Vector3.one
            //                ),
            //        ]
            //}
        };

        // BodyPart + boneNames-defaultMass pairs
        private static readonly Dictionary<Body, BodyPartMeasurement> _bonesToCheckForSizeDic = new()
        {
            { Body.Breast, 
                new (
                    [ "cf_d_bust03_L"],
                    1.0555f
                    ) 
            },
            { Body.Pelvis, 
                new (
                    ["cf_s_siri_L" ],
                    1.3573f
                    ) 
            },
        };


        #endregion
                    

        #region Init


        internal AniMorphEffector(ChaControl chara, FullBodyBipedIK fbbik)
        {
            _chara = chara;
            _animator = chara.animBody;
            _ikSolver = fbbik.solver;
            _processHelper = new(chara);

            Setup();

            OnSettingChanged();
        }

        private void Setup()
        {
            // Setup bones for effector

            //// Required for mesh measurements
            //var skinnedMesh = (_chara.rendBody.GetComponent<SkinnedMeshRenderer>());

            //if (skinnedMesh == null)
            //{
            //    AniMorph.Logger.LogDebug($"{GetType().Name} couldn't find mesh.");
            //    return;
            //}
            //var bakedMesh = new Mesh();
            //skinnedMesh.BakeMesh(bakedMesh);


            _prevPos = _chara.transform.position;


            var boneLookup = new Dictionary<string, Transform>(StringComparer.Ordinal);

            foreach (var t in _chara.transform.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (boneLookup.ContainsKey(t.name))
                    continue;
                
                boneLookup.Add(t.name, t);
            }


            // TODO This is Broken!!!
            foreach (var keyValuePair in _bonesToCheckForSizeDic)
            {
                var boneSet = new HashSet<string>(keyValuePair.Value.bonesToMeasure);

                var bodyPartScale = 1f;
                var found = 0;

                foreach (var kv in boneLookup)
                {
                    if (!boneSet.Contains(kv.Key))
                        continue;

                    found++;
                    var lossyScale = kv.Value.lossyScale;
                    bodyPartScale *= lossyScale.x * lossyScale.y * lossyScale.z;
                }
                // Fallback to default
                if (found != keyValuePair.Value.bonesToMeasure.Length)
                {
                    AniMorphPlugin.Logger.LogWarning($"{GetType().Name}.{MethodBase.GetCurrentMethod().Name}:Couldn't find all bones for measurement of {keyValuePair.Key}, falling back to the default.");

                    bodyPartScale = keyValuePair.Value.defaultMass;
                }
                else
                {
                    bodyPartScale /= keyValuePair.Value.defaultMass;
                }

                _bodyPartSizeDic.Add(keyValuePair.Key, bodyPartScale);
            }


            // --- Init ---
            // --- Single Bones ---

            foreach (var baseCfg in _soloInitList)
            {
                if (!boneLookup.TryGetValue(baseCfg.name, out var boneTransform))
                    throw new Exception($"[{_chara.name}] Failed to find [{baseCfg.name}] bone, abort init.");

                var centeredBone = GetCenteredBone(baseCfg.name);

                Transform centeredBoneTransform = null;

                if (centeredBone != string.Empty && !boneLookup.TryGetValue(centeredBone, out centeredBoneTransform))
                    throw new Exception($"[{_chara.name}] Failed to find [{baseCfg.name}] bone, abort init.");

                var modifier = new MotionModifier(baseCfg, boneTransform, centeredBoneTransform, Get_IK_Effector(baseCfg.ik_posOffsetBodyPart));

                _effectsToReturn.Add(baseCfg.name);
                _effectsToUpdate.Add(modifier);
                _mainDic.Add(baseCfg.name, modifier);
            }


            // --- Init ---
            // --- Tandems ---

            foreach (var kv in _masterSlaveInitDic)
            {
                var masterBaseCfg = kv.Key;

                if (!boneLookup.TryGetValue(masterBaseCfg.name, out var masterTransform)) 
                    throw new Exception($"[{_chara.name}] Failed to find [{masterBaseCfg.name}] bone, abort init.");
                

                // --- Slaves ---

                var slaveLen = kv.Value.Length;
                var slaveModifiers = new MotionModifierSlave[slaveLen];

                for (var i = 0; i < slaveLen; i++)
                {
                    var slaveBaseCfg = kv.Value[i];

                    if (!boneLookup.TryGetValue(slaveBaseCfg.name, out var slaveTransform))
                        throw new Exception($"[{_chara.name}]: Failed to find [{slaveBaseCfg.name}] bone, abort init.");

                    var slaveModifier = new MotionModifierSlave(slaveBaseCfg, slaveTransform, masterTransform, Get_IK_Effector(slaveBaseCfg.ik_posOffsetBodyPart));

                    slaveModifiers[i] = slaveModifier;
                    
                    _effectsToReturn.Add(slaveBaseCfg.name);
                    _mainDic.Add(slaveBaseCfg.name, slaveModifier);
                }


                // --- Master ---

                var masterModifier = new MotionModifierMaster(masterBaseCfg, masterTransform, slaveModifiers, Get_IK_Effector(masterBaseCfg.ik_posOffsetBodyPart));

                _effectsToReturn.Add(masterBaseCfg.name);
                _effectsToUpdate.Add(masterModifier);
                _mainDic.Add(masterBaseCfg.name, masterModifier);
            }

            static string GetCenteredBone(string  boneName)
            {
                return boneName switch
                {
                    Bust1L or Bust1R => Bust,
                    ButtL or ButtR   => Waist2,
                    _                => string.Empty
                };
            }
            IKEffector Get_IK_Effector(IK_BodyPart ik_bodyPart)
            {
                if (ik_bodyPart != IK_BodyPart.None)
                {
                    var effector = _ikSolver.effectors[(int)ik_bodyPart];

                    if (effector != null && effector.positionWeight != 1f)
                        return effector;
                }
                return null;
            }
        }


        #endregion


        #region Update Cycle


        internal void OnEarlyUpdate()
        {
            // Called on Update to sample states.
            _lateUpdated = false;

            foreach (var value in _mainDic.Values)
                value.OnEarlyUpdate();
        }
        internal void OnLateUpdate()
        {
            // Called on LateUpdate by CharaController at 12200 order,
            // just before DynamicBone update.

            if (!_ikSecondPass) return;

            if (_animStateChange)
            {
                _animStateChange = false;
                _processHelper.OnAnimStateChange();
            }

            // Profiler shows that LateUpdate() of IKBeforeProcess allocates heavily,
            // in the decompiled version the only contender for it is the Transform.SetPositionAndRotation() which doesn't allocate,
            // therefore most likely there is(are) r-tarded harmony patch(es) or a transpiler on top of it.
            // Too lazy to care/investigate.
            _processHelper.OnLateUpdate();

            // No allocations here, just a second IK pass which is extra 1-2k ticks.
            _ikSolver.Update();
        }

        private void UpdateModifiers()
        {
            // Called on LateUpdate by ABMX at 12199 order,
            // if earlier then we miss out on the IK evaluation and in addition the game starts to eff with us.

            var lagSpike = IsLagSpike;
            if (IsPause || (lagSpike && _animChangeTimestamp > Time.time)) return;

            if (HasTeleported)
            {
                ResetModifiers();
                return;
            }

            float dt;
            float dtInv;

            if (lagSpike)
            {
                dt = DtAvg;
                dtInv = DtAvgInv;
            }
            else
            {
                dt = Time.deltaTime;
                dtInv = 1f / dt;
            }

            var animState = _animator.GetCurrentAnimatorStateInfo(0);

            var animSpeed = animState.speedMultiplier;

            if (animSpeed == 0f) 
                animSpeed = 1f;

            var animSpeedInv = 1f / animSpeed;
            var animTime = animState.normalizedTime;

            var animTimeF = animTime - (int)animTime;
            var isNewAnimLoop = animTimeF < _prevAnimNormTime;
            _prevAnimNormTime = animTimeF;

            var animLoopFrameCountInv = 0f;

            if (!isNewAnimLoop)
            {
                _animLoopFrameCount++;
            }
            else if (_animLoopFrameCount != 0)
            {
                animLoopFrameCountInv = 1f / _animLoopFrameCount;
                _animLoopFrameCount = 0;
            }

            //var animSpeedF = 1f - (1f / (1f + animSpeed));
            var animSpeedF = animSpeed / (animSpeed + 3f);


            foreach (var effect in _effectsToUpdate)
                effect.UpdateModifier(dt, dtInv, animSpeed, animSpeedInv, animSpeedF);
      

            if (isNewAnimLoop)
            {
                foreach (var value in _mainDic.Values)
                    value.OnAnimationLoopStart(animLoopFrameCountInv, dt);
            }
        }


        private void ResetModifiers()
        {
#if DEBUG
            AniMorphPlugin.Logger.LogWarning($"[{_chara.name}] ResetModifiers");
#endif
            // Reset everything and start from ground zero.
            foreach (var value in _mainDic.Values)
            {
                value.Reset();
            }
        }


        #endregion


        #region Overrides


        public override IEnumerable<string> GetAffectedBones(BoneController origin) => _effectsToReturn;

        public override BoneModifierData GetEffect(string bone, BoneController origin, ChaFileDefine.CoordinateType coordinate)
        {
            if (!_lateUpdated)
            {
                _lateUpdated = true;

                if (_animChange)
                {
                    _animChange = false;

                    // To avoid possible redundant reset from teleport detection.
                    _prevPos = _chara.transform.position;

                    ResetModifiers();
                }
                else
                {
                    UpdateModifiers();
                }
            }

            return _mainDic[bone].GetBoneModifierData;
        }


        #endregion


        #region Settings & Hooks


        internal void OnSettingChanged()
        {
            foreach (var kv in _mainDic)
            {
                var bodyPart = ConvertBoneToBody(kv.Key);
                kv.Value.OnSettingChanged(bodyPart, _chara);

                var mass = _bodyPartSizeDic.TryGetValue(bodyPart, out var value) ? value : 1f;

                kv.Value.SetMass(mass);
            }

            _ikSecondPass = AniMorphPlugin.IK_SecondPass.Value;
        }

        internal void OnSetClothesState(ChaControl chara)
        {
            foreach (var kv in _mainDic)
            {
                var bodyPart = ConvertBoneToBody(kv.Key);
                kv.Value.OnSetClothesState(bodyPart, chara);
            }
        }

        private Body ConvertBoneToBody(string name) => name switch
        {
            //Cheeks => Body.Cheeks,

            Neck_S or Neck_J or Head => Body.Head,

            Bust or Spine1 or Spine2 or Spine3 => Body.Ribcage,
            ShldrL_J or ShldrR_J => Body.Ribcage,

            ShldrL_S or Arm1L or Arm2L or Arm3L or FArm1L or FArm2L => Body.Shoulders,
            ShldrR_S or Arm1R or Arm2R or Arm3R or FArm1R or FArm2R => Body.Shoulders,

            Bust1L or Bust1R => Body.Breast,

            Waist1 or Waist2 or Kokan or Ana or ButtL or ButtR => Body.Pelvis,

            Thigh1L or Thigh2L or Thigh3L or Leg2_L => Body.Leg,
            Thigh1R or Thigh2R or Thigh3R or Leg2_R => Body.Leg,

            //Waist1 or Spine1 => Body.Tummy,

            _ => throw new NotImplementedException(name)
        };

        internal void OnLoadAnimation()
        {
            _animChange = true;
            _animChangeTimestamp = Time.time + 5f;
        }

        internal void OnSetPlay(string animName)
        {
            _animStateChange = true;
        }

        internal void OnDisable()
        {
            foreach (var value in _mainDic.Values)
            {
                value.GetBoneModifierData.Clear();
            }
        }


        #endregion


        #region Types


        private readonly struct BodyPartMeasurement(string[] bonesToMeasure, float defaultMass)
        {
            internal readonly string[] bonesToMeasure = bonesToMeasure;
            internal readonly float defaultMass = defaultMass;
        }

        // Very rare access, no point in struct.
        internal class BaseConfig
        {
            /// <summary>
            /// 
            /// </summary>
            /// <param name="name"></param>
            /// <param name="allowedEffects"></param>
            /// <param name="posAppPositive"></param>
            /// <param name="posAppNegative"></param>
            /// <param name="rotApplication"></param>
            /// <param name="sclApplication"></param>
            /// <param name="inheritEffects"></param>
            /// <param name="posInhPositive"></param>
            /// <param name="posInhNegative"></param>
            /// <param name="forbidFx"></param>
            /// <param name="velSpringBase"></param>
            /// <param name="velSpringScl"></param>
            /// <param name="velDampingBase"></param>
            /// <param name="velDampingScl"></param>
            /// <param name="rotSpringBase"></param>
            /// <param name="rotDampingBase"></param>
            /// <param name="rotRateCfg"></param>
            /// <param name="sclSpringCfg"></param>
            /// <param name="sclDampingCfg"></param>
            /// <param name="sclRateCfg"></param>
            /// <param name="dotFlipSign"></param>
            /// <param name="dotScl_pos"></param>
            /// <param name="isLeft"></param>
            /// <param name="noisePosCfg"></param>
            /// <param name="noiseRotCfg"></param>
            /// <param name="noiseSclCfg"></param>
            /// <param name="noisePosF"></param>
            /// <param name="noiseRotF"></param>
            /// <param name="noiseSclF"></param>
            /// <param name="overrideMasterIsParent">Don't inherit positional change from master's rotation.</param>
            /// <param name="initAnimRot"></param>
            /// <param name="allowNoise"></param>
            internal BaseConfig(
                string name,
                Effect allowedEffects,
                Vector3 posAppPositive = new(),
                Vector3 posAppNegative = new(),
                Vector3 rotApplication = new(),
                Vector3 sclApplication = new(),
                Effect inheritEffects = Effect.None,

                Vector3 posInhPositive = new(),
                Vector3 posInhNegative = new(),

                PosFx posFxForbidden = PosFx.None,
                PosFx posFxAutoChoice = PosFx.None,
                RotFx rotFxForbidden = RotFx.None,

                float velSpringBase = 1f,
                float velSpringScl = 0.5f,
                float velDampingBase = 1f,
                float velDampingScl = 0.5f,
                //float velRateCfg = 1f,

                float rotSpringBase = 1f,
                float rotSpringScl = 0.5f,
                float rotDampingBase = 1f,
                float rotDampingScl = 0.5f,
                float rotRateCfg = 1f,
                //float rotAngleCfg = 1f,
                float rotFxStr = 1f,
                float rotFxLen = 1f,

                float sclSpringCfg = 1f,
                float sclDampingCfg = 1f,
                float sclRateCfg = 1f,

                bool dotFlipSign = false,
                Vector3 dotScl_pos = new(),
                bool isLeft = false,

                float noisePosCfg = 1f,
                float noiseRotCfg = 1f,
                float noiseSclCfg = 1f,

                Vector3 noisePosF = new(),
                Vector3 noiseRotF = new(),
                Vector3 noiseSclF = new(),

                bool? overrideMasterIsParent = null,

                bool initAnimRot = false,

                bool allowNoise = true,

                IK_BodyPart ik_posOffsetBodyPart = IK_BodyPart.None,
                float ik_posOffsetWeight = 1f


                )
            {
                this.name = name;

                this.allowedEffects = allowedEffects;
                this.inheritEffects = inheritEffects;

                this.posAppPositive = (posAppPositive == Vector3.zero) ? Vector3.one : posAppPositive; 
                this.posAppNegative = (posAppNegative == Vector3.zero) ? Vector3.one : posAppNegative; 
                this.rotApplication = (rotApplication == Vector3.zero) ? Vector3.one : rotApplication; 
                this.sclApplication = (sclApplication == Vector3.zero) ? Vector3.one : sclApplication;


                this.posInhPositive = (posInhPositive == Vector3.zero) ? Vector3.one : posInhPositive;
                this.posInhNegative = (posInhNegative == Vector3.zero) ? Vector3.one : posInhNegative;

                this.posFxForbidden  = posFxForbidden;
                this.posFxAutoChoice = posFxAutoChoice;
                this.rotFxForbidden  = rotFxForbidden;

                this.velSpring      = velSpringBase;
                this.velSpringScl   = velSpringScl;
                this.velDamping     = velDampingBase;
                this.velDampingScl  = velDampingScl;
                //this.velRate      = velRateCfg;

                this.rotSpring      = rotSpringBase;
                this.rotSpringScl   = rotSpringScl;
                this.rotDamping     = rotDampingBase;
                this.rotDampingScl  = rotDampingScl;
                this.rotRateCfg     = rotRateCfg;
                //this.rotAngleCfg    = rotAngleCfg;
                this.rotFxStr       = rotFxStr;
                this.rotFxLen       = rotFxLen;

                this.sclSpringCfg   = sclSpringCfg;
                this.sclDampingCfg  = sclDampingCfg;
                this.sclRateCfg     = sclRateCfg;

                this.dotFlipSign    = dotFlipSign;
                this.dotScl_pos     = dotScl_pos;
                
                this.isLeft = isLeft;

                this.noisePosCfg = noisePosCfg;
                this.noiseRotCfg = noiseRotCfg;
                this.noiseSclCfg = noiseSclCfg;

                this.noisePosF = (noisePosF == Vector3.zero) ? Vector3.one : noisePosF;
                this.noiseRotF = (noiseRotF == Vector3.zero) ? Vector3.one : noiseRotF;
                this.noiseSclF = (noiseSclF == Vector3.zero) ? Vector3.one : noiseSclF;

                this.overrideMasterIsParent = overrideMasterIsParent;

                this.initAnimRot = initAnimRot;

                this.allowNoise = allowNoise;

                this.ik_posOffsetBodyPart = ik_posOffsetBodyPart;
                this.ik_posOffsetWeight = ik_posOffsetWeight;

            }

            internal readonly string name;
            internal  Effect allowedEffects;
            internal  Effect inheritEffects;
            internal  Vector3 posAppPositive;
            internal  Vector3 posAppNegative;
            internal  Vector3 rotApplication;
            internal  Vector3 sclApplication;

            internal Vector3 posInhPositive;
            internal Vector3 posInhNegative;

            internal PosFx posFxForbidden;
            internal PosFx posFxAutoChoice;
            internal RotFx rotFxForbidden;

            internal float velSpring;
            internal float velSpringScl;
            internal float velDamping;
            internal float velDampingScl;
            //internal float velRate;

            internal float rotSpring;
            internal float rotSpringScl;
            internal float rotDamping;
            internal float rotDampingScl;
            internal float rotRateCfg;
            //internal float rotAngleCfg;
            internal float rotFxStr;
            internal float rotFxLen;

            internal float sclSpringCfg;
            internal float sclDampingCfg;
            internal float sclRateCfg;

            internal  bool dotFlipSign;
            internal  Vector3 dotScl_pos;

            internal  bool isLeft;

            internal  float noisePosCfg;
            internal  float noiseRotCfg;
            internal  float noiseSclCfg;

            internal  Vector3 noisePosF;
            internal  Vector3 noiseRotF;
            internal  Vector3 noiseSclF;

            internal bool? overrideMasterIsParent;

            internal bool initAnimRot;

            internal bool allowNoise;

            internal IK_BodyPart ik_posOffsetBodyPart;
            internal float ik_posOffsetWeight;

        }


        #endregion
    }
}
