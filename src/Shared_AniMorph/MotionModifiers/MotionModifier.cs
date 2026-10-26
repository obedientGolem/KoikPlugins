using ADV.Commands.Base;
using KKABMX.Core;
using LBUtils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Policy;
using UnityEngine;
using static AniMorph.AniMorphEffector;
using static AniMorph.AniMorphPlugin;
using static RootMotion.FinalIK.Grounding;
using Axis = AniMorph.AniMorphPlugin.Axis;
using Random = UnityEngine.Random;

namespace AniMorph
{
    internal class MotionModifier
    {
        #region Fields

        // All ceilings are soft.
        private const float PosCeil = 0.1f; 

        private const float RotCeilDeg = 30f;
        private const float RotCeilDegInv = 1f / RotCeilDeg;
        private const float RotCeilRad = RotCeilDeg * Mathf.Deg2Rad;
        private const float RotCeilRadInv = 1f / RotCeilRad;
        // Cos(30deg * 0.5), because angle from quaternion = Acos(w) * 2f.
        // Cos(15deg)
        private const float RotCeilCos = 0.9659258f;
        //// Cos(22.5deg)
        //private const float RotCeilCos = 0.92387953251128675612818318939679f;


        protected static readonly Effect[] effects = Enum.GetValues(typeof(Effect)) as Effect[];

        protected readonly Transform transform;
        protected readonly Tethering tether;
        protected readonly BoneModifierData abmxModifierData = new();

        // They say it's a generic micro optimization when you access those on every frame few+ times
        protected readonly Vector3 vecZero = Vector3.zero;
        protected readonly Vector3 vecOne = Vector3.one;

        internal BoneModifierData GetBoneModifierData => abmxModifierData;

        protected bool active;
        protected BoneModifier _abmxModifier;
        // Big struct, only ref access.
        protected Config config;
        // Class, rare access.
        protected BaseConfig baseConfig;
        // Big struct, only ref access.
        protected Previous previous;
        // Big struct, only ref access.
        protected Current current;

        private BoneController _boneController;


        private readonly float _baseScaleVolume;
        private readonly float _baseScaleMagnitude;

        //private BoneModifierData _combineModifiersCachedReturn;

        private int _prevFrameCount;
#if DEBUG
        protected readonly DebugValues _dev = new();

        protected Effect showDebug_1;
        protected Effect showDebug_2;
        protected Effect showDebug_3;

        protected Effect advDebug_1;
        protected Effect advDebug_2;
        protected Effect advDebug_3;
#endif
        #endregion


        #region Init


        internal MotionModifier(BaseConfig baseCfg, Transform bone, Transform centeredBone)
        {
            if (bone == null) 
                throw new ArgumentNullException(nameof(bone));

            baseConfig = baseCfg;

            config = new Config(
                inheritEffects: baseCfg.inheritEffects,

                posAppPositive: baseCfg.posAppPositive,
                posAppNegative: baseCfg.posAppNegative,
                rotApplication: baseCfg.rotApplication,
                sclApplication: baseCfg.sclApplication,

                posInheritPositive: baseCfg.posInhPositive,
                posInheritNegative: baseCfg.posInhNegative
                );

            current = new();
            previous = new();

            ref var cfg = ref config;
            ref var prev = ref previous;

            transform = bone;
            var pos = bone.position;
            prev.pos = pos;
            prev.posClean = pos;
            //previous.cleanRot = bone.rotation;
            prev.localRot = bone.localRotation;
            prev.torqueOffset = Quaternion.identity;
            _baseScaleVolume = bone.localScale.x * bone.localScale.y * bone.localScale.z;
            _baseScaleMagnitude = bone.localScale.magnitude;

            UpdateAnimRot(baseCfg.initAnimRot);

            if (centeredBone != null)
            {
                tether = new Tethering(centeredBone, prev.pos);

                var localBonePosition = centeredBone.InverseTransformPoint(bone.position);
                var divider = Mathf.Abs(localBonePosition.x) + Mathf.Abs(localBonePosition.z);
                var result = divider == 0f ? (0f) : (localBonePosition.x / divider);
                cfg.isLeftSide = result < 0f;
            }
            else
            {
                cfg.isLeftSide = baseCfg.isLeft;
            }

            // Skip mesh measurements
            //if (bakedMesh == null || skinnedMesh == null) return;

            //var vertices = bakedMesh.vertices;
            //var triangles = bakedMesh.triangles;
            //var t = skinnedMesh.transform;
            //Ray[] rays = [
            //    new Ray(bone.position, bone.position + bone.forward), 
            //    new Ray(bone.position, bone.position - bone.forward), 
            //    new Ray(bone.position, bone.position - bone.right), 
            //    new Ray(bone.position, bone.position + bone.right)
            //    ];

            //float[] closestDist = [Mathf.Infinity, Mathf.Infinity, Mathf.Infinity, Mathf.Infinity];

            //for (var i = 0; i < triangles.Length; i += 3)
            //{
            //    var v0 = t.TransformPoint(vertices[triangles[i]]);
            //    var v1 = t.TransformPoint(vertices[triangles[i + 1]]);
            //    var v2 = t.TransformPoint(vertices[triangles[i + 2]]);

            //    for (var j = 0; j < rays.Length; j++)
            //    {
            //        var ray = rays[j];
            //        if (IntersectRayTriangle(ray, v0, v1, v2, out var hitPoint))
            //        {
            //            var dist = Vector3.Distance(ray.origin, hitPoint);
            //            if (dist < closestDist[j])
            //            {
            //                closestDist[j] = dist;
            //            }
            //        }
            //    }
            //}
            //for (var i = 0; i < closestDist.Length; i++)
            //{
            //    if (closestDist[i] == Mathf.Infinity)
            //    {
            //        AniMorph.Logger.LogError($"{this.GetType().Name} couldn't find the intersection point[{i}].");
            //    }
            //}
            //_height = closestDist[0] + closestDist[1];
            //_width = closestDist[2] + closestDist[3];


            //static bool IntersectRayTriangle(Ray ray, Vector3 v0, Vector3 v1, Vector3 v2, out Vector3 hitPoint)
            //{
            //    hitPoint = Vector3.zero;
            //    Vector3 edge1 = v1 - v0;
            //    Vector3 edge2 = v2 - v0;

            //    Vector3 h = Vector3.Cross(ray.direction, edge2);
            //    float a = Vector3.Dot(edge1, h);
            //    if (Mathf.Abs(a) < Mathf.Epsilon)
            //        return false; // Ray is parallel to triangle

            //    float f = 1f / a;
            //    Vector3 s = ray.origin - v0;
            //    float u = f * Vector3.Dot(s, h);
            //    if (u < 0f || u > 1f)
            //        return false;

            //    Vector3 q = Vector3.Cross(s, edge1);
            //    float v = f * Vector3.Dot(ray.direction, q);
            //    if (v < 0f || u + v > 1f)
            //        return false;

            //    // At this stage we can compute t to find out where the intersection point is on the line
            //    float t = f * Vector3.Dot(edge2, q);
            //    if (t >= 0f) // ray intersection
            //    {
            //        hitPoint = ray.origin + ray.direction * t;
            //        return true;
            //    }

            //    return false; // Line intersection but not a ray intersection
            //}
        }

        
        #endregion


        #region Update Cycle


        internal virtual void OnUpdate()
        {
            // Grab modified local orientations from previous frame,
            // local orientations are simple fields, extremely cheap to access.
            ref var prev = ref previous;
            prev.localPos = transform.localPosition;
            prev.localRot = transform.localRotation;
        }

        private bool devPosOffsetRemap;

        internal virtual void UpdateModifier(float dt, float dtInv, float animSpeed, float animSpeedInv, float animSpeedF)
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
            var freqStep = cfg.noiseFreq * animSpeedF * dt;

            _dev.f3 = animSpeedF;
            _dev.f5 = curr.posAvgLenF;


            // --- Update Offsets ---

            UpdatePosTracking(ref prev, ref curr, dtInv);
            //UpdateVelocityShock(ref cfg, ref curr, ref prev, dt, dtInv);

            if ((effects & Effect.Pos) != 0)
                posOffset = GetPosOffset(ref cfg, ref curr, ref prev, dt, dtInv, animSpeed, animSpeedInv, animSpeedF, amplFactor, freqStep);

            if ((effects & Effect.Rot) != 0)
                rotOffset = GetRotOffset(ref cfg, ref curr, ref prev, dt, dtInv, animSpeed, animSpeedInv, animSpeedF, amplFactor, freqStep);
            else
                curr.rotCleanLocal = GetCleanLocalRot(ref prev);

            if ((effects & Effect.Scl) != 0)
                sclOffset = GetSquashOffsetEx(ref cfg, ref curr, ref prev, dt, dtInv, amplFactor, freqStep);

            if ((effects & Effect.Tether) != 0)
                rotOffset += tether.GetTetheringOffset(prev.vel, dt);


            var dotUp = Vector3.Dot(transform.up, Vector3.up);
            var dotR = Vector3.Dot(transform.right, Vector3.up);
            var dotFwd = Vector3.Dot(transform.forward, Vector3.up);

            if ((effects & Effect.PosOffset) != 0)
                posOffset += GetPosDotOffset(ref cfg, ref curr, dotUp, dotR);

            if ((effects & Effect.SclOffset) != 0)
                sclOffset = Vector3.Scale(sclOffset, GetSclDotOffset(ref cfg, ref curr, dotFwd));

            if ((cfg.effects & Effect.RotOffset) != 0)
                rotOffset += GetRotDotOffset(ref cfg, ref curr, dotFwd, dotR);


            // --- Prepare Application --- 

            posOffset = ApplyVecSignScale(posOffset, cfg.posAppPositive, cfg.posAppNegative);
            
            var sclApp = cfg.sclApplication;
            sclOffset = new Vector3(
                sclApp.x < 1f ? 1f + ((sclOffset.x - 1f) * sclApp.x) : sclOffset.x * sclApp.x,
                sclApp.y < 1f ? 1f + ((sclOffset.y - 1f) * sclApp.y) : sclOffset.y * sclApp.y,
                sclApp.z < 1f ? 1f + ((sclOffset.z - 1f) * sclApp.z) : sclOffset.z * sclApp.z
                );

            if (cfg.dotScl_isPosFactor)
                posOffset += Vector3.Scale(
                    dotFwd > 0f ? cfg.dotScl_posFactorFaceUp : cfg.dotScl_posFactorFaceDown,
                    sclOffset - vecOne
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

            OnPostUpdateModifier(ref cfg, ref prev, ref curr, dt);
        }
        protected Vector3 ApplyVecSignScale(Vector3 vec, Vector3 positive, Vector3 negative)
        {
            var signScale = new Vector3(
                vec.x > 0f ? positive.x : negative.x,
                vec.y > 0f ? positive.y : negative.y,
                vec.z > 0f ? positive.z : negative.z
                );

            return Vector3.Scale(vec, signScale);
        }

        protected void OnPostUpdateModifier(ref Config cfg, ref Previous prev, ref Current curr, float dt)
        {
            prev.posCleanDelta = curr.posCleanDelta;
            prev.velCleanDelta = curr.velCleanDelta;


            // --- Position ---

            var posFx = curr.posFx;
            //var posFxAux = curr.posFxAux;

            //if (posFxAux != FxAux.None)
            //{
            //    if (curr.posFxTimeAux < dt)
            //        curr.posFxAux = FxAux.None;
            //    else
            //        curr.posFxTimeAux -= dt;
            //}

            if (posFx != PosFx.None)
            {
                if (curr.posFxTime < dt)
                {
                    var que = curr.posFxQueue;

                    if (que == PosFx.None)
                    {
                        posFx = PosFx.None;
                        //curr.posFxAux = curr.posFxQueueAux;
                    }
                    else
                    {
                        foreach (var posFxVal in posFxValues)
                        {
                            if ((que & posFxVal) != 0)
                            {
                                posFx = posFxVal;
                                que &= ~posFxVal;
                                break;
                            }
                        }
                        curr.posFxTime = curr.posFxTimeBase;
                        curr.posFxQueue = que;
                    }
                    curr.posFx = posFx;
                }
                else
                {
                    curr.posFxTime -= dt;
                }
            }


            // --- Rotation ---

            var rotAxes = cfg.rotAxes;

            if (rotAxes == Axis.All)
            {
                // --- Aux Effects ---
                if (curr.rotFxAux != FxAux.None)
                {
                    if (curr.rotFxTimeAux < dt)
                        curr.rotFxAux = FxAux.None;
                    else
                        curr.rotFxTimeAux -= dt;
                }

                // --- Main Effects ---
                if (curr.rotFx != RotFx.None)
                {
                    if (curr.rotFxTime < dt)
                    {
                        curr.rotFx = RotFx.None;

                        curr.rotFxAux = curr.rotFxAuxQue;
                        curr.rotFxTimeAux = curr.rotFxTimeAuxQue;
                        curr.rotFxTimeAuxInv = curr.rotFxTimeAuxQueInv;                        
                    }
                    else
                        curr.rotFxTime -= dt;

                }
            }
            else
            {
                var rotFxTime = curr.rotFxTimeAxial;

                foreach (var axis in axisValues)
                {
                    if ((rotAxes & axis) == 0) continue;

                    var idx = (int)axis >> 1;

                    // --- Aux Effects ---
                    if (curr.rotFxAxialAux[idx] != FxAux.None)
                    {
                        if (curr.rotFxTimeAxialAux[idx] < dt)
                            curr.rotFxAxialAux[idx] = FxAux.None;
                        else
                            curr.rotFxTimeAxialAux[idx] -= dt;
                    }

                    // --- Main Effects ---
                    if (curr.rotFxAxial[idx] != RotFx.None)
                    {
                        if (rotFxTime[idx] < dt)
                        {
                            curr.rotFxAxial[idx] &= RotFx.None;
                            curr.rotFxAxialAux[idx] = curr.rotFxAxialAuxQue[idx];
                            curr.rotFxTimeAxialAux[idx] = curr.rotFxTimeAxialAuxQue[idx];
                            curr.rotFxTimeAxialAuxQueInv[idx] = curr.rotFxTimeAxialAuxQueInv[idx];

                        }
                        else
                        {
                            curr.rotFxTimeAxial[idx] -= dt;
                        }
                    }
                }
            }
        }

        protected void UpdatePosTracking(ref Previous prev, ref Current curr, float dtInv)
        {
            // Orientations can be contaminated if the bone isn't reset by animator on each frame,
            // here we figure out what kind of a bone we are dealing with
            // and extract clean measurements without our contaminations.

            // If someone else will try to adjust dynamically the same bone,
            // those calculations will fall apart for bones that aren't reset by the animator.
            // Can be fixed with increased sampling through out the frame,
            // but currently there is no such need, so we avoid extra convolution.

            // On second thought, even if there will be another plugin like this,
            // for as long as that plugin does the same -
            // checks out for contamination and removes own influence, we can coexists in a perfect harmony.


            // Early Update() to ~12000 order LateUpdate() state comparison.
            var localPos = transform.localPosition;
            var localPosOnUpdate = prev.localPos;

            var x = localPos.x != localPosOnUpdate.x;
            var y = localPos.y != localPosOnUpdate.y;
            var z = localPos.z != localPosOnUpdate.z;

            Vector3 cleanDelta;
            Vector3 cleanPos;
            var currPos = transform.position;


            // --- Delta position ---


            // --- Reset by the animator ---

            if (x && y && z)
            {
                cleanPos = currPos;
                cleanDelta = transform.InverseTransformPoint(prev.posClean);
            }

            // --- Isn't reset by the animator ---

            else if (!x && !y && !z)
            {
                cleanPos = transform.TransformPoint(-prev.posOffset);
                cleanDelta = transform.InverseTransformDirection(prev.posClean - cleanPos);
            }

            // --- The Illusion way ---

            else
            {
                var posOffset = new Vector3(
                    x ? 0f : prev.posOffset.x,
                    y ? 0f : prev.posOffset.y,
                    z ? 0f : prev.posOffset.z
                    );

                cleanPos = transform.TransformPoint(-posOffset);

                //cleanPos = new Vector3(
                //    x ? currPos.x : cleanPos.x,
                //    y ? currPos.y : cleanPos.y,
                //    z ? currPos.z : cleanPos.z
                //    );

                var vecDynamic = transform.InverseTransformPoint(prev.pos);
                var vecStatic = transform.InverseTransformDirection(prev.posClean - cleanPos);

                cleanDelta = new Vector3(
                    x ? vecDynamic.x : vecStatic.x,
                    y ? vecDynamic.y : vecStatic.y,
                    z ? vecDynamic.z : vecStatic.z
                    );
            }
            //AniMorphPlugin.Logger.LogDebug($"[{transform.name}] " +
            //    $"dynamic({x},{y},{z}) dynamicRot[{prev.localRot != transform.localRotation}) " +
            //    //$"prevLocalRot[{prev.localRot.eulerAngles}] localRot[{transform.localRotation.eulerAngles}] " +
            //    //$"cleanDeltaPos({cleanDeltaPos.x:F3},{cleanDeltaPos.y:F3},{cleanDeltaPos.z:F3}) " +
            //    //$"cleanPos({cleanPos.x:F3},{cleanPos.y:F3},{cleanPos.z:F3}) " +
            //    //$"prevCleanPos({prev.cleanPos.x:F3},{prev.cleanPos.y:F3},{prev.cleanPos.z:F3}) " +
            //    //$"currPos({currPos.x:F3},{currPos.y:F3},{currPos.z:F3}) " +
            //    $"");

            var cleanDeltaLen = cleanDelta.magnitude;

            curr.posCleanDelta = cleanDelta;
            curr.posCleanDeltaLen = cleanDeltaLen;
            curr.posCleanDeltaTotalLen += cleanDeltaLen * dtInv;

            prev.posClean = cleanPos;
            prev.pos = currPos;
        }

        //protected void UpdateVelocityShock(ref Config cfg, ref Current curr, ref Previous prev, float dt, float dtInv)
        //{
        //    // A simple velocity, based on movements of a transform without our interference.
        //    var velDelta = curr.posCleanDelta - prev.posCleanDelta;

        //    curr.velCleanDelta = velDelta;

        //    if (curr.posFreeze || curr.posImpulse || curr.posBleed)
        //        return;


        //    // --- Shock detection --- 

        //    var velDot = Vector3.Dot(velDelta, prev.velCleanDelta);

        //    var velDeltaLen = velDelta.magnitude * dtInv;

        //    var isDot = velDot < 0f;

        //    if ((showDebug_2 & Effect.Pos) != 0)
        //        AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – " +
        //            $"UpdateVelocityShock: " +
        //            $"velDot[{velDot:F5}] " +
        //            $"velDeltaLen[{velDeltaLen:F3}] " +
        //            $"velDot[{velDot:F3}] < 0 [{velDot < 0f}] " +
        //            $"");
        //    if ((advDebug_2 & Effect.Pos) != 0 && velDot < 0f)
        //        Time.timeScale = 0f;

        //    //if (velDeltaLen > cfg.posShockThreshold || (isDot && (velDeltaLen > cfg.posShockThreshold * OneThird)))
        //    //{
        //    //    //var shockPower = Mathf.Pow(Mathf.Sqrt(cleanVelDeltaSqrLen), 1.2f);
        //    //    //velocity += cleanVelDelta.normalized * shockPower * shockFactor;

        //    //    //prev.velocity += cleanVelDelta * cfg.posShockStr;
        //    //    // Inverse target scale.
        //    //    // TODO. Add pseudo vec2 option for thighs and such.
        //    //    //prev.sclTarget = vecOne - (prev.sclTarget - vecOne);

        //    //    //var fpsFactor = dtInv * (1f / 60f);
        //    //    var animFactor = animLen; // * (1f / 2.25f); // * (fpsFactor * fpsFactor);
        //    //    // TODO Add slowdown instead of freeze?
        //    //    curr.posBleedTime = cfg.bleedLen * animFactor;
        //    //    curr.posBleed = true;

        //    //    //if (cleanVelDeltaLen > cfg.posFreezeThreshold || isDot)
        //    //    //{
        //    //        curr.posShockTime = cfg.freezeLen * animFactor;
        //    //    curr.posShock = true;

        //    //        //AniMorphPlugin.Logger.LogWarning($"[{transform.name}] " +
        //    //        //    $"Freeze[{curr.shockTime:F4}]! scaleFactor[{scaleFactor:F3}] fpsFactor[{fpsFactor}] projectDot[{projectDot < 0f}]" +
        //    //        //    $"");
        //    //    //}
        //    //    //else
        //    //    //{

        //    //    //    AniMorphPlugin.Logger.LogInfo($"[{transform.name}] " +
        //    //    //        $"Shock[{curr.shockTime:F4}]! scaleFactor[{scaleFactor:F3}] fpsFactor[{fpsFactor}] projectDot[{projectDot < 0f}]" +
        //    //    //        $"");
        //    //    //}
        //    //}
        //}


        #endregion


        #region Position


        protected Vector3 GetPosOffset(ref Config cfg, ref Current curr, ref Previous prev, float dt, float dtInv, float animSpeed, float animSpeedInv, float animSpeedF, float amplFactor, float freqStep)
        {
            var posDeltaLen = curr.posCleanDeltaLen;
            var posDelta = curr.posCleanDelta;

            var noiseType = cfg.noiseTypePos;

#if DEBUG
            _dev.f1 = amplFactor;
            _dev.f2 = freqStep;
#endif
            // --- Corrupt delta position ---

            if ((noiseType & NoiseType.Delta) != 0f)
            {
#if DEBUG
                var oldPosDelta = posDelta;
#endif
                var noiseVec = curr.noisePosDelta;
                var vec = GetPerlinVec3(noiseVec, cfg.noiseAmplPos_NonFlat * amplFactor, freqStep);

                posDelta = Quaternion.Euler(vec) * posDelta;

                curr.noisePosDelta = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
#if DEBUG
                _dev.v1 = posDelta - oldPosDelta;
#endif
            }

            var velOffset = prev.velOffset + posDelta;
            var velOffsetSqLen = velOffset.sqrMagnitude;


            // --- Clamp length ---

            if (velOffsetSqLen > (PosCeil * PosCeil))
            {
                var len = Mathf.Sqrt(velOffsetSqLen);
                // t = len / ceil
                var t = len * (1f / PosCeil);

                // (1..0)
                var newLenFactor = 2f / (1f + t);

                velOffset *= newLenFactor;
                posDeltaLen *= newLenFactor;

                if ((showDebug_1 & Effect.Pos) != 0 ||(showDebug_2 & Effect.Pos) != 0 || (showDebug_3 & Effect.Pos) != 0)
                    AniMorphPlugin.Logger.LogInfo($"[{transform.name}] – GetPosOffset: " +
                        $"Clamp! " +
                        $"len({len:F2}), t({t:F2}), newLenFactor({newLenFactor:F2}) " +
                        $"");
            }

            var prevVel = prev.vel;
            var fx = curr.posFx;
            var fx_t = curr.posFxTime * curr.posFxTimeInv;
            var fx_t_inv = 1f - fx_t;
            var fx_str = cfg.posFxStr;

            var posDeltaLenFactor = 1f - (1f / (1f + posDeltaLen * dtInv * 5f));

            // From previous frame.
            var velF = curr.velFactor;
            velF = Mathf.MoveTowards(velF, posDeltaLenFactor, dt * (1f + velF));

            var springF = velOffset * -((cfg.velSpringBase + (cfg.velSpringScl * velF)) * dt);

            var dampingF = prevVel * ((cfg.velDampingBase + (cfg.velDampingScl * velF)) * dt);

            var accelRate = 1f;

            if ((fx & PosFx.Impulse) != 0)
            {
                var f = SmoothStepN(fx_t) * velF * fx_str * (animSpeedF * 2f);
                var f1 = 1f + f;
                var f2 = (1f - f) * (1f - f);

                springF  *= f1;
                dampingF *= f2; 

                if (_dev.state_5)
                    accelRate *= f1;
            }

            // --- Corrupt damping ---

            if((noiseType & NoiseType.Damping) != 0f)
            {
#if DEBUG
                var oldDampingF = dampingF;
#endif
                var noiseVec = curr.noisePosDamp;
                var vec = GetPerlinVec3(noiseVec, cfg.noiseAmplPos_NonFlat * amplFactor, freqStep);

                dampingF = Quaternion.Euler(vec) * dampingF;

                curr.noisePosDamp = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
#if DEBUG
                _dev.v2 = dampingF - oldDampingF;
#endif
            }

            var accel = springF - dampingF;


            // --- Add flat noise ---

            if ((noiseType & NoiseType.Flat) != 0f)
            {
                var noiseVec = curr.noisePosFlat;
                var vec = GetPerlinVec3(noiseVec, cfg.noiseAmplPos * amplFactor, freqStep);

                accel += vec;

                curr.noisePosFlat = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
                _dev.v3 = vec;
            }

            var vel = prevVel + accel;


            //  --- Velocity Reverse ---

            var velDot = Vector3.Dot(vel, prevVel);

            var dotIncrease = velDot > prev.velDot;

            var posFxCfg = cfg.posFx;

            if (dotIncrease && posFxCfg != 0 && !prev.velDotInc)
            {
                fx_t = 1f;
                fx_t_inv = 0f;

                var len = cfg.posFxLen * velF * animSpeedInv;

                curr.posFxTime = curr.posFxTimeBase = len;
                curr.posFxTimeInv = 1f / len;


                //var auxTime = len * animSpeedInv;
                //curr.posFxTimeAux = auxTime;
                //curr.posFxTimeAuxInv = 1f / ((len + dt) * animSpeedInv);
                //curr.posFxQueueAux = _dev.posFxAux;


                foreach (var fxValue in posFxValues)
                {
                    if ((posFxCfg & fxValue) != 0)
                    {
                        curr.posFx = fxValue;
                        fx = fxValue;
                        posFxCfg &= ~fxValue;
                        break;
                    }
                }
                curr.posFxQueue = posFxCfg;

                if ((fx & PosFx.Impulse) != 0)
                {
                    // TODO.
                    // This non-normalized animSpeedFactor will result in an absolute wonder
                    // for the Omega ADHD folks (anim speed > 3, aka non-native in game), too bad.
                    var f = velF * fx_str * (animSpeedF * 2f);
                    var f1 = 1f + f;
                    var f2 = f * f;

                    // vel + (dampingF + springF) * f
                    // It removes from velocity damping with coef (1 - f) and adds extra spring with coef (f).
                    vel += (dampingF * f2) + (springF * f1);

                    if (_dev.state_5)
                        accelRate *= 1f + f;
                }


                if ((showDebug_2 & Effect.Pos) != 0)
                    AniMorphPlugin.Logger.LogInfo($"[{transform.name}] – GetPosOffset: " +
                                    $"Reverse Moment! " +
                        $"lenF[{velF * animSpeedInv:F2})] " +
                        $"velF[{velF:F2}] " +
                        $"animSpeedF[{animSpeedF:F2}]" +
                        $"");

            }
#if DEBUG
            if ((showDebug_2 & Effect.Pos) != 0)
            {
                if ((fx & PosFx.Freeze) != 0)
                {
                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetPosOffset: " +
                        $"Freeze[t({fx_t:F2})] " +
                        $"");
                }
                else if ((fx & PosFx.Slow) != 0)
                {
                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetPosOffset: " +
                        $"Slow[t({fx_t:F2}), f({(fx_t_inv + (fx_t_inv * fx_t_inv * fx_t_inv * fx_t_inv - fx_t_inv) * fx_str):F2})] " +
                        $"");
                }
                else if ((fx & PosFx.Impulse) != 0)
                {
                    var f = SmoothStepN(fx_t) * velF * fx_str * (animSpeedF * 2f);
                    var f1 = 1f + f;
                    var f2 = (1f - f) * (1f - f);

                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetPosOffset: " +
                        $"Impulse[t({fx_t:F2}), f({f:F2}), f1({f1:F2}), f2({f2:F2})] " +
                        $"");
                }
                //if ((curr.posFxAux & FxAux.Bleed) != 0)
                //{
                //    var tAux = curr.posFxTimeAux * curr.posFxTimeAuxInv;

                //    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetPosOffset: " +
                //        $"Bleed[t({tAux:F2}), f({1f - SmoothStepN(tAux) * fx_str * velF:F2})] " +
                //        $"");
                //}
            }

#endif

            // --- Bleed velocity ---

            //if (curr.posFxAux == FxAux.Bleed)
            //    vel *= 1f - SmoothStepN(curr.posFxTimeAux * curr.posFxTimeAuxInv) * fx_str * velF;

            var result =
                (fx & PosFx.Freeze) != 0 ? velOffset :
                (fx & PosFx.Slow)   != 0 ? velOffset + vel * (dt * (1f + velF) * (fx_t_inv + (fx_t_inv * fx_t_inv * fx_t_inv * fx_t_inv - fx_t_inv) * fx_str)) :
                                           velOffset + vel * (dt * (1f + velF) * accelRate);

            prev.vel = vel;
            prev.velOffset = result;
            prev.velDot = velDot;
            prev.velDotInc = fx != 0 || dotIncrease;

            // Storing it in previous makes it awkward to access for other methods in later calculations.
            curr.velFactor = velF;
#if DEBUG
            if ((showDebug_1 & Effect.Pos) != 0)
                AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetPosOffset: " +
                    $"velOffset({velOffset.x:F3},{velOffset.y:F3},{velOffset.z:F3}) " +
                    $"result({result.x:F3},{result.y:F3},{result.z:F3}) " +
                    $"vel({vel.x:F3},{vel.y:F3},{vel.z:F3}) " +
                    $"springF({springF.x:F3},{springF.y:F3},{springF.z:F3}), " +
                    $"dampingF({dampingF.x:F3},{dampingF.y:F3},{dampingF.z:F3}) " +
                    $"velFactor[{(velF):F3}] " +
                    $"posDeltaLen[{posDeltaLen:F3}] " +
                    $"velDot[{velDot:F5}] " +
                    $"");
#endif
            return result;
        }


        #endregion


        #region Rotation


        protected Quaternion GetCleanLocalRot(ref Previous prev)
        {
            // ABMX uses rotOffset to rotate a transform in its local space,
            // i.e. currRot = currRot * offset, therefore prevRot = Inverse(offset) * currRot


            var currLocalRot = transform.localRotation;
            var prevLocalRot = prev.localRot;
            var isDynamic = 
                   currLocalRot.x != prevLocalRot.x
                || currLocalRot.y != prevLocalRot.y
                || currLocalRot.z != prevLocalRot.z
                || currLocalRot.w != prevLocalRot.w;

            if (!isDynamic)
            {
                var inverseOffset = Quaternion.Inverse(Quaternion.Euler(prev.rotOffset));

                // It should be the commented way, but seems like uncommented is what actually works.
                //return inverseOffset * currLocalRot;
                return currLocalRot * inverseOffset;
            }
            else
                return currLocalRot;
        }

        private void UpdateAnimRot(bool isDynamic)
        {
            ref var curr = ref current;

            if (curr.isAnimRot != isDynamic)
            {
                curr.isAnimRot = isDynamic;
                UpdateRotCollectBaseline(isDynamic);
            }
        }

        protected virtual Vector3 GetRotOffset(ref Config cfg, ref Current curr, ref Previous prev, 
            float dt, float dtInv, float animSpeed, float animSpeedInv, float animSpeedF, float amplFactor, float freqStep)
        {
            // After god knows how many iterations,
            // the current sophisticated and hard to understand one works like a charm,
            // with all the elegance and responsiveness I want from it,
            // tried to return back to the most basic, dumbed down one but it glitches and ugly,
            // therefore !!!We Stick With This One!!!, even though modifying it is a huge pain.

            // Possible direction.
            // Separate the torque into primary and secondary so that some effects won't pollute main torque.

            // --- Clean Current Rotation ---

            var currCleanRot = transform.rotation;
            var currLocalRot = transform.localRotation;
            var prevLocalRot = prev.localRot;

            // We want to know if anybody has done anything to this quaternion,
            // not just ~approx orientation comparison.
            var isStatic = 
                   currLocalRot.x == prevLocalRot.x
                && currLocalRot.y == prevLocalRot.y
                && currLocalRot.z == prevLocalRot.z
                && currLocalRot.w == prevLocalRot.w;

            if (isStatic)
            {
                if (curr.isAnimRot && ConsecutiveFrameCounter++ > (int)((2f / 60f) * dtInv))
                    UpdateAnimRot(false);

                var inverseOffset = Quaternion.Inverse(Quaternion.Euler(prev.rotOffset));

                currCleanRot = currCleanRot * inverseOffset;

                // It should be the commented way, but seems like uncommented is what actually works.
                //curr.cleanLocalRot = inverseOffset * currLocalRot;
                curr.rotCleanLocal = currLocalRot * inverseOffset;
            }
            else
            {
                if (!curr.isAnimRot && ConsecutiveFrameCounter++ > (int)((2f / 60f) * dtInv))
                    UpdateAnimRot(true);

                curr.rotCleanLocal = currLocalRot;
            }

            var currCleanRotInv = Quaternion.Inverse(currCleanRot);
            curr.rotCleanInv = currCleanRotInv;


            // --- Average Angle ---

            var avgAngle = Quaternion.Angle(currCleanRot, prev.cleanRot) * dtInv;
            prev.cleanRot = currCleanRot;

            var prevAvgAngle = prev.rotAvgAngle;
            avgAngle = Mathf.MoveTowards(prevAvgAngle, avgAngle, dt * (30f + prevAvgAngle));

            prev.rotAvgAngle = avgAngle;


            // --- Angle Factor ---
            var angF_inv = 1f / (1f + (avgAngle * RotCeilDegInv));
            var angF = 1f - angF_inv;

            // Global delta between clean current rotation and rotation we setup in the previous frame.
            var prevTorqueOffset = prev.torqueOffset;
            var delta = currCleanRot * Quaternion.Inverse(prevTorqueOffset);


            var noiseType = cfg.noiseTypeRot;
            var rotRate = cfg.rotRate;
            var prevTorque = prev.torque;

            // --- Corrupt delta rotation ---

            if ((noiseType & NoiseType.Delta) != 0f)
            {
                var noiseVec = curr.noiseRotDelta;
                var euler = GetPerlinVec3(noiseVec, cfg.noiseAmplRot * amplFactor, freqStep);

                delta = delta * Quaternion.Euler(euler);

                curr.noiseRotDelta = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
                _dev.q2e = euler;
            }

            // --- Normal Rotation ---
            if (cfg.rotAxes == Axis.All)

            {
                var absDeltaW = Mathf.Abs(delta.w);
                var isClampFrame = absDeltaW < RotCeilCos;

                // --- Angle Clamp ---

                if (isClampFrame)
                {
                    // (1..0)
                    // Visual – https://www.desmos.com/calculator/csuuf6egla ('t' is in degrees).
                    var t = 2f / (1f + (Mathf.Acos(absDeltaW) * 2f * RotCeilRadInv));

                    delta = Quaternion.Slerp(Quaternion.identity, delta, t);

                    // Angle is too big for the trick, it results in highly noticeable artifacts.
                    //#if KK
                    //                        delta = LBUtilsMath.Normalize(
                    //#else
                    //                        delta = Quaternion.Normalize(
                    //#endif
                    //                        new Quaternion(
                    //                                delta.x * t,
                    //                                delta.y * t,
                    //                                delta.z * t,
                    //                                1f + (delta.w - 1f) * t
                    //                                )
                    //                            );
                    //                    }

                    prevTorqueOffset = Quaternion.Inverse(delta) * currCleanRot;


#if DEBUG
                    // Clamps cost about the same as the rest of rotation method,
                    // so we should avoid them where possible.
                    if ((showDebug_1 & Effect.Rot) != 0 || (showDebug_2 & Effect.Rot) != 0 || (showDebug_3 & Effect.Rot) != 0)
                        AniMorphPlugin.Logger.LogInfo($"[{transform.name}] GetRotOffset: " +
                            $"Clamp[absW({absDeltaW:F2}) angle({Mathf.Acos(absDeltaW) * (2f * Mathf.Rad2Deg):F1}) t({t:F2})" +
                            $"");
#endif  
                }


                // --- Torque Calculations ---

                delta.ToAngleAxis(out var angle, out var axis);

                if (angle > 180f)
                    angle -= 360f;

                var absAngle = Mathf.Abs(angle);

                var accel = vecZero;
                var velF = curr.velFactor;
                var angF_velF = angF + (velF - angF) * 0.5f;

                if (!float.IsInfinity(axis.x))
                {
                    var angVel = axis * angle;

                    var slowDelta = Vector3.Lerp(prev.rotSlowDelta, angVel, cfg.rotSlowSmooth * dt);
                    var fastDelta = Vector3.Lerp(prev.rotFastDelta, angVel, cfg.rotFastSmooth * dt);

                    var targetVel = Vector3.Lerp(slowDelta, fastDelta, cfg.rotHighFreqInf);

                    accel = targetVel * ((cfg.rotSpringBase + (cfg.rotSpringScl * angF)) * dt);

                    prev.rotSlowDelta = slowDelta;
                    prev.rotFastDelta = fastDelta;
                }

                var dampingF = prevTorque * -((cfg.rotDampingBase + (cfg.rotDampingScl * angF)) * dt);


                if ((noiseType & NoiseType.Damping) != 0f)
                {
                    var noiseVec = curr.noiseRotDamp;
                    var euler = GetPerlinVec3(noiseVec, cfg.noiseAmplRot * amplFactor, freqStep);

                    dampingF = Quaternion.Euler(euler) * dampingF;

                    curr.noiseRotDelta = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
                    _dev.q3e = euler;
                }

                var fx = curr.rotFx;
                var fx_aux = curr.rotFxAux;
                var fx_t = curr.rotFxTime * curr.rotFxTimeInv;
                var fx_t_inv = 1f - fx_t;
                var fx_str = cfg.rotFxStr;

                // During stabilization add extra damping directly to the torque,
                // as damping may be modified by the following after primary effects.
                if (fx_aux == FxAux.Stabilize)
                {
                    var f = 1f - SmoothStepN(curr.rotFxTimeAux * curr.rotFxTimeAuxInv);
                    prevTorque += dampingF * (f * (angF_inv * absAngle * RotCeilDegInv * _dev.factor_2) + _dev.f4);

                    //if (_dev.state_5)
                    //    rotRate *= 1f + (f1 * _dev.factor_5);
                }

                // TODO.
                // Progress smoothing via smooth step might be not optimal for this case.
                if (fx == RotFx.Impulse)
                {
                    var f1 = SmoothStepN(fx_t);
                    var f1f = f1 * angF * fx_str;

                    dampingF *= 1f - f1;
                    accel *= 1f + f1f;

                    if (_dev.state_5)
                        rotRate *= 1f + f1f;
                }
                else if (fx == RotFx.Wobble)
                {
                    var f = SmoothStepN(fx_t) * angF_velF * fx_str * animSpeedF * 2f;

                    dampingF = vecZero; // f2;
                    accel *= 1f + f;

                    if (_dev.state_5)
                        rotRate *= 1f + f;
                }

                // --- Add corruption via noise ---

                if ((noiseType & NoiseType.Flat) != 0)
                {
                    var noiseVec = curr.noiseRotFlat;
                    var euler = GetPerlinVec3(noiseVec, cfg.noiseAmplRot * amplFactor, freqStep);

                    accel += euler;

                    curr.noiseRotFlat = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
                    _dev.q1e = euler;
                }


                var torque = prevTorque + (accel + dampingF);


                // --- Torque Reverse Moment ---

                var dot = Vector3.Dot(torque, prevTorque);

                var dotInc = dot > prev.torqueDot;
                if (dotInc)
                {
                    if (!prev.torqueDotInc)
                    {
                        //if (prev.torqueHigh)
                        //{
                        // Rotational effects don't like to work together, so it's better to offer them one at a time.
                        // Freeze wants bleed, non negotiable;
                        // Slow wants to be alone completely;
                        // 
                        fx = cfg.rotFx;
                        fx_t = 1f;
                        fx_t_inv = 0f;
                        var len = cfg.rotFxLen * animSpeedInv * (angF * 2f);

                        if (len > dt)
                        {
                            curr.rotFxTimeAuxQue = len * animSpeedInv;
                            // (len + dt) is a way to avoid initial zero step of aux effect that follows main effect.
                            curr.rotFxTimeAuxQueInv = 1f / ((len + dt) * animSpeedInv);


                            if (fx == RotFx.Impulse)
                            {
                                curr.rotFxAuxQue = _dev.rotFxAux;
                                var f = angF * fx_str * animSpeedF;

                                torque += -dampingF + (accel * f);

                                if (_dev.state_5)
                                    rotRate *= 1f + f;
                            }
                            else if (fx == RotFx.Wobble)
                            {
                                curr.rotFxAuxQue = _dev.rotFxAux;

                                var f = angF * fx_str * animSpeedF * 2f;

                                // Apply effect to this frame by removing damping from torque and applying extra factored spring force.
                                // Inject force without velocity factor on initial frame to feel more like "punch".
                                //torque += -dampingF + (accel * (f1 * angleFactor * fxStr * (TwoThirds + (animSpeed * OneThird))));
                                torque += -dampingF + (accel * f);

                                // Send torque haywire as the result of impact.     
                                var randRot = Quaternion.AngleAxis(
                                    Random.value * f * _dev.factor_1,
                                    Random.onUnitSphere);

                                torque = randRot * torque;

                                if (_dev.state_5)
                                    rotRate *= 1f + f;

                            }
                            else if (fx == RotFx.Freeze)
                            {
                                curr.rotFxAuxQue = _dev.rotFxAux;
                            }
                            else if (fx == RotFx.Slow)
                            {
                                curr.rotFxAuxQue = _dev.rotFxAux;
                            }

                            curr.rotFx = fx;
                            curr.rotFxTime = len;
                            curr.rotFxTimeInv = 1f / len;
#if DEBUG
                            if ((showDebug_1 & Effect.Rot) != 0 || (showDebug_2 & Effect.Rot) != 0)
                                AniMorphPlugin.Logger.LogInfo($"[{transform.name}] – GetRotOffset: " +
                                    $"Reverse Moment! " +
                                    $"lenF[{animSpeedInv * (angF * 2f):F2})] " +
                                    $"angF[{angF:F2}] " +
                                    $"velF[{velF:F2}] " +
                                    $"angF_velF[{angF_velF:F2}]" +
                                    $"animSpeedF[{animSpeedF:F2}]" +
                                    $"");

                            if ((advDebug_1 & Effect.Rot) != 0)
                                Time.timeScale = 0f;
#endif
                        }
                    }
                }


#if DEBUG
                if ((showDebug_2 & Effect.Rot) != 0)
                {
                    string auxFxLog = String.Empty;

                    if (fx_aux == FxAux.Stabilize)
                    {
                        var t = curr.rotFxTimeAux * curr.rotFxTimeAuxInv;
                        var f = (1f - SmoothStepN(t)) * angF_inv * absAngle * RotCeilDegInv * _dev.factor_2 + _dev.f4;

                        auxFxLog = $"— Stabilize[t({t:F2} - {curr.rotFxTimeAux:F2}), f({f:F2})]";
                    }
                    else if (fx_aux == FxAux.Bleed)
                    {
                        var t = curr.rotFxTimeAux * curr.rotFxTimeAuxInv;

                        auxFxLog = $"— Bleed[t({t:F2} - {curr.rotFxTimeAux:F2}), f({1f - (SmoothStepN(t) * fx_str * angF):F2})]";
                    }


                    if (fx == RotFx.Freeze)
                    {
                        AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetRotOffset: " +
                            $"Freeze[t({fx_t:F2} - {curr.rotFxTime:F2})] {auxFxLog} " +
                            $"");
                    }
                    else if (fx == RotFx.Slow)
                    {
                        AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetRotOffset: " +
                            $"Slow[t({fx_t:F2} - {curr.rotFxTime:F2}), f({(fx_t_inv + (fx_t_inv * fx_t_inv * fx_t_inv * fx_t_inv - fx_t_inv) * fx_str):F2})] {auxFxLog}");
                    }
                    else if (fx == RotFx.Impulse)
                    {
                        var f = SmoothStepN(fx_t) * angF_velF * fx_str * animSpeedF;

                        AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetRotOffset: " +
                            $"Impact[t({fx_t:F2} - {curr.rotFxTime:F2}), f({f:F2}) angF({angF:F2}) angF_velF({angF_velF:F2}) rRate({rotRate:F2})] {auxFxLog}");
                    }
                    else if (fx == RotFx.Wobble)
                    {
                        var f = SmoothStepN(fx_t) * angF_velF * fx_str * animSpeedF * 2f;

                        AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetRotOffset: " +
                            $"Ripple[t({fx_t:F2} - {curr.rotFxTime:F2}) f({f:F2}) angF({angF:F2}) angF_velF({angF_velF:F2}) rRate({rotRate:F2})] {auxFxLog}");
                    }
                    else if (fx_aux != FxAux.None)
                    {
                        AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetRotOffset: " +
                            $"{auxFxLog}");
                    }
                }
#endif

                // --- Bleed ---

                // Torque bleeds only when no other effects are active.
                if (fx_aux == FxAux.Bleed)
                {
                    torque *= 1f - (SmoothStepN(curr.rotFxTimeAux * curr.rotFxTimeAuxInv) * fx_str * angF);
                }
                    

                // Supposed to be far more stable then Euler angles, can't observe any difference visually.
                //    Quaternion.AngleAxis(angVelocityLen * dt * cfg.rotRate, angVel * (1f / angVelocityLen)) * prev.adjustedRot;

                var torqueOffset =
                    (fx == RotFx.Freeze) ? prevTorqueOffset : 
                    (fx == RotFx.Slow)   ? Quaternion.Euler(torque * (dt * rotRate * (fx_t_inv + (fx_t_inv * fx_t_inv * fx_t_inv * fx_t_inv - fx_t_inv) * fx_str))) * prevTorqueOffset
                                         : Quaternion.Euler(torque * (dt * rotRate)) * prevTorqueOffset;

                prev.torque = torque;
                prev.torqueOffset = torqueOffset;
                prev.torqueDot = dot;
                prev.torqueDotInc = dotInc || fx != 0;

                var result = currCleanRotInv * torqueOffset;
#if DEBUG
                if ((showDebug_1 & Effect.Rot) != 0)
                {                    
                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetRotOffset: " +
                        $"torque({torque}) " +
                        $"accel({accel}) " +
                        $"dampingF({dampingF}) " +
                        $"absAng({absAngle:F0}] " +
                        $"avgAng[{avgAngle:F0}] " +
                        $"angF[{angF:F1}] " +
                        $"rotRate[{rotRate:F1}] " +
                        $"dot[{dotInc}({dot:F0})] " +
                        $"");
                }
#endif
                return result.eulerAngles;
            }
            else
            {
                var rotAxes = cfg.rotAxes;

                foreach (var axis in axisValues)
                {
                    if ((rotAxes & axis) == 0) continue;
                    
                    delta = GetAxialTorque(ref cfg, ref curr, ref prev, delta, currCleanRot, axis, angF, angF_inv, dt, dtInv, animSpeedF, animSpeedInv, amplFactor, freqStep);
                    
                }

                var adjustedRot = delta * prev.torqueOffset;

                var result = currCleanRotInv * adjustedRot;

                prev.torqueOffset = adjustedRot;

                return result.eulerAngles;
            }
        }

        private Quaternion GetAxialTorque(
            ref Config cfg, ref Current curr, ref Previous prev, 
            Quaternion delta, Quaternion currCleanRot, Axis axis, 
            float angF, float angF_inv, float dt, float dtInv, float animSpeedF, float animSpeedInv, float amplFactor, float freqStep)
        {
            var idx = (int)axis >> 1;
            var prevTorqueAngle = prev.torque[idx];
            var currFx = curr.rotFxAxial[idx];
            var currFxAux = curr.rotFxAxialAux[idx];
            var noiseType = cfg.noiseTypeRot;
            var currFxT = curr.rotFxTimeAxial[idx] * curr.rotFxTimeAxialInv[idx];
            var velF = curr.velFactor;
            var angF_velF = angF + (velF - angF) * 0.5f;
            var rotRate = cfg.rotRate;
            var fxStr = cfg.rotFxStr;

            //if ((fx & RotFx.Bleed) != 0)
            //    prevTorque *= 1f - (cfg.rotBleedStr * dt);

            var twistAxisN = axis switch
            {
                Axis.X => transform.right,
                Axis.Y => transform.up,
                Axis.Z => transform.forward,
                _ => throw new NotImplementedException(nameof(axis))
            };

            var twist = ExtractTwist(delta, twistAxisN);
            var swing = delta * Quaternion.Inverse(twist);


            // --- Shock ---

            //            if (curr.axisShockTime[idx] > 0f)
            //            {
            //                curr.axisShockTime[idx] -= dt;

            //                return
            //                    // Normalization is necessary as quaternions often are very tiny,
            //                    // and multiplying them consecutively will result in precision errors over time,
            //                    // which quickly leads to the corruption.
            //#if KK
            //                    LBUtilsMath.Normalize(swing * Quaternion.Euler(prevTorque * (dt * cfg.rotRate)));
            //#else
            //                    Quaternion.Normalize(swing * Quaternion.Euler(prevTorque * (dt * cfg.rotRate)));
            //#endif
            //            }


            // --- Angle Clamp ---
            var absTwistW = Mathf.Abs(twist.w);
            var isClampFrame = absTwistW < RotCeilCos;

            if (isClampFrame)
            {
                var twistAngleRad = Mathf.Acos(absTwistW) * 2f;
                // (1..0)
                // Visual – https://www.desmos.com/calculator/csuuf6egla ('t' is in degrees).
                var t = 2f / (1f + (Mathf.Acos(absTwistW) * (2f * RotCeilRadInv)));

                twist = Quaternion.Slerp(Quaternion.identity, twist, t);

                // Rotation can't be tiny if we clamp it, therefore no need for normalization/anti-corruption safety.
                delta = swing * twist;

                prev.torqueOffset = Quaternion.Inverse(delta) * currCleanRot;

#if DEBUG
                if ((showDebug_1 & Effect.Rot) != 0 || (showDebug_2 & Effect.Rot) != 0 || (showDebug_3 & Effect.Rot) != 0)
                    AniMorphPlugin.Logger.LogInfo($"[{transform.name}] GetAxialTorque: " +
                        $"Clamp[absW({absTwistW:F2}) angle({Mathf.Acos(absTwistW) * (2f * Mathf.Rad2Deg):F1}) t({t:F2})" +
                        $"");
#endif  
            }

            var sinHalfAngle = (twist.x * twistAxisN.x) + (twist.y * twistAxisN.y) + (twist.z * twistAxisN.z);

            var angle = Mathf.Atan2(sinHalfAngle, twist.w) * (2f * Mathf.Rad2Deg);

            // Atan2() returns expected range, but after additional multiplication it can go off.
            if (angle > 180f)
                angle -= 360f;
            else if (angle < -180f)
                angle += 360f;

            var absAngle = Mathf.Abs(angle);

            if ((noiseType & NoiseType.Flat) != 0)
            {
                var noiseNum = curr.noiseRotFlat[idx];

                var noiseAngle = GetPerlinNum(noiseNum, cfg.noiseAmplRot * amplFactor, freqStep);
                angle += noiseAngle;
                curr.noiseRotFlat[idx] = noiseNum + freqStep;

                _dev.q1e[idx] = noiseAngle;
            }

            var slowDelta = Mathf.LerpUnclamped(prev.rotSlowDelta[idx], angle, cfg.rotSlowSmooth * dt);
            var fastDelta = Mathf.LerpUnclamped(prev.rotFastDelta[idx], angle, cfg.rotFastSmooth * dt);

            var targetVel = Mathf.LerpUnclamped(slowDelta, fastDelta, cfg.rotHighFreqInf);

            var accel = targetVel * ((cfg.rotSpringBase + (cfg.rotSpringScl * angF)) * dt);

            prev.rotSlowDelta[idx] = slowDelta;
            prev.rotFastDelta[idx] = fastDelta;

            var dampingF = prevTorqueAngle * -((cfg.rotDampingBase + (cfg.rotDampingScl * angF)) * dt);


            // Add factored damping on top of everything.
            if ((currFxAux & FxAux.Stabilize) != 0)
            {
                var f = 1f - SmoothStepN(curr.rotFxTimeAxialAux[idx] * curr.rotFxTimeAxialAuxInv[idx]);

                prevTorqueAngle += dampingF * (f * (angF_inv * absAngle * RotCeilDegInv * _dev.factor_2) + _dev.f4);
            }


            if (currFx == RotFx.Impulse)
            {
                var f = SmoothStepN(currFxT) * angF_velF * fxStr;

                dampingF *= 1f - f;
                accel *= 1f + f;

                if (_dev.state_5)
                    rotRate *= 1f + f;
            }
            else if (currFx == RotFx.Wobble)
            {
                var f = SmoothStepN(currFxT) * angF_velF * fxStr * animSpeedF * 2f;

                dampingF = 0f;
                accel *= 1f + f;

                if (_dev.state_5)
                    rotRate *= 1f + f;
            }

            var torqueAngle = prevTorqueAngle + (accel + dampingF);


            var dot = torqueAngle * prevTorqueAngle;
            var dotInc = dot > prev.torqueDotAxial[idx];

            if (dotInc && !prev.torqueDotIncAxial[idx])
            {
                currFx = cfg.rotFx; 
                var len = cfg.rotFxLen * animSpeedInv * (angF * 2f);

                if (len > dt)
                {
                    currFxT = 1f;
                    curr.rotFxTimeAxialAuxQue[idx] = len * animSpeedInv;
                    curr.rotFxTimeAxialAuxQueInv[idx] = 1f / ((len + dt) * animSpeedInv);

                    if (currFx == RotFx.Impulse)
                    {
                        curr.rotFxAxialAuxQue[idx] = _dev.rotFxAux;
                        var f = angF_velF * fxStr * _dev.factor_3;

                        torqueAngle += -dampingF + (accel * f);

                        if (_dev.state_5)
                            rotRate *= 1f + (angF_velF * fxStr);
                    }
                    else if (currFx == RotFx.Wobble)
                    {
                        curr.rotFxAxialAuxQue[idx] = _dev.rotFxAux;
                        // Remove damping and amplify acceleration.
                        //torqueAngle += ((-dampingF + accel) * (angleFactor * fxStr * (TwoThirds + (animSpeed * OneThird))));
                        var f = angF * fxStr * animSpeedF * 2f;

                        torqueAngle += -dampingF + (accel * f);
                        // Add "random" extra torque.
                        // Why not true random? Best guess at this point would be because it looks better?
                        torqueAngle += ((Time.frameCount & 1) == 0 ? 1f : -1f) * Mathf.Max(0f, (f * _dev.factor_1) - absAngle);

                        if (_dev.state_5)
                            rotRate *= 1f + f;
                    }
                    else if (currFx == RotFx.Freeze)
                    {

                        curr.rotFxAxialAuxQue[idx] = _dev.rotFxAux;
                    }
                    else if (currFx == RotFx.Slow)
                    {

                        curr.rotFxAxialAuxQue[idx] = _dev.rotFxAux;
                    }

                    curr.rotFxAxial[idx] = currFx;
                    curr.rotFxTimeAxial[idx] = len;
                    curr.rotFxTimeAxialInv[idx] = 1f / len;


#if DEBUG
                    if ((showDebug_1 & Effect.Rot) != 0 || (showDebug_2 & Effect.Rot) != 0)
                        AniMorphPlugin.Logger.LogInfo($"[{transform.name}] – GetAxialTorque: " +
                            $"Reverse Moment! " +
                            $"lenF[{angF * animSpeedInv:F2})] " +
                            $"angF[{angF:F2}] " +
                            $"angF_velF[{angF_velF:F2}] " +
                            $"absAngle({absAngle:F0}) ");

                    if ((advDebug_1 & Effect.Rot) != 0)
                        Time.timeScale = 0f;
#endif
                }
            }


#if DEBUG
            if ((showDebug_2 & Effect.Rot) != 0)
            {
                var auxFxLog = String.Empty;

                if (currFxAux == FxAux.Stabilize)
                {
                    var t = curr.rotFxTimeAxialAux[idx] * curr.rotFxTimeAxialAuxInv[idx];
                    var f = (1f - SmoothStepN(t)) * (angF_inv * absAngle * RotCeilDegInv * _dev.factor_2 + _dev.f4);

                    auxFxLog = $"— Stabilize[t({t:F2} - {curr.rotFxTimeAxialAux[idx]:F2}), f({f:F2})] ";
                }
                else if (currFxAux == FxAux.Bleed)
                {
                    var t = curr.rotFxTimeAux * curr.rotFxTimeAuxInv;

                    auxFxLog = $"— Bleed[t({t:F2} - {curr.rotFxTimeAux:F2}), f({1f - (SmoothStepN(t) * fxStr * OneThird):F2})] ";
                }


                if (currFx == RotFx.Freeze)
                {
                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetAxialTorque: " +
                        $"Freeze[t({currFxT:F2} - {curr.rotFxTimeAxial[idx]:F2})] {auxFxLog} ");
                }
                else if (currFx == RotFx.Slow)
                {
                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetAxialTorque: " +
                        $"Slow[t({currFxT:F2} - {curr.rotFxTimeAxial[idx]:F2}), f({1f - SmoothStepN(currFxT):F2})] {auxFxLog} ");
                }
                else if (currFx == RotFx.Impulse)
                {
                    var f = SmoothStepN(currFxT) * angF_velF * fxStr * _dev.factor_3;

                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetAxialTorque: " +
                        $"Impact[t({currFxT:F2} - {curr.rotFxTimeAxial[idx]:F2}), f({f:F2}) angF({angF:F2}) angF_velF({angF_velF:F2}) rRate({rotRate:F2})] {auxFxLog} ");
                }
                else if (currFx == RotFx.Wobble)
                {
                    var f = SmoothStepN(currFxT) * angF_velF * fxStr * animSpeedF * 2f;

                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetAxialTorque: " +
                        $"Ripple[t({currFxT:F2} - {curr.rotFxTimeAxial[idx]:F2}) f({f:F2}) angF({angF:F2}) angF_velF({angF_velF:F2}) rRate({rotRate:F2})] {auxFxLog} ");
                }
                else if (currFxAux != FxAux.None)
                {
                    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetAxialTorque: " +
                        $"{auxFxLog} ");
                }
            }
#endif

            prev.torque[idx] = torqueAngle;
            prev.torqueDotAxial[idx] = dot;
            prev.torqueDotIncAxial[idx] = dotInc || currFx != RotFx.None;

            var result =
                // Normalization is necessary as quaternions quite often very tiny,
                // and multiplying them consecutively will result in precision errors over time,
                // which quickly leads to the corruption.
#if KK
                LBUtilsMath.Normalize(swing * Quaternion.Euler(twistAxisN * (torqueAngle * dt * rotRate)));
#else
                Quaternion.Normalize(swing * Quaternion.Euler(twistAxisN * (torqueAngle * dt * rotRate)));
#endif

#if DEBUG
            if ((showDebug_1 & Effect.Rot) != 0)
            {
                var twistEuler = ChangeDegRange(twist.eulerAngles);
                var swingEuler = ChangeDegRange(swing.eulerAngles);
                var deltaEuler = ChangeDegRange(delta.eulerAngles);
                var resultEuler = ChangeDegRange(result.eulerAngles);

                AniMorphPlugin.Logger.LogDebug($"[{transform.name}] – GetAxialTorque: " +
                    $"deltaEuler{deltaEuler} " +
                    $"twistEuler{twistEuler} " +
                    $"torqueAngle({torqueAngle:F2}) " +
                    $"accel({accel:F1}) damp({dampingF:F1}) " +
                    $"resultEuler({resultEuler.x:F2}, {resultEuler.y:F2}, {resultEuler.z:F2}) " +
                    $"angleF({angF:F1}) angle({angle:F1}) velF({velF:F1}) " +
                    $"rRate({rotRate:F1}) " +
                    $"dotInc({dotInc})");

            }
#endif
            return result;

        }
#if DEBUG
        private Vector3 ChangeDegRange(Vector3 vec)
        {
            return new Vector3(
                vec.x > 180f ? vec.x - 360f : vec.x,
                vec.y > 180f ? vec.y - 360f : vec.y,
                vec.z > 180f ? vec.z - 360f : vec.z
                );
        }
#endif

        private Quaternion ExtractTwist(Quaternion q, Vector3 axis)
        {
            var r = new Vector3(q.x, q.y, q.z);

            var proj = Vector3.Project(r, axis);

            var twist = new Quaternion(
                proj.x,
                proj.y,
                proj.z,
                q.w
            );
#if KK
            return LBUtilsMath.Normalize(twist);
#else
            return Quaternion.Normalize(twist);
#endif
        }


#endregion


        #region Scale


        //private float devSclDeadZone = 0f; //0.005f;

        //protected Vector3 GetSquashOffset(ref Config cfg, ref Current curr, ref Previous prev, Vector3 vel, float dt)
        //{
        //    var accel = prev.cleanDeltaPos;

        //    var driver = Vector3.Lerp(accel, vel, _dev.devCoef_3); // cfg.sclBlend);

        //    var driverLen = driver.magnitude;

        //    driverLen = Mathf.Max(0f, driverLen - devSclDeadZone);

        //    if (driverLen == 0f)
        //    {
        //        var basicTargetScl = Vector3.one;

        //        if (cfg.noiseSclAmpl != 0f)
        //        {
        //            basicTargetScl += Vector3.Scale(cfg.noiseSclFactor, GetNoiseVec(
        //                cfg.noiseSclVec,
        //                cfg.noiseSclAmpl * curr.noiseAmplFactor,
        //                curr.noiseFreq,
        //                out cfg.noiseSclVec
        //                ));
        //        }

        //        var staticResult = Vector3.Lerp(prev.scale, basicTargetScl, dt * cfg.sclRate);
        //        //var staticResult = Vector3.SmoothDamp(
        //        //    prev.scale,
        //        //    basicTargetScl,
        //        //    ref cfg.sclVelocity,
        //        //    cfg.sclRate
        //        //    );


        //        prev.scale = staticResult;

        //        return staticResult;
        //    }


        //    //var velN = vel.normalized;
        //    //var velDelta = (vel - prev.velocity);

        //    //// dot > 0 means acceleration,
        //    //// dot < 0 means deceleration.
        //    //var projDotVel = Vector3.Dot(velN, velDelta);

        //    //if (projDotVel > 0f)
        //    //    projDotVel += dt * 0.1f;

        //    //prev.sclTotalDecel = Mathf.Clamp01(prev.sclTotalDecel - projDotVel);

        //    /* Separate stretch & recovery speeds
        //     * 
        //     * float stretchSpeed = 12f;
        //     * float recoverySpeed = 6f;
        //     * 
        //     * float speed = (targetScale.magnitude > currentScale.magnitude)
        //     * ? stretchSpeed
        //     * : recoverySpeed;
        //     */

        //    var dir = Vector3.Lerp(prev.sclDir, driver, dt * _dev.devCoef_2);

        //    prev.sclDir = dir;

        //    var dirN = dir.normalized;
        //    //var velAccelFactor = Mathf.Pow(driverLen * squashStrength, 1.3f);
        //    var factor = driverLen * cfg.sclStr;
        //    factor *= FastExp(factor * OneThird);
        //    var stretch = 1f + Mathf.Clamp(factor, 0f, cfg.sclDistort);
        //    var squash = Mathf.Clamp(1f / Mathf.Sqrt(stretch), 1f - cfg.sclDistort, 1f);
        //    // Exaggerated
        //    //var squash = Mathf.Clamp(1f / Mathf.Pow(stretch, 0.6f), maxSquash, 1f);


        //    var targetScale = GetDirectionalScale(dirN, stretch, squash);

        //    if (cfg.noiseSclAmpl != 0f)
        //    {
        //        targetScale += Vector3.Scale(cfg.noiseSclFactor, GetNoiseVec(
        //            cfg.noiseSclVec,
        //            cfg.noiseSclAmpl * curr.noiseAmplFactor,
        //            curr.noiseFreq,
        //            out cfg.noiseSclVec
        //            )); 
        //    }


        //    var result = Vector3.Lerp(prev.scale, targetScale, dt * cfg.sclRate);

        //    //var result = Vector3.SmoothDamp(
        //    //    prev.scale,
        //    //    targetScale,
        //    //    ref cfg.sclVelocity,
        //    //    cfg.sclRate
        //    //    );

        //    if (cfg.sclPreserveVolume)
        //    {
        //        var stretchVolume = result.x * result.y * result.z;
        //        var volumeCorrection = Mathf.Pow(1f / stretchVolume, OneThird);
        //        result *= volumeCorrection;
        //    }

        //    prev.scale = result;

        //    var dev = _dev;

        //    dev.sclVel = vel;
        //    dev.sclAccel = accel;
        //    dev.sclDriverLen = driverLen;
        //    dev.sclFactor = factor;
        //    dev.sclStretch = stretch;
        //    dev.sclSquash = squash;

        //    return result;
        //}

        private Vector3 GetDirectionalScale(Vector3 dirN, float stretch, float squash)
        {
            return new Vector3(
                Mathf.Lerp(squash, stretch, Mathf.Abs(dirN.x)),
                Mathf.Lerp(squash, stretch, Mathf.Abs(dirN.y)),
                Mathf.Lerp(squash, stretch, Mathf.Abs(dirN.z))
            );
        }

        protected Vector3 GetSquashOffsetEx(ref Config cfg, ref Current curr, ref Previous prev, float dt, float dtInv, float amplFactor, float freqStep)
        {
            var driver = prev.sclDriver;

            //if (curr.posSubFxTime > 0f)
            //{
            //    var shockScl = Vector3.Lerp(prev.scl, prev.sclTarget, dt * cfg.sclRate * _dev.factor_4);

            //    prev.scl = shockScl;

            //    return shockScl;
            //}


            //if (curr.posSubBleedTime > 0f)
            //    driver *= 1f - (cfg.sclBleedStr * dt);


            var springCoef = 1f;

            var springF = springCoef * cfg.sclSpring * curr.posCleanDelta;
            var dampingF = -cfg.sclDamping * dt * driver;

            driver += springF + dampingF;
#if DEBUG
            if ((showDebug_1 & Effect.Scl) != 0)
                AniMorphPlugin.Logger.LogDebug($"[{transform.name}] " +
                    $"driver({driver.x:F3},{driver.y:F3},{driver.z:F3}) " +
                    $"springF({springF.x:F3},{springF.y:F3},{springF.z:F3}), " +
                    $"dampingF({dampingF.x:F3},{dampingF.y:F3},{dampingF.z:F3}) " +
                    $"");
#endif

            if (cfg.noiseAmplScl != 0f)
            {
                var noiseVec = curr.noiseSclVec;

                driver += GetPerlinVec3(
                    noiseVec,
                    cfg.noiseAmplScl * amplFactor,
                    freqStep
                    );

                curr.noiseSclVec = new Vector3(noiseVec.x + freqStep, noiseVec.y + freqStep, noiseVec.z + freqStep);
            }

            var driverLen = driver.magnitude;

            if (driverLen == 0f)
            {
                var toNormalScl = Vector3.Lerp(prev.scl, vecOne, dt * cfg.sclRate * _dev.factor_4);

                prev.scl = toNormalScl;

                return toNormalScl;
            }

            var driverN = driver / driverLen;

            var factor = SmoothStepN(driverLen * _dev.factor_5);
            var distort = cfg.sclDistort;

            var stretch = 1f + Mathf.Clamp(factor, 0f, distort);
            // TODO. This is for Vector3, should have a Vector2 implementation too as thighs require it.
            var squash = 1f / Mathf.Sqrt(stretch);

            var targetScl = GetDirectionalScale(driverN, stretch, squash);

            var result = Vector3.Lerp(prev.scl, targetScl, dt * cfg.sclRate);

            if (cfg.sclPreserveVolume)
            {
                var vol = result.x * result.y * result.z;
                var volCorrect = Mathf.Pow(1f / vol, OneThird);
                result *= volCorrect;
            }

            prev.scl = result;
            prev.sclTarget = targetScl;
            prev.sclDriver = driver;

#if DEBUG
            var dev = _dev;

            dev.sclDriver = driver;
            dev.sclDriverN = driverN;
            dev.sclDriverLen = driverLen;
            dev.sclFactor = factor;
            dev.sclStretch = stretch;
            dev.sclSquash = squash;
#endif

            return result;
        }

        //private bool devSclShock;

        //protected Vector3 GetScaleOffset(ref Config cfg, ref Current curr, ref Previous prev, Vector3 vel, float dt, float dtInv)
        //{
        //    if (devSclShock && curr.shockTime > 0f) return prev.sclOffset;

        //    var velLen = prev.velocityLen;

        //    if (velLen == 0f) return Vector3.one;

        //    // Normalize velocity
        //    var velN = vel / velLen;

        //    var absVelN = new Vector3(
        //        Mathf.Abs(velN.x), 
        //        Mathf.Abs(velN.y), 
        //        Mathf.Abs(velN.z));

        //    var accelVec = (vel - prev.velocity) * dtInv;

        //    // dot > 0 means acceleration,
        //    // dot < 0 means deceleration.
        //    var projectionDot = Vector3.Dot(velN, accelVec);

        //    var distortVec = Vector3.one;


        //    //if (devAccel)
        //    //{
        //        // Accumulate acceleration, deltaTime is a passive drain to avoid awkward accumulations in some idle animations.
        //    var sclTotalAccel = Mathf.Clamp01(prev.sclTotalAccel + projectionDot - (dt * 0.1f));
        //    prev.sclTotalAccel = sclTotalAccel;

        //    if (projectionDot < 0f) projectionDot *= 2f;

        //    var sclTotalDecel = Mathf.Clamp01(prev.sclTotalDecel - projectionDot - (dt * 0.1f));

        //    prev.sclTotalDecel = sclTotalDecel;

        //    if (sclTotalDecel > sclTotalAccel)
        //    {
        //        var distortValue = Mathf.Clamp(sclTotalDecel * cfg.sclDecelStr, 0f, cfg.sclMaxDistortion);

        //        distortVec = Vector3.one - (absVelN * distortValue);

        //        var perpendicularScale = Vector3.one + Vector3.Scale((Vector3.one - absVelN), distortValue * cfg.sclAxisDistribution);

        //        distortVec = Vector3.Scale(distortVec, perpendicularScale);
        //    }
        //    else
        //    {
        //        var distortValue = Mathf.Clamp(sclTotalAccel * cfg.sclAccelStr, 0f, cfg.sclMaxDistortion);

        //        distortVec += absVelN * distortValue;

        //        var perpendicularScale = Vector3.one + Vector3.Scale(absVelN - Vector3.one, distortValue * cfg.sclAxisDistribution);

        //        distortVec = Vector3.Scale(distortVec, perpendicularScale);
        //    }




        //    AniMorphPlugin.Logger.LogDebug($"[{transform.name}] Acceleration: " +
        //        $"dot[{projectionDot:F3}] " +
        //        $"distortVec({distortVec.x:F3},{distortVec.y:F3},{distortVec.z:F3}) " +
        //        "");

        //    if (cfg.sclPreserveVolume)
        //    {
        //        // Preserve original volume
        //        var stretchVolume = distortVec.x * distortVec.y * distortVec.z;
        //        var volumeCorrection = Mathf.Pow(_baseScaleVolume / stretchVolume, (1f / 3f));
        //        distortVec *= volumeCorrection;
        //    }

        //    var finalScale = Vector3.Lerp(prev.scale, distortVec, dt * cfg.sclInterpSpeed);
        //    //#if DEBUG
        //    //            if (!acceleration && !deceleration)
        //    //            {
        //    //                AniMorph.Logger.LogDebug($"stretch({finalScale.x:F3},{finalScale.y:F3},{finalScale.z:F3})" +
        //    //                //    $"stretchVolume[{stretch.x + stretch.y + stretch.z}] " +
        //    //                //    $"finalScale({finalScale.x:F3},{finalScale.y:F3},{finalScale.z:F3}) " +
        //    //                //    $"finalVolume[{finalScale.x + finalScale.y + finalScale.z}]");
        //    //                "");
        //    //            }
        //    //#endif
        //    prev.scale = finalScale;
        //    return finalScale;
        //}


        #endregion


        #region Dots


        protected Vector3 GetPosDotOffset(ref Config cfg, ref Current curr, float dotUp, float dotR)
        {
            var result = Vector3.Lerp(cfg.posPitchOffsetFaceDown, dotUp > 0f ? Vector3.zero : cfg.posPitchOffsetUpsideDown, Mathf.Abs(dotUp));

            result += Vector3.Lerp(vecZero, dotR > 0f ? cfg.posRollOffsetR : cfg.posRollOffsetL, Mathf.Abs(dotR));

            return result;
        }

        protected Vector3 GetSclDotOffset(ref Config cfg, ref Current curr, float dotFwd)
        {
            var result = Vector3.Lerp(vecOne, dotFwd > 0f ? cfg.sclOffsetFaceUp : cfg.sclOffsetFaceDown, Mathf.Abs(dotFwd));

            return result;
        }

        protected Vector3 GetRotDotOffset(ref Config cfg, ref Current curr, float dotFwd, float dotR)
        {
            var angleLimit = cfg.rotSidewaysDeg;

            if (!cfg.isLeftSide) dotR = -dotR;

            //AniMorphPlugin.Logger.LogDebug($"[{transform.name}]: dotFwd[{dotFwd:F3}] dotR[{dotR:F3}] dotSum[{dotFwd + dotR:F3}]");

            //var dotDriver = absDotFwd > absDotR ? dotFwd : dotR;

            // A way to reduce angle spread when lying face up.
            if (dotFwd > 0f) 
                dotFwd *= cfg.rotSidewaysFaceUpFactor;

            var result = new Vector3(0f, angleLimit * (dotFwd + dotR), 0f);


            //var boneUp = Bone.up;

            ////var boneRotation = Bone.rotation;

            ////var deltaEuler = (boneRotation * Quaternion.Inverse(_upRotation)).eulerAngles;

            ////var deltaAngleY = Mathf.DeltaAngle(0f, deltaEuler.y);

            ////var deviationY = Mathf.Min(_angleLimitRad, Mathf.Abs(deltaAngleY));

            ////if (deltaAngleY < 0f) deviationY = -deviationY;

            //var lookRot = Quaternion.LookRotation(-Vector3.up, boneUp);
            ////var result = new Vector3(0f, deviationY * masterFwdDot, 0f);
            return result;
        }


        #endregion


        #region Setting Methods


        internal virtual void Reset()
        {
            var bone = transform;

            UpdateAnimRot(baseConfig.initAnimRot);

            current.Clear();

            abmxModifierData?.Clear();
            

            previous.Clear(bone);
            tether?.Clear();

            if (_abmxModifier == null)
            {
                var boneController = bone.GetComponentInParent<BoneController>();
                if (boneController != null)
                {
                    _abmxModifier = boneController.GetModifier(bone.name, BoneLocation.BodyTop);
                }
            }
            
            //if (_combineModifiersCachedReturn == null && abmxModifier != null)
            //{
            //    var traverse = Traverse.Create(abmxModifier);

            //    _combineModifiersCachedReturn = traverse.Field("_combineModifiersCachedReturn").GetValue<BoneModifierData>();
            //}
        }

        private void UpdateRotCollectBaseline(bool dynamic)
        {
            ConsecutiveFrameCounter = 0;
#if DEBUG
            AniMorphPlugin.Logger.LogInfo($"[{transform.name}] [UpdateDynamicRot] isDynamic[{dynamic}]");
#endif
            if (_boneController == null)
            {
                var boneController = transform.GetComponentInParent<BoneController>();

                if (boneController == null) return;

                _boneController = boneController;
            }
            
            if (_abmxModifier == null)
            {
                var abmxModifier = _boneController.GetModifier(transform.name, BoneLocation.BodyTop);

                if (abmxModifier == null) return;

                _abmxModifier = abmxModifier;
            }

            if (dynamic)
            {
                _abmxModifier.AddCollectPartialBaseline(Baseline.Rotation);
            }
            else
            {
                _abmxModifier.RemoveCollectPartialBaseline(Baseline.Rotation);

                _boneController.NeedsBaselineUpdate = true;
            }
            
        }


        internal virtual void OnSettingChanged(Body body, ChaControl chara)
        {
#if DEBUG
            AniMorphPlugin.Logger.LogDebug($"[{transform.name}] - {GetType().Name}.OnSettingChanged: [{chara.name}:{body}]");
#endif
            ref var cfg = ref config;
            ref var curr = ref current;
            var baseCfg = baseConfig;

            var pluginConfig = AniMorphPlugin.ConfigDic[body];

            var activeEffects = pluginConfig.Effects.Value;

            var allowedEffects = activeEffects;


            // --- Clean-up effects ---
            foreach (Effect effect in effects)
            {
                if ((baseConfig.allowedEffects & effect) != 0) continue;

                allowedEffects &= ~effect;
            }

            cfg.effects = allowedEffects;

            active = (activeEffects != Effect.None) && (allowedEffects != Effect.None || cfg.inheritEffects != Effect.None);

            if (!active)
            {
                Reset();
                return;
            }

            var isPos       = (cfg.effects & Effect.Pos) != 0;
            var isRot       = (cfg.effects & Effect.Rot) != 0;
            var isScl       = (cfg.effects & Effect.Scl) != 0;
            var isTether    = (cfg.effects & Effect.Tether) != 0;
            var isPosOffset = (cfg.effects & Effect.PosOffset) != 0;
            var isRotOffset = (cfg.effects & Effect.RotOffset) != 0;
            var isSclOffset = (cfg.effects & Effect.SclOffset) != 0;

            cfg.velSpringBase  = pluginConfig.PosSpring.Value  * baseCfg.velSpring * 100f;
            cfg.velDampingBase = pluginConfig.PosDamping.Value * baseCfg.velDamping * 10f;
            cfg.velSpringScl   = cfg.velSpringBase  * baseCfg.velSpringScl;
            cfg.velDampingScl  = cfg.velDampingBase * baseCfg.velDampingScl;
            //cfg.velRate        = baseCfg.velRate;


            // --- Position sub effects ---

            var posFx = pluginConfig.PosFx.Value;
            var forbidPosFx = baseCfg.forbidPosFx;

            foreach (var fx in posFxValues)
            {
                if ((forbidPosFx & fx) != 0)
                    posFx &= ~fx;
            }
            cfg.posFx = posFx;
            cfg.posFxStr = pluginConfig.PosFxStr.Value;
            cfg.posFxLen = pluginConfig.PosFxLen.Value;


            if (isRot)
            {
                cfg.rotSpringBase = baseCfg.rotSpring * pluginConfig.RotSpring.Value * 100f;
                cfg.rotDampingBase = baseCfg.rotDamping * pluginConfig.RotDamping.Value * 10f;
                cfg.rotSpringScl = cfg.rotSpringBase * baseCfg.rotSpringScl;
                cfg.rotDampingScl = cfg.rotDampingBase * baseCfg.rotDampingScl;
                cfg.rotRate = baseCfg.rotRateCfg * pluginConfig.RotRate.Value;
                //cfg.rotFreezeThreshold = 1000f * cfg.rotSpring * cfg.rotRate;
                // TODO
                cfg.rotBleedStr = cfg.rotDampingBase * 1f;

                // --- Find Active Axes ---

                cfg.rotAxes = Axis.All;

                var rotAxes = baseCfg.rotApplication;
                if (rotAxes != vecOne)
                {
                    var activeAxes = 0;

                    for (var i = 0; i < 3; i++)
                    {
                        // Deactivated axis
                        if (rotAxes[i] == 0f) continue;

                        activeAxes++;
                        cfg.rotAxes |= (Axis)(1 << i);
                    }

                    // Can't happen, but just in case.
                    if (activeAxes == 0)
                        cfg.effects &= ~Effect.Rot;
                    else
                        cfg.rotActiveAxesInv = 1f / activeAxes;
                }

                // --- Rotational sub effects ---

                var rotFx = pluginConfig.RotFx.Value;
                var forbidRotFx = baseCfg.forbidRotFx;

                foreach (var fx in rotFxValues)
                {
                    if ((forbidRotFx & fx) != 0)
                        rotFx &= ~fx;
                }

                cfg.rotFx = rotFx;
                cfg.rotFxStr = baseCfg.rotFxStr * pluginConfig.RotFxStr.Value;
                cfg.rotFxLen = baseCfg.rotFxLen * pluginConfig.RotFxLen.Value;
            }

            if (isScl)
            {
                cfg.sclSpring = baseCfg.sclSpringCfg * pluginConfig.SclSpring.Value;
                cfg.sclDamping = baseCfg.sclDampingCfg * pluginConfig.SclDamping.Value;
                cfg.sclRate = pluginConfig.SclRate.Value;
                cfg.sclDistort = pluginConfig.SclDistort.Value;
                cfg.sclPreserveVolume = pluginConfig.SclPreserveVol.Value;
            }

            if (isTether && tether != null)
            {
                tether.multiplier = -1000 * pluginConfig.TetherFactor.Value;
                tether.frequency = pluginConfig.TetherFreq.Value;
                tether.damping = pluginConfig.TetherDamp.Value;
                tether.maxAngle = pluginConfig.TetherMaxDeg.Value;
            }

            if (isRotOffset)
            {
                cfg.rotSidewaysDeg = pluginConfig.RotOffsetRollDeg.Value;

                if (baseCfg.dotFlipSign)
                    cfg.rotSidewaysDeg = -cfg.rotSidewaysDeg;
                if (cfg.isLeftSide)
                    cfg.rotSidewaysDeg = -cfg.rotSidewaysDeg;

                cfg.rotSidewaysFaceUpFactor = pluginConfig.RotOffsetRollFaceUpFactor.Value;

            }

            if (isPosOffset)
            {
                cfg.posPitchOffsetFaceDown = new Vector3(0f, pluginConfig.PosOffsetPitchFaceDown.Value, 0f);
                cfg.posPitchOffsetUpsideDown = new Vector3(0f, pluginConfig.PosOffsetPitchUpsideDown.Value, 0f);

                var posRollVec = pluginConfig.PosOffsetRoll.Value;
                cfg.posRollOffsetL = posRollVec;
                cfg.posRollOffsetR = new Vector3(-posRollVec.x, posRollVec.y, posRollVec.z);
            }

            if (isSclOffset)
            {
                cfg.sclOffsetFaceUp =
                    ScaleVecFwd(
                        pluginConfig.SclOffsetFaceUp.Value,
                        pluginConfig.SclOffsetFaceUpPerpAxesFactor.Value
                        );
                cfg.sclOffsetFaceUpF = cfg.sclOffsetFaceUp - vecOne;

                // Half scaled because:
                // Only half of added Z volume are perpendicular axes, another half is subcutaneous fat from all around.
                cfg.sclOffsetFaceDown =
                    ScaleVecFwd(
                        pluginConfig.SclOffsetFaceDown.Value,
                        pluginConfig.SclOffsetFaceDownPerpAxesFactor.Value
                        );
                cfg.sclOffsetFaceDownF = cfg.sclOffsetFaceDown - vecOne;

                var dotFlipSign = baseCfg.dotFlipSign;
                if (dotFlipSign)
                {
                    var a = cfg.sclOffsetFaceUp;
                    cfg.sclOffsetFaceUp = cfg.sclOffsetFaceDown;
                    cfg.sclOffsetFaceDown = a;
                }

                var dotScl_posFactor = baseCfg.dotScl_pos;
                var dotScl_isPosFactor = dotScl_posFactor != Vector3.zero;

                cfg.dotScl_isPosFactor = dotScl_isPosFactor;

                if (dotScl_isPosFactor)
                {
                    var dotScl_PosFactorFaceUp = Vector3.Scale(InvertVec(cfg.posAppNegative), dotScl_posFactor);
                    var dotScl_PosFactorFaceDown = Vector3.Scale(InvertVec(cfg.posAppPositive), dotScl_posFactor);

                    dotScl_PosFactorFaceUp.z = -dotScl_PosFactorFaceUp.z;

                    cfg.dotScl_posFactorFaceUp = Vector3.Scale(dotScl_PosFactorFaceUp, cfg.sclOffsetFaceUp);
                    cfg.dotScl_posFactorFaceDown = Vector3.Scale(dotScl_PosFactorFaceDown, cfg.sclOffsetFaceDown);
                }
            }

            if (baseCfg.allowNoise && pluginConfig.NoiseTypePos != null)
            {
                var noiseType = pluginConfig.NoiseTypePos.Value;
                var noiseTypeCounter = 0;
                cfg.noiseTypePos = noiseType;

                foreach (var type in noiseTypeValues)
                {
                    if ((noiseType & type) != 0)
                        noiseTypeCounter++;
                }


                if (noiseTypeCounter > 0)
                {
                    var noisePos = baseCfg.noisePosCfg * pluginConfig.NoiseAmplitudePos.Value;

                    if (noiseTypeCounter > 1)
                        noisePos *= TwoThirds;                    

                    // Correlation between flat/non-flat derived from trial and error, looks uniformly so far.
                    cfg.noiseAmplPos = noisePos * 0.1f;
                    cfg.noiseAmplPos_NonFlat = noisePos * (TwoThirds * 100f);

                    curr.noisePosFlat = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f), Random.Range(0f, 1000f));
                    curr.noisePosDelta = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f), Random.Range(0f, 1000f));
                    curr.noisePosDamp = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f), Random.Range(0f, 1000f));
                }
            }

            if (baseCfg.allowNoise && pluginConfig.NoiseTypeRot != null)
            {
                var noiseType = pluginConfig.NoiseTypeRot.Value;
                var noiseTypeCounter = 0;
                cfg.noiseTypeRot = noiseType;
                foreach (var type in noiseTypeValues)
                {
                    if ((noiseType & type) != 0)
                        noiseTypeCounter++;
                }


                if (noiseTypeCounter > 0)
                {
                    cfg.noiseAmplRot = (baseCfg.noiseRotCfg * (pluginConfig.NoiseAmplitudeRot.Value * 100f)) / noiseTypeCounter;

                    curr.noiseRotFlat = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f));
                    curr.noiseRotDelta = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f));
                    curr.noiseRotDamp = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f));
                }
            }

            if (baseCfg.allowNoise && pluginConfig.NoiseTypeScl != null)
            {
                var noiseType = pluginConfig.NoiseTypeScl.Value;
                var noiseTypeCounter = 0;
                cfg.noiseTypeScl = noiseType;

                foreach (var type in noiseTypeValues)
                {
                    if ((noiseType & type) != 0)
                        noiseTypeCounter++;
                }

                if (noiseTypeCounter > 0)
                {
                    cfg.noiseAmplScl = baseCfg.noiseSclCfg * (pluginConfig.NoiseAmplitudeScl.Value * 10f);

                    curr.noiseSclVec = new(Random.Range(0f, 1000f), Random.Range(0f, 1000f), Random.Range(0f, 1000f));

                    // Because the default length of looping H clips in Koik is ~1.33.
                }
            }

            cfg.noiseFreq = (float)Math.Round(GlobalNoiseFreq.Value * Random.Range(0.85f, 1.15f), 2);

            Reset();
            OnSetClothesState(body, chara);
                        

            static Vector3 ScaleVecFwd(Vector3 vec, float perpAxisFactor)
            {
                if (perpAxisFactor < 0f) throw new ArgumentOutOfRangeException(nameof(perpAxisFactor));

                var j = 0;
                var bigAxis = Mathf.Abs(vec.x);

                for (var i = 1; i < 3; i++)
                {
                    var absAxis = Mathf.Abs(vec[i]);

                    if (absAxis > bigAxis)
                    {
                        j = i;
                        bigAxis = absAxis;
                    }
                }

                // Convert small offset to the scale value.
                vec[j] += 1f;

                var sqrt = Mathf.Sqrt(1f / vec[j]);

                var perpAxis = 1f + ((1f * sqrt - 1f) * perpAxisFactor);

                for (var i = 0; i < 3; i++)
                {
                    if (i == j) continue;

                    vec[i] = perpAxis;
                }

                return vec;
            }
            static Vector3 InvertVec(Vector3 v)
            {
                return new Vector3(
                    v.x == 0f ? 0f : (1f / v.x),
                    v.y == 0f ? 0f : (1f / v.y),
                    v.z == 0f ? 0f : (1f / v.z)
                    );
            }
        }

        internal void SetMass(float value)
        {
            if (value <= 0f) value = 1f;

            ref var cfg = ref config;

            cfg.mass = value;
            cfg.massInv = 1f / value;
        }

        internal void OnSetClothesState(Body body, ChaControl chara)
        {
            var pluginConfig = ConfigDic[body];

            if (pluginConfig.DisableWhenClothes == null) return;

            var settingValue = pluginConfig.DisableWhenClothes.Value;

            if (settingValue == 0 || chara.objClothes == null) return;

            var slotList = new List<int>();

            foreach (var enumValue in clothesKindValues)
            {
                var activeSlot = (settingValue & enumValue) != 0;

                if (!activeSlot) continue;

                slotList.Add(GetPower((int)enumValue));
            }

            foreach (var slot in slotList)
            {
                if (chara.objClothes.Length >= slot
                    && chara.objClothes[slot] != null
                    && chara.fileStatus.clothesState.Length >= slot
                    && chara.fileStatus.clothesState[slot] == 0)
                {
                    active = false;
                    return;
                }
            }
            var wasActive = active;
            active = pluginConfig.Effects.Value != 0;

            if (!wasActive && active) Reset();
        }

        internal virtual void OnAnimationLoopStart(float animLoopFrameCountInv, float dt)
        {
            current.OnAnimationLoopStart(animLoopFrameCountInv, dt);
        }


        #endregion


        #region Misc Functions


        private Vector3 GetPerlinVec3(Vector3 noiseVec, float ampl, float freqStep)
        {
            var x = 0f;
            var y = 0f;
            var z = 0f;

            for (var i = 0; i < 4; i++)
            {
                x += (Mathf.PerlinNoise(noiseVec.x + freqStep, 0f) - 0.5f) * ampl;

                y += (Mathf.PerlinNoise(0f, noiseVec.y + freqStep) - 0.5f) * ampl;

                var zArg = noiseVec.z + freqStep;
                z += (Mathf.PerlinNoise(zArg, zArg) - 0.5f) * ampl;

                ampl *= 0.5f;
                freqStep *= 2f;
            }

            return new Vector3(x, y, z);
        }

        private Vector3 GetPerlinVec2(Vector2 noiseVec, float ampl, float freqStep)
        {
            var x = 0f;
            var y = 0f;

            for (var i = 0; i < 4; i++)
            {
                x += (Mathf.PerlinNoise(noiseVec.x + freqStep, 0f) - 0.5f) * ampl;

                y += (Mathf.PerlinNoise(0f, noiseVec.y + freqStep) - 0.5f) * ampl;

                ampl *= 0.5f;
                freqStep *= 2f;
            }

            return new Vector3(x, y, 0f);
        }

        private float GetPerlinNum(float noiseNum, float ampl, float freqStep)
        {
            var num = 0f;

            for (var i = 0; i < 4; i++)
            {
                var zArg = noiseNum + freqStep;
                num += (Mathf.PerlinNoise(zArg, zArg) - 0.5f) * ampl;

                ampl *= 0.5f;
                freqStep *= 2f;
            }

            return num;
        }

        private float ExpApprox(float t)
        {
            // at t < 0 stable until t > -0.3
            // at t > 0 stable all the way through but starts rapid ascend a tad later
            var u = t * t;
            return 1f + t + u * (0.5f + u * 0.144f);
        }

        private int ConsecutiveFrameCounter
        {
            get;

            set
            {
                var frameCount = Time.frameCount;

                if (value == 0 || frameCount - _prevFrameCount > 1)
                {
                    field = 0;
                }
                else
                {
                    field += value;
                }
                _prevFrameCount = frameCount;
            }
        }

        // Find what power of 2 the number is.
        private int GetPower(int number)
        {
            var result = 0;

            while (number > 1)
            {
                number >>= 1;
                result++;
            }
            return result;
        }


        #endregion


        #region Interpolations


        float ApplyInterpolation(float t, Interp interp, float p1, float p2)
        {
            return interp switch
            {
                Interp.Smooth => SmoothStepN(t),
                Interp.Smoother => t * t * t * (10f - 15f * t + 6f * t * t),
                Interp.Linear => t,
                _ => Bezier(t, p1, p2),
            };
        }
        float GetP1(Interp interp)
        {
            return interp switch
            {
                Interp.SinePlus => 0.5f + Random.value * 0.25f,
                Interp.Sine => 0.25f + Random.value * 0.25f,
                Interp.Double => 0.25f + Random.value * 0.5f,
                _ => 0f
            };
        }
        float GetP2(Interp interp)
        {
            return interp switch
            {
                Interp.SinePlus or Interp.Sine => 1f,
                Interp.Power => Random.value * 0.5f,
                _ => 0f
            };
        }
        /// <summary>
        /// For normalized input.
        /// </summary>
        float SmoothStepN(float t) => t * t * (3f - 2f * t); 
        float Bezier(float t, float p1, float p2)
        {
            var u = 1 - t;

            return 3 * u * u * t * p1 +
                   3 * u * t * t * p2 +
                   t * t * t;
        }

        float BumpBezier(float t, float p1, float p2)
        {
            var u = 1 - t;

            return 3 * u * u * t * p1 +
                   3 * u * t * t * p2;
        }
        float BumpSmoothStep(float t) => 4f * t * t * (3f - 2f * t) * (1f - t * t * (3f - 2f * t));
        float BumpParabola(float t) => 4f * t * (1f - t);


        #endregion


        #region Types


        internal enum SquashMode
        {
            Accel,
            Velocity,
            Blend,
        }

        // Ordered by the speed of gain.
        private enum Interp
        {
            // Bezier with P1(0.5..0.75) P2(1)
            // Extra steep sine.
            SinePlus,
            // Bezier with P1(0.25..0.5) P2(1)
            // Should be much cheaper then Math.Sin()
            // Comes with plenty of variability that OG sine lacks.
            Sine,
            // SmoothStep
            Smooth,
            // SmootherStep
            Smoother,
            // Plain x = y
            Linear,
            // Bezier with P1(0) P2(0..0.75)
            // Because OG power functions are too rigid in variability.
            Power,
            // Bezier with P1(0.25..0.75) P2(0)
            // Not necessarily a double, can be just an uneven weird one.
            Double,
        }

        protected class Config
        {
            internal Config(
                Effect inheritEffects, 

                Vector3 posAppPositive, 
                Vector3 posAppNegative, 
                Vector3 rotApplication, 
                Vector3 sclApplication,
                
                Vector3 posInheritPositive,
                Vector3 posInheritNegative
                )
            {
                this.inheritEffects = inheritEffects;

                this.posAppPositive = posAppPositive;
                this.posAppNegative = posAppNegative;
                this.rotApplication = rotApplication;
                this.sclApplication = sclApplication;

                this.posInheritPositive = posInheritPositive;
                this.posInheritNegative = posInheritNegative;
            }

            internal Effect effects;
            internal Effect inheritEffects;

            internal Vector3 posAppPositive;
            internal Vector3 posAppNegative;
            internal Vector3 rotApplication;
            internal Vector3 sclApplication;


            internal Vector3 posInheritPositive;
            internal Vector3 posInheritNegative;

            internal float noiseFreq;

            internal NoiseType noiseTypePos;
            internal NoiseType noiseTypeRot;
            internal NoiseType noiseTypeScl;
            internal float noiseAmplPos;
            internal float noiseAmplRot;
            internal float noiseAmplScl;
            internal float noiseAmplPos_NonFlat;

            //internal Vector3 noisePosFactor;
            //internal Vector3 noiseRotFactor;
            //internal Vector3 noiseSclFactor;

            internal float velSpringBase;
            internal float velSpringScl;
            internal float velDampingBase;
            internal float velDampingScl;
            //internal float velRate;

            internal PosFx posFx;
            internal float posFxStr;
            internal float posFxLen;

            internal RotFx rotFx;
            internal float rotFxStr;
            internal float rotFxLen;

            //internal Vector3 posLimitPositive;
            //internal Vector3 posLimitNegative;
            //internal float posDamping = 2f * Mathf.Sqrt(posSpring * mass);


            internal float mass = 1f;
            internal float massInv = 1f;

            internal float rotSpringBase;
            internal float rotSpringScl;
            internal float rotDampingBase;
            internal float rotDampingScl;
            internal float rotRate;
            internal Axis rotAxes;
            internal float rotActiveAxesInv;
            //internal float rotAngleFactor;
            internal float rotBleedStr;
            //internal float rotFreezeThreshold;

            internal float sclSpring;
            internal float sclDamping;
            internal float sclRate;
            internal float sclDistort;
            internal float sclBleedStr = 5f;
            internal PosFx sclSubEffects;

            //internal float sclStr; 
            //internal float sclRateInv;

            internal bool sclPreserveVolume;
            internal Vector3 sclVelocity;
            internal float sclBlend;

            internal float rotSidewaysDeg;
            internal float rotSidewaysFaceUpFactor;

            internal Vector3 posPitchOffsetFaceDown;
            internal Vector3 posPitchOffsetUpsideDown;
            internal Vector3 posRollOffsetL;
            internal Vector3 posRollOffsetR;

            internal Vector3 sclOffsetFaceUp;
            internal Vector3 sclOffsetFaceDown;
            internal Vector3 sclOffsetFaceUpF;
            internal Vector3 sclOffsetFaceDownF;

            internal bool dotScl_isPosFactor;
            internal Vector3 dotScl_posFactorFaceUp;
            internal Vector3 dotScl_posFactorFaceDown;


            internal bool isLeftSide;
            // (20 .. 40)
            internal float rotSlowSmooth = 25f;
            // (5 .. 12)
            internal float rotFastSmooth = 8f;
            // (0.1 .. 0.3)
            internal float rotHighFreqInf = 0.2f;

            internal float inheritPosF2 = 1f;

        }

        protected class Current
        {
            internal PosFx posFx;
            internal PosFx posFxQueue;
            //internal FxAux posFxAux;
            //internal FxAux posFxQueueAux;
            internal float posFxTime;
            // Stored timing to periodically avoid div op.
            internal float posFxTimeBase;
            internal float posFxTimeInv;
            //internal float posFxTimeAux;
            //internal float posFxTimeAuxInv;

            internal float posAvgLen;
            internal float posAvgLenF;


            internal bool isAnimRot;

            internal Quaternion rotCleanLocal;
            internal Quaternion rotCleanInv;


            // Rotational effects only applied as singles or in sequential pairs,
            // therefore two fields for timers are enough.
            internal RotFx rotFx;
            // Auxiliary effects that play sequentially after and/or on top of normal ones,
            // in order to slowly stabilization axial velocity.4
            internal FxAux rotFxAux;
            internal FxAux rotFxAuxQue;
            internal float rotFxTime;
            internal float rotFxTimeInv;
            internal float rotFxTimeAux;
            internal float rotFxTimeAuxInv;
            internal float rotFxTimeAuxQue;
            internal float rotFxTimeAuxQueInv;
            internal RotFx[] rotFxAxial = new RotFx[3];
            internal FxAux[] rotFxAxialAux = new FxAux[3];
            internal FxAux[] rotFxAxialAuxQue = new FxAux[3];
            internal Vector3 rotFxTimeAxial;
            internal Vector3 rotFxTimeAxialInv;
            internal Vector3 rotFxTimeAxialAux;
            internal Vector3 rotFxTimeAxialAuxInv;
            internal Vector3 rotFxTimeAxialAuxQue;
            internal Vector3 rotFxTimeAxialAuxQueInv;


            //internal bool rotHighTorque;

            internal Vector3 noisePosFlat;
            internal Vector3 noisePosDelta;
            internal Vector3 noisePosDamp;

            internal Vector3 noiseSclVec;

            internal Vector3 noiseRotFlat;
            internal Vector3 noiseRotDelta;
            internal Vector3 noiseRotDamp;

            // Delta between current and previous positions without our modifications.
            internal Vector3 posCleanDelta;
            internal float posCleanDeltaLen;
            internal float posCleanDeltaTotalLen;

            // Delta between current and previous 'posCleanDelta'.
            internal Vector3 velCleanDelta;
            internal float velFactor;


            internal void Clear()
            {
                posCleanDeltaTotalLen = 0f;

                posCleanDelta = Vector3.zero;
                posCleanDeltaLen = 0f;

                velCleanDelta = Vector3.zero;
            }
            internal void OnAnimationLoopStart(float animLoopFrameCountInv, float dt)
            {
                posAvgLen = Mathf.MoveTowards(posAvgLen, posCleanDeltaTotalLen * animLoopFrameCountInv, dt * 10f);

                // Visual https://www.desmos.com/calculator/2uzwqxwz6v
                var k = Mathf.Max(0f, 1f - posAvgLen);
                posAvgLenF = 1f - (k * k * k);

                posCleanDeltaTotalLen = 0f;
            }
        }
        
        // TODO class -> struct
        protected /*struct*/ class Previous
        {
            internal Vector3 vel;
            //internal float velLen;
            internal Vector3 velOffset;
            internal float velDot;
            internal bool  velDotInc;

            internal Vector3 torque;
            internal float torqueDot;

            internal Vector3 torqueDotAxial;
            internal bool torqueDotInc;
            internal bool[] torqueDotIncAxial = new bool[3];
            internal bool torqueHigh;
            internal Vector3 torqueAngProduct;


            // --- Scale ---

            internal Vector3 scl;
            internal Vector3 sclDriver;
            internal Vector3 sclTarget;



            internal Vector3 pos;
            internal Vector3 posClean;
            //internal Vector3 localAdjVec;

            internal Vector3 posCleanDelta;
            internal Vector3 velCleanDelta;

            internal Vector3 posOffset;
            internal Vector3 rotOffset;
            internal Vector3 sclOffset;

            internal float posSpringVelCoef;

            // Clean rotation from that frame
            //internal Quaternion cleanRot;
            //internal Quaternion rotAdjustment;
            //internal Vector3 rotModifier;
            internal Quaternion torqueOffset;
            internal Quaternion cleanRot;
            internal bool rotOffsetIsEmpty;
            internal Vector3 localPos;
            internal Quaternion localRot;
            internal float rotAvgAngle;

            //internal float sclTotalAccel;
            //internal float sclTotalDecel;

            internal Vector3 rotSlowDelta;
            internal Vector3 rotFastDelta;


            internal void Clear(Transform bone)
            {
                var pos = bone.position;

                vel = Vector3.zero;
                //velLen = 0f;
                velOffset = Vector3.zero;
                torque = Vector3.zero;
                this.pos = pos;
                posClean = pos;
                posOffset = Vector3.zero;
                rotOffset = Vector3.zero;
                torqueOffset = bone.rotation;
                scl = Vector3.one;
                sclDriver = Vector3.zero;
                //sclTotalAccel = 0f;
                //sclTotalDecel = 0f;

                posCleanDelta = Vector3.zero;
                velCleanDelta = Vector3.zero;
            }

        }

        protected class DebugValues
        {
            internal float posSpringVelCoef;
            internal float posSpringPosCoef;
            internal Vector3 posSpring;
            internal Vector3 posDamping;

            internal bool state_1 = true;
            internal bool state_2 = true;
            internal bool state_3;
            internal bool state_4;
            internal bool state_5 = true;

            internal float factor_1 = 15f;
            internal float factor_2 = 10f;

            // Substitute for Config.rotFxStr  during dev.
            internal float factor_3 = 1f;
            internal float factor_4 = 0f;
            internal float factor_5 = 0.67f;

            internal Vector3 devRotApp = Vector3.one;

            internal Vector3 sclDriverN;
            internal Vector3 sclDriver;
            internal float sclDriverLen;
            internal float sclFactor;
            internal float sclStretch;
            internal float sclSquash;

            internal Vector3 v1;
            internal Vector3 v2;
            internal Vector3 v3;

            internal Vector3 q1e;
            internal Vector3 q2e;
            internal Vector3 q3e;

            internal float f1;
            internal float f2;
            internal float f3 = 1f;
            internal float f4 = 0.33f;
            internal float f5;
            internal float f6 = 0.5f;

            internal FxAux posFxAux;
            internal FxAux rotFxAux = FxAux.Stabilize;
        }


        ///// <summary>
        ///// For indexing purpose of 'Effect' enum.
        ///// </summary>
        //protected enum RefEffect
        //{
        //    // Follow the position as if attached by a rubber spring.
        //    Linear,
        //    // Follow the rotation as if attached by a rubber spring.
        //    Angular,
        //    // Adjust the rotation based on the linear offset as if connected by tether.
        //    Tethering,
        //    // Increase the scale along the axis of acceleration, while decreasing perpendicular ones.
        //    Acceleration,
        //    // Decrease the scale along the axis of deceleration, while increasing perpendicular ones,
        //    // when the momentum reversal is in critical state.
        //    Deceleration,
        //    // Apply a position offset based on the rotation of the bone and the correlating gravity force.
        //    GravityLinear,
        //    // Apply a rotation offset based on the rotation of the bone and the correlating gravity force.
        //    GravityAngular,
        //    // Apply a scale offset based on the rotation of the bone and the correlating gravity force.
        //    GravityScale
        //}


        #endregion
    }
}
