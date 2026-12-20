using ActionGame.Point;
using ADV.Commands.Object;
using KKABMX.GUI;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using static AniMorph.AniMorphEffector;
using static AniMorph.AniMorphPlugin;
using static AniMorph.MotionModifier;
using static Illusion.Utils;

#if VR
using KK.RootMotion.FinalIK;
#else
using RootMotion.FinalIK;
#endif

namespace AniMorph
{
    internal class MotionModifierSlave : MotionModifier
    {
        protected /*readonly*/ bool _masterIsParent;
        protected Vector3 _localVecToMaster;
        protected readonly Transform _master;

        internal MotionModifierSlave(BaseConfig baseCfg, Transform slave, Transform master, IKEffector ik_effector) : base(baseCfg, slave, master, ik_effector)
        {
            _master = master;


            if (baseCfg.overrideMasterIsParent == null)
            {
                var parent = slave.transform.parent;
                while (parent != null)
                {
                    if (master == parent)
                    {
                        _masterIsParent = true;
                        break;
                    }
                    parent = parent.parent;
                }
            }
            else
                _masterIsParent = (bool)baseCfg.overrideMasterIsParent;
        }

        internal virtual void UpdateSlave(Effect masterEffects, 

            float dotUp, float dotR, float dotFwd, 

            float dt, float dtInv, float animSpeed, float animSpeedInv, float animSpeedF,

            Vector3 parentPosLocal, Vector3 parentPosGlobal, Vector3 rotOffset, Vector3 sclOffset
            )
        {
            if (!active) return;


            ref var cfg = ref config;
            ref var curr = ref current;
            ref var prev = ref previous;

            var effects = cfg.effects;

            var posOffset = vecZero;
            var parentPosOffset = parentPosGlobal;


            // --- Inherit offsets ---

            var inheritEffects = cfg.inheritEffects;

            if ((inheritEffects & Effect.Pos) != 0)
            {
                //parentPosOffset *= cfg.inheritPosF;

                //if (devRotatedPosOffset)
                //    parentPosOffset = transform.rotation * parentPosOffsetRot;
                //else
                    parentPosOffset = transform.InverseTransformDirection(parentPosGlobal);

                // A simple trick, works only with bones that constitute one skeletal mass, 
                // e.g. between the bones of ribcage.
                if ((masterEffects & Effect.Rot) != 0 && !_masterIsParent)
                {
                    parentPosOffset += cfg.inheritPosF2 * (_localVecToMaster - (Quaternion.Euler(rotOffset) * _localVecToMaster));
                }

                parentPosOffset = ApplyVecSignScale(parentPosOffset, cfg.posInheritPositive, cfg.posInheritNegative);
            }
            else
                parentPosOffset = vecZero;

            if ((inheritEffects & Effect.Rot) == 0)
                rotOffset = Vector3.zero;

            if ((inheritEffects & Effect.Scl) == 0)
                sclOffset = Vector3.one;


            // --- Update Noise Params ---

            var amplFactor = _dev.state_3 ? animSpeedF + (curr.posAvgLenF - animSpeedF) * _dev.f6 : animSpeedF * curr.posAvgLenF;
            var freqStep = cfg.noiseFreq * animSpeed * dt;
            _dev.f3 = animSpeedF;
            _dev.f5 = curr.posAvgLenF;


            // --- Update Offsets ---

            UpdatePosTracking(ref prev, ref curr, dtInv);

            if ((effects & Effect.Pos) != 0)
                posOffset = GetPosOffset(ref cfg, ref curr, ref prev, dt, dtInv, animSpeed, animSpeedInv, animSpeedF, amplFactor, freqStep);

            if ((effects & Effect.Rot) != 0)
                rotOffset += GetRotOffset(ref cfg, ref curr, ref prev, dt, dtInv, animSpeed, animSpeedInv, animSpeedF, amplFactor, freqStep);
            else
                // Required for correct application of local position.
                curr.rotCleanLocal = GetCleanLocalRot(ref prev);

            if ((effects & Effect.Scl) != 0)
                sclOffset = GetSquashOffsetEx(ref cfg, ref curr, ref prev, dt, dtInv, amplFactor, freqStep);

            if ((effects & Effect.Tether) != 0)
                rotOffset += GetTetherSlave(parentPosLocal, rotOffset);
                        

            // --- Update Dots ---
            
            if ((effects & Effect.PosOffset) != 0)
                posOffset += GetPosDotOffset(ref cfg, ref curr, dotUp, dotR);

            if ((effects & Effect.SclOffset) != 0)
                sclOffset = Vector3.Scale(sclOffset, GetSclDotOffset(ref cfg, ref curr, dotFwd));

            if ((effects & Effect.RotOffset) != 0)
                rotOffset += GetRotDotOffset(ref cfg, ref curr, dotFwd, dotR);


            // --- Prepare Application --- 

            posOffset = ApplyVecSignScale(posOffset, cfg.posAppPositive, cfg.posAppNegative) + parentPosOffset;

            var sclApp = cfg.sclApplication;
            sclOffset = new Vector3(
                sclApp.x < 1f ? 1f + ((sclOffset.x - 1f) * sclApp.x) : sclOffset.x * sclApp.x,
                sclApp.y < 1f ? 1f + ((sclOffset.y - 1f) * sclApp.y) : sclOffset.y * sclApp.y,
                sclApp.z < 1f ? 1f + ((sclOffset.z - 1f) * sclApp.z) : sclOffset.z * sclApp.z
                );


            // --- Write Offsets ---

            var boneModifierData = abmxModifierData;

            boneModifierData.PositionModifier = curr.rotCleanLocal * posOffset;
            boneModifierData.RotationModifier = rotOffset;
            boneModifierData.ScaleModifier = sclOffset;


            // --- Prepare For Next Frame ---

            prev.posOffset = posOffset;
            prev.rotOffset = rotOffset;
            prev.sclOffset = sclOffset;

            if ((showDebug_3 & Effect.Pos) != 0)
                AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetPosOffset: " +
                    $"posOffset({posOffset.x:F3},{posOffset.y:F3},{posOffset.z:F3}) " +
                    $"");

            ik_offset?.Apply(transform.TransformDirection(posOffset), freqStep);

            OnPostUpdateModifier(ref cfg, ref prev, ref curr, dt);

        }


        internal override void Reset()
        {
            base.Reset();

            if (_master == null) return;

            _localVecToMaster = transform.InverseTransformPoint(_master.position);
        }


        private float _devTetherF = 1f;

        private Vector3 GetTetherSlave(Vector3 velOffset, Vector3 parentRotOffset)
        {
            /*
             * Quaternion.Inverse() - extremely cheap in Unity.
             * Quaternion.Euler() - ~6 trig + ~40 basic operands.
             * Quaternion.AngleAxis() - ~2 trig + ~10 basic operands.
             * Quaternion.Multiply - ~30 basic operands.
             */

            velOffset *= _devTetherF;

            var rotVec = new Vector3(
                velOffset.z + velOffset.y,
                -velOffset.x,
                velOffset.x
                );

            //var sqrLen = rotVec.sqrMagnitude;

            //if (sqrLen > ((45f * Mathf.Deg2Rad) * (45f * Mathf.Deg2Rad)))
            //{
            //    rotVec *= ((1f / Mathf.Sqrt(sqrLen)) * (45f * Mathf.Deg2Rad));
            //}

            if ((showDebug_1 & Effect.Tether) != 0)
                AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetTether: " +
                $"velOffset({velOffset.x:F2}, {velOffset.y:F2}, {velOffset.z:F2}) " +
                $"parentRotOffset({parentRotOffset.x:F2}, {parentRotOffset.y:F2}, {parentRotOffset.z:F2}) " +
                $"");

            return rotVec;
        }
    }
}
