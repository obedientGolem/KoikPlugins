using AniMorph;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using static ADV.Program;

#if VR
using KK.RootMotion.FinalIK;
#else
using RootMotion.FinalIK;
#endif

namespace Shared_AniMorph
{
    internal class IK_Offset
    {
        internal IK_Offset(IKEffector effector)
        {
            if (effector == null)
            {
#if DEBUG
                AniMorphPlugin.Logger.LogError($"Couldn't create IK offset due to absent IKEffector");
#endif
                return;
            }
            if (effector.positionWeight == 1f)
            {
#if DEBUG
                AniMorphPlugin.Logger.LogInfo($"Skip creation of {typeof(IK_Offset)} for [{effector.bone.name}] due to positionWeight = 1f");
#endif
                return;
            }

            //_isActive = true;
            _effector = effector;
            _noiseSeedNum = UnityEngine.Random.Range(-1000f, 1000f);
            _noiseSeedVec = new(
                UnityEngine.Random.Range(-1000f, 1000f),
                UnityEngine.Random.Range(-1000f, 1000f),
                UnityEngine.Random.Range(-1000f, 1000f),
                UnityEngine.Random.Range(-1000f, 1000f)
                );
        }

        private readonly IKEffector _effector;
        private bool _active;
        private float _amplitude;
        private float _frequency;
        private float _noiseSeedNum;
        private Vector4 _noiseSeedVec;
        private bool _dynamicAmplitude;
        private bool  _corruptOffset;
        private float _corruptCeilDeg;

        private float dev_currAmpl;
        private Vector3 dev_currCorruptEuler;
        private float dev_currCorruptW;


        internal void Apply(Vector3 offsetGlobal, float freqStep)
        {
            if (!_active) return;

            var ampl = _amplitude;
            var freq = _frequency * freqStep;

            if (_dynamicAmplitude)
            {
                var noiseSeed = _noiseSeedNum + freq;

                _noiseSeedNum = noiseSeed;

                var multiplicator = Mathf.PerlinNoise(noiseSeed, 0f);

                //for (var i = 0; i < 3; i++)
                //{
                //    ampl *= 0.5f;
                //    freqStep *= 2f;
                //    noiseSeed += freqStep;

                //    multiplicator += Mathf.PerlinNoise(noiseSeed, 0f);
                //}

                ampl *= multiplicator;
            }

            if (_corruptOffset)
            {
                var noiseSeed = new Vector4(
                    _noiseSeedVec.x + freq,
                    _noiseSeedVec.y + freq,
                    _noiseSeedVec.z + freq,
                    _noiseSeedVec.w + freq
                    );

                _noiseSeedVec = noiseSeed;

                var x = Mathf.PerlinNoise(noiseSeed.x, 0f) - 0.5f;
                var y = Mathf.PerlinNoise(0f, noiseSeed.y) - 0.5f;
                var z = Mathf.PerlinNoise(noiseSeed.z, noiseSeed.z) - 0.5f;
                var w = Mathf.PerlinNoise(noiseSeed.w, 0f) - 0.5f;

                //for (var i = 0; i < 3; i++)
                //{
                //    ampl *= 0.5f;
                //    freq *= 2f;

                //    x += Mathf.PerlinNoise(noiseSeed.x + freq, 0f) - 0.5f;
                //    y += Mathf.PerlinNoise(0f, noiseSeed.y + freq) - 0.5f;

                //    var zArg = noiseSeed.z + freq;
                //    z += Mathf.PerlinNoise(zArg, zArg) - 0.5f;
                //    w += Mathf.PerlinNoise(noiseSeed.x, 1f) - 0.5f;
                //}

                var noiseAxis = new Vector3(x, y, z).normalized;

                var rot = Quaternion.AngleAxis(w * _corruptCeilDeg, noiseAxis);

                offsetGlobal = rot * offsetGlobal;

                dev_currCorruptEuler = rot.eulerAngles;
                dev_currCorruptW = w * _corruptCeilDeg;
            }

            _effector.positionOffset += offsetGlobal * ampl;

            dev_currAmpl = ampl;
        }

        internal void OnSettingChanged(bool enable, AniMorphXml.IK_PosOffsetCfg cfg)
        {
            _active = enable;

            if (!enable) return;

            _amplitude = cfg.amplitude;
            _frequency = cfg.frequency;
            _dynamicAmplitude = cfg.dynamicAmplitude;

            _corruptOffset = cfg.corruptOffset;
            _corruptCeilDeg = cfg.corruptCeilDeg * 4f;
        }

    }
}
