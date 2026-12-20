using ActionGame.Point;
using ADV.Commands.Base;
using KKABMX.Core;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using static AniMorph.AniMorphEffector;
using static AniMorph.MotionModifier;
using static AniMorph.AniMorphPlugin;

#if VR
using KK.RootMotion.FinalIK;
#else
using RootMotion.FinalIK;
#endif

namespace AniMorph
{
    /// <summary>
    /// Adjust slaves based on the master calculations, apply partial adjustments to the master.
    /// </summary>
    internal class MotionModifierMaster : MotionModifier
    {
        private readonly MotionModifierSlave[] _slaves;

        internal MotionModifierMaster(BaseConfig baseCfg, Transform master, MotionModifierSlave[] slaveModifiers, IKEffector ik_effector) 
            : base(baseCfg, master, null, ik_effector)
        {
            _slaves = slaveModifiers;
        }


        internal override void UpdateModifier(float dt, float dtInv, float animSpeed, float animSpeedInv, float animSpeedF)
        {
            if (!active) return;

            ref var cfg = ref config;
            ref var curr = ref current;
            ref var prev = ref previous;

            var effects = cfg.effects;

            var posOffset = Vector3.zero;
            var rotOffset = Vector3.zero;
            var sclOffset = Vector3.one;


            // --- Update Noise Params ---

            var amplFactor = _dev.state_3 ? animSpeedF + (curr.posAvgLenF - animSpeedF) * _dev.f6 : animSpeedF * curr.posAvgLenF;
            var freqStep = cfg.noiseFreq * animSpeed * dt;
            _dev.f3 = animSpeedF;
            _dev.f5 = curr.posAvgLenF;


            // --- Update Offsets ---

            UpdatePosTracking(ref prev, ref curr, dtInv);
            //UpdateVelocityShock(ref cfg, ref curr, ref prev, dt, dtInv);

            if ((effects & Effect.Pos) != 0)
                posOffset = GetPosOffset(ref cfg, ref curr, ref prev, dt, dtInv, animSpeed, animSpeedInv, animSpeedF, amplFactor, freqStep);

            if ((effects & Effect.Rot) != 0)
            {
                rotOffset = GetRotOffset(ref cfg, ref curr, ref prev, dt, dtInv, animSpeed, animSpeedInv, animSpeedF, amplFactor, freqStep);
            }
            else
            {
                curr.rotCleanLocal = GetCleanLocalRot(ref prev);
                curr.rotCleanInv = Quaternion.Inverse(transform.rotation);
            }

            if ((effects & Effect.Scl) != 0)
                sclOffset = GetSquashOffsetEx(ref cfg, ref curr, ref prev, dt, dtInv, amplFactor, freqStep);


            // --- Update Dots ---

            var dotUp = Vector3.Dot(transform.up, Vector3.up);
            var dotR = Vector3.Dot(transform.right, Vector3.up);
            var dotFwd = Vector3.Dot(transform.forward, Vector3.up);

            if ((effects & Effect.PosOffset) != 0)
                posOffset += GetPosDotOffset(ref cfg, ref curr, dotUp, dotR);

            if ((effects & Effect.SclOffset) != 0)
                sclOffset = Vector3.Scale(sclOffset, GetSclDotOffset(ref cfg, ref curr, dotFwd));

            if ((effects & Effect.RotOffset) != 0)
                rotOffset += GetRotDotOffset(ref cfg, ref curr, dotFwd, dotR);


            // --- Prepare Application --- 


            posOffset = ApplyVecSignScale(posOffset, cfg.posAppPositive, cfg.posAppNegative);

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
            // --- Update Slaves ---

            var globalPosOffset = transform.TransformDirection(posOffset);

            foreach (var slave in _slaves)
            {
                slave.UpdateSlave(
                    masterEffects: effects, 
                    dotUp:         dotUp, 
                    dotR:          dotR, 
                    dotFwd:        dotFwd, 
                    dt:            dt, 
                    dtInv:         dtInv,
                    animSpeed:     animSpeed,
                    animSpeedInv:  animSpeedInv,
                    animSpeedF:    animSpeedF,
                    parentPosLocal: posOffset,
                    parentPosGlobal: globalPosOffset,
                    rotOffset:     rotOffset,
                    sclOffset:     sclOffset
                    );
            }

            ik_offset?.Apply(globalPosOffset, freqStep);

            OnPostUpdateModifier(ref cfg, ref prev, ref curr, dt);
        }
    }
}
