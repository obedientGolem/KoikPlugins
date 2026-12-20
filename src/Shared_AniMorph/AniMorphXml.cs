using BepInEx;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml.Serialization;

namespace AniMorph
{
    [XmlRoot("AniMorphXml")]
    public class AniMorphXml
    {
        public IK_PosOffsetCfg IK_PosOffset_Core { get; set; } = new(amplitude: 0.67f);

        public IK_PosOffsetCfg IK_PosOffset_ShoulderL { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_ShoulderR { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_HipL { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_HipR { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_HandL { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_HandR { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_FeetL { get; set; } = new();

        public IK_PosOffsetCfg IK_PosOffset_FeetR { get; set; } = new();


        public class IK_PosOffsetCfg
        {
            public IK_PosOffsetCfg()
            {
                amplitude = 1f;
                frequency = 0.165f;
                dynamicAmplitude = true;
                corruptOffset = true;
                corruptCeilDeg = 45f;
            }

            public IK_PosOffsetCfg(float amplitude = 1f, float frequency = 0.33f, bool dynamicAmplitude = true, bool corruptOffset = true, float corruptCeilDeg = 45f)
            {
                this.amplitude = amplitude;
                this.frequency = frequency;
                this.dynamicAmplitude = dynamicAmplitude;
                this.corruptOffset = corruptOffset;
                this.corruptCeilDeg = corruptCeilDeg;
            }

            public float amplitude;
            public float frequency;
            public bool dynamicAmplitude;
            public bool corruptOffset;
            public float corruptCeilDeg;

        }
    }
}
