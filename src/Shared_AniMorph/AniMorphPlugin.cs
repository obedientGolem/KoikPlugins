using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KKABMX.Core;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Utilities;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using LBUtils;
using static AniMorph.MotionModifier;
using System.IO;
using System.Xml.Serialization;

namespace AniMorph
{
    [BepInPlugin(GUID, Name, Version)]
    [BepInProcess(KoikatuAPI.GameProcessName)]
    [BepInProcess(KoikatuAPI.StudioProcessName)]
    [BepInDependency(KKABMX_Core.GUID, KKABMX_Core.Version)]
    [BepInDependency(LBUtilsPlugin.GUID, LBUtilsPlugin.Version)]
#if KK
    [BepInProcess(KoikatuAPI.GameProcessNameSteam)]
#endif
    public class AniMorphPlugin : BaseUnityPlugin
    {
#if VR
        public const string Name = "Anisotropic Morph VR";
        public const string GUID = "koik.anisotropicmorph.vr";
#else
        public const string Name = "Anisotropic Morph";
        public const string GUID = "koik.anisotropicmorph";
#endif
        public const string Version = "0.9";

        internal const float OneThird = (1f / 3f);
        internal const float TwoThirds = (2f / 3f);
        internal const float OneSixth = (1f / 6f);

        internal new static ManualLogSource Logger;

        public static ConfigEntry<Sex> EnableSex;
        public static ConfigEntry<Scn> EnableScene;
        public static ConfigEntry<bool> MaleEnableDB;
        public static ConfigEntry<bool> IK_SecondPass;
        public static ConfigEntry<float> GlobalNoiseFreq;
        public static ConfigEntry<IK_BodyPartMask> IK_PosOffset;

        public static ConfigEntry<bool> DevResetOnLag;

        private const float Ceiling = 2f;

        public static readonly Dictionary<Body, ConfigType> ConfigDic = [];
        internal static AniMorphXml AuxConfig;

        internal static readonly ClothesKind[] clothesKindValues = Enum.GetValues(typeof(ClothesKind)) as ClothesKind[];

        internal static readonly Effect[] effectValues = Enum.GetValues(typeof(Effect)) as Effect[];

        internal static readonly Axis[] axisValues = Enum.GetValues(typeof(Axis)) as Axis[];

        internal static readonly NoiseType[] noiseTypeValues = Enum.GetValues(typeof(NoiseType)) as NoiseType[];

        internal static readonly PosFx[] posFxValues = Enum.GetValues(typeof(PosFx)) as PosFx[];
        internal static readonly RotFx[] rotFxValues = Enum.GetValues(typeof(RotFx)) as RotFx[];
        internal static readonly FxAux[] rotFxAuxValues = Enum.GetValues(typeof(FxAux)) as FxAux[];


        private float _settingChangedTimestamp;

        private static readonly List<string> _currLoadedScenes = [];


        #region UnityMethods


        private void Awake()
        {
            Logger = base.Logger;

            SceneManager.sceneLoaded += TryEnable;
        }

        private void TryEnable(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (!scene.name.Equals("Title", StringComparison.Ordinal)) return;

            SceneManager.sceneLoaded -= TryEnable;

#if VR
            if (!KK_VR.VRPlugin.PluginEnabled)
            {
                Destroy(this);
                return;
            }
#else
            var enable = false;

            var type = AccessTools.TypeByName("KK_VR.VRPlugin");
            if (type == null)
            {
                enable = true;
            }
            else
            {
                var prop = type.GetProperty("PluginEnabled", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

                if (prop == null || prop.PropertyType != typeof(bool) || !(bool)prop.GetValue(null, null))
                {
                    enable = true;
                }
            }

            if (!enable)
            {            
                Destroy(this);
                return;
            }

#endif


            DevResetOnLag = Config.Bind("", "DevResetOnLag", false,
                new ConfigDescription("", null, new ConfigurationManagerAttributes { Order = 200 }));

            EnableSex = Config.Bind("", "EnableSex", Sex.Male | Sex.Female,
                new ConfigDescription("Choose none to disable", null, new ConfigurationManagerAttributes { Order = 100 }));

            EnableScene = Config.Bind("", "EnableScene", Scn.Adv | Scn.Talk | Scn.HScene,
                new ConfigDescription("Choose none to disable", null, new ConfigurationManagerAttributes { Order = 99 }));

            IK_SecondPass = Config.Bind("", "IK SecondPass", false,
                new ConfigDescription("", null, new ConfigurationManagerAttributes { Order = 98 }));

            GlobalNoiseFreq = Config.Bind("", "Noise frequency", 1.33f,
                new ConfigDescription("How fast noise corruption changes\nTime in seconds", new AcceptableValueRange<float>(0.33f, 3f),
                new ConfigurationManagerAttributes { Order = 97, ShowRangeAsPercent = false }));

            IK_PosOffset = Config.Bind("", "IK PosOffset", IK_BodyPartMask.None,
                new ConfigDescription("Reload the plugin (on/off in this config menu) or the character to update effect.", null, new ConfigurationManagerAttributes { Order = 96 }));

            CharacterApi.RegisterExtraBehaviour<AniMorphCharaController>(GUID);

            BindConfig();

            var handler = new EventHandler(AdjustAllowedEffects);

            foreach (Body eVal in Enum.GetValues(typeof(Body)))
            {
                if (ConfigDic.TryGetValue(eVal, out var value))
                    AddSettingChangedParam(value, handler);
            }

            ReadXML();

            IK_PosOffset.SettingChanged += (_, _1) => ReadXML();

            Config.SettingChanged += OnSettingChanged;

            MaleEnableDB = Config.Bind("", "MaleEnableDB", true, new ConfigDescription("Force enable Dynamic Bones on males in Main Game as they are usually turned off", null, new ConfigurationManagerAttributes { Order = 99 }));

            MaleEnableDB.SettingChanged += (_, _) => HooksMaleEnableDB.ApplyHooks();
            // Avoid hooking this one up for UpdateConfig().

            Hooks.ApplyHooks();
            HooksMaleEnableDB.ApplyHooks();

            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;


        }

        private void Update()
        {
            if (_settingChangedTimestamp != 0f && (Time.time > _settingChangedTimestamp))
            {
                _settingChangedTimestamp = 0f;
                AniMorphCharaController.OnSettingChanged();
            }

            AniMorphCharaController.OnEarlyUpdate();
        }


#endregion



        internal void ReadXML()
        {
            var dir = Path.Combine(
                Path.GetDirectoryName(Info.Location),
                "AniMorph.xml"
                );

            var serializer = new XmlSerializer(typeof(AniMorphXml));

            if (!File.Exists(dir))
            {
                AuxConfig = new();

                using var stream = File.Create(dir);

                serializer.Serialize(stream, AuxConfig);
            }
            else
            {
                using var stream = File.OpenRead(dir);

                AuxConfig = (AniMorphXml)serializer.Deserialize(stream);
            }
        }


        #region SceneCheck


        internal static bool IsSceneLoaded(string name) => _currLoadedScenes.Contains(name);
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _currLoadedScenes.Add(scene.name); 
        private void OnSceneUnloaded(Scene scene) => _currLoadedScenes.Remove(scene.name);


        #endregion


        private void BindConfig()
        {
            #region Head

            ConfigDic.Add(Body.Head,
                new(
                    body: Body.Head,
                    config: Config,
                    order: 10000,
                    effect: Effect.Pos,

                    noiseTypePos: NoiseType.Flat | NoiseType.Damping,
                    noiseTypeRot: NoiseType.None,

                    noiseAmplPos: 0.33f,
                    noiseAmplRot: 0.33f,

                    posSpring: 0.67f,
                    posDamping: 0.67f,

                    posFx: PosFx.Slow,
                    posFxStr: 0.5f,
                    posFxLen: 0.22f,

                    rotSpring: 1f,
                    rotDamping: 1f,
                    rotRate: 3f,
                    rotFx: RotFx.None,
                    rotFxStr: 1f,
                    rotFxLen: 0.22f


                    )
                );

            #endregion


            #region Shoulders

            ConfigDic.Add(Body.Shoulders,
                new(
                    body: Body.Shoulders,
                    config: Config,
                    order: 9000,
                    effect: Effect.Pos,
                    disableWhenClothes: ClothesKind.None,

                    noiseAmplPos: 0.5f,
                    noiseAmplRot: 0.025f,
                    noiseAmplScl: 0.15f,

                    posSpring: 0.75f,
                    posDamping: 0.75f,

                    posFx: PosFx.Slow,
                    posFxStr: 0.5f,
                    posFxLen: 0.11f,

                    rotSpring: 0.67f,
                    rotDamping: 0.67f,
                    rotRate: 3f,
                    rotFx: RotFx.None,
                    rotFxStr: 1f,
                    rotFxLen: 0.22f,

                    sclSpring: 1f,
                    sclDamping: 0.67f,
                    sclRate: 8f,
                    sclDistortion: 0.4f,
                    sclPreserveVolume: true,

                    tetherMultiplier: null,
                    tetherFrequency: null,
                    tetherDamping: null,
                    tetherMaxDeg: null,

                    rotOffsetRollDeg: null,
                    rotOffsetRollFaceUpFactor: null,

                    posOffsetPitchFaceDown: null,
                    posOffsetPitchUpsideDown: null,
                    posOffsetRoll: null,

                    sclOffsetFaceUp: null,
                    sclOffsetFaceUpPerpAxesFactor: null,
                    sclOffsetFaceDown: null,
                    sclOffsetFaceDownPerpAxesFactor: null
                    )
                );

            #endregion


            #region Chest

            ConfigDic.Add(Body.Ribcage,
                new(
                    body: Body.Ribcage,
                    config: Config,
                    order: 8000,
                    effect: Effect.Pos | Effect.Rot,
                    disableWhenClothes: ClothesKind.None,

                    noiseTypePos: NoiseType.Flat | NoiseType.Damping,
                    noiseTypeRot: NoiseType.Flat | NoiseType.Delta,
                    noiseTypeScl: NoiseType.None,

                    noiseAmplPos: 0.5f,
                    noiseAmplRot: 0.025f,
                    noiseAmplScl: 0.15f,

                    posSpring: 1f,
                    posDamping: 0.75f,
                    posFx: PosFx.Slow,
                    posFxStr: 0.5f,
                    posFxLen: 0.22f,

                    rotSpring: 0.6f,
                    rotDamping: 1f,
                    rotRate: 3f,
                    rotFx: RotFx.None,
                    rotFxStr: 1f,
                    rotFxLen: 0.22f,

                    sclSpring: 1f,
                    sclDamping: 0.67f,
                    sclRate: 8f,
                    sclDistortion: 0.4f,
                    sclPreserveVolume: true,

                    tetherMultiplier: null,
                    tetherFrequency: null,
                    tetherDamping: null,
                    tetherMaxDeg: null,

                    rotOffsetRollDeg: 20,
                    rotOffsetRollFaceUpFactor: 3,

                    posOffsetPitchFaceDown: 0.0175f,
                    posOffsetPitchUpsideDown: 0.05f,
                    posOffsetRoll: new Vector3(0.0175f, -0.02f, 0f),

                    sclOffsetFaceUp: new Vector3(0.2f, 0f, 0f),
                    sclOffsetFaceUpPerpAxesFactor: 1f,
                    sclOffsetFaceDown: new Vector3(0.2f, 0f, 0f),
                    sclOffsetFaceDownPerpAxesFactor: 1f
                    )
                );

#endregion


            #region Breast

            ConfigDic.Add(Body.Breast,
                new(
                    body: Body.Breast,
                    config: Config,
                    order: 7000,
                    effect: Effect.Pos | Effect.Rot | Effect.Tether | Effect.Scl | Effect.PosOffset | Effect.RotOffset | Effect.SclOffset,
                    disableWhenClothes: ClothesKind.Top | ClothesKind.Bra,

                    noiseTypePos: NoiseType.Flat | NoiseType.Damping,
                    noiseTypeRot: NoiseType.Flat | NoiseType.Delta,
                    noiseTypeScl: NoiseType.None,

                    noiseAmplPos: 0.67f,
                    noiseAmplRot: 0.5f,
                    noiseAmplScl: 0.15f,

                    posSpring: 0.67f,
                    posDamping: 1f, 
                    posFx: PosFx.Freeze,
                    posFxStr: 0.5f,
                    posFxLen: 0.22f,

                    rotSpring: 0.6f,
                    rotDamping: 0.7f,
                    rotRate: 3f,
                    rotFx: RotFx.None,
                    rotFxStr: 0.67f,
                    rotFxLen: 0.167f,

                    sclSpring: 1f,
                    sclDamping: 0.67f,
                    sclDistortion: 0.33f,
                    sclRate: 2f,
                    sclPreserveVolume: true,

                    tetherMultiplier: 0.67f,
                    tetherFrequency: 1f,
                    tetherDamping: 0.3f,
                    tetherMaxDeg: 30,

                    rotOffsetRollDeg: 20,
                    rotOffsetRollFaceUpFactor: 0.2f,

                    posOffsetPitchFaceDown: 0.0175f,
                    posOffsetPitchUpsideDown: 0.05f,
                    posOffsetRoll: new Vector3(0.0175f, -0.02f, 0f),

                    sclOffsetFaceUp: new Vector3(0f, 0f, -0.15f),
                    sclOffsetFaceUpPerpAxesFactor: 0.85f,
                    sclOffsetFaceDown: new Vector3(0f, 0f, 0.2f),
                    sclOffsetFaceDownPerpAxesFactor: 1.4f
                    )
                );

            #endregion


            #region Pelvis

            ConfigDic.Add(Body.Pelvis,
                new(
                    body: Body.Pelvis,
                    config: Config,
                    order: 5000,
                    effect: Effect.Pos | Effect.Rot | Effect.Scl,
                    disableWhenClothes: ClothesKind.Panty,

                    noiseTypePos: NoiseType.Flat | NoiseType.Damping,
                    noiseTypeRot: NoiseType.Flat | NoiseType.Delta,
                    noiseTypeScl: NoiseType.None,

                    noiseAmplPos: 0.33f,
                    noiseAmplRot: 0.1f,
                    noiseAmplScl: 0.15f,

                    posSpring: 0.67f,
                    posDamping: 0.67f,
                    posFx: PosFx.Slow,
                    posFxStr: 0.5f,
                    posFxLen: 0.22f,

                    rotSpring: 0.67f,
                    rotDamping: 1f,
                    rotRate: 3f,
                    rotFx: RotFx.None,
                    rotFxStr: 1f,
                    rotFxLen: 0.11f,

                    sclSpring: 1f,
                    sclDamping: 0.67f,
                    sclRate: 10f,
                    sclDistortion: 0.4f,
                    sclPreserveVolume: true,

                    rotOffsetRollDeg: 20,
                    rotOffsetRollFaceUpFactor: 0.15f,

                    posOffsetPitchFaceDown: 0.0175f,
                    posOffsetPitchUpsideDown: 0.05f,
                    posOffsetRoll: new Vector3(0.0175f, -0.02f, 0f),

                    sclOffsetFaceUp: new Vector3(0f, 0f, -0.075f),
                    sclOffsetFaceUpPerpAxesFactor: 1f,
                    sclOffsetFaceDown: new Vector3(0.2f, 0f, 0f),
                    sclOffsetFaceDownPerpAxesFactor: 1f
                    )
                );

            #endregion

            #region Thighs

            ConfigDic.Add(Body.Leg,
                new(
                    body: Body.Leg,
                    config: Config,
                    order: 4000,
                    effect: Effect.Pos,
                    disableWhenClothes: ClothesKind.None,

                    noiseTypePos: NoiseType.Damping,
                    noiseTypeRot: NoiseType.Flat,
                    noiseTypeScl: NoiseType.None,

                    noiseAmplPos: 0.33f,
                    noiseAmplRot: 0.67f,
                    noiseAmplScl: 0f,

                    posSpring: 0.67f,
                    posDamping: 1f,
                    posFx: PosFx.Slow,
                    posFxStr: 0.67f,
                    posFxLen: 0.22f,

                    rotSpring: 0.5f,
                    rotDamping: 1f,
                    rotRate: 3f,
                    rotFx: RotFx.None,
                    rotFxStr: 1f,
                    rotFxLen: 0.167f,

                    sclSpring: 1f,
                    sclDamping: 0.67f,
                    sclRate: 8f,
                    sclDistortion: 0.5f,
                    sclPreserveVolume: true,

                    tetherMultiplier: null,
                    tetherFrequency: null,
                    tetherDamping: null,
                    tetherMaxDeg: null,

                    rotOffsetRollDeg: 15,
                    rotOffsetRollFaceUpFactor: 0.5f,

                    posOffsetPitchFaceDown: 0.0175f,
                    posOffsetPitchUpsideDown: 0.05f,
                    posOffsetRoll: new Vector3(0.035f, 0f, 0f),

                    sclOffsetFaceUp: new Vector3(0f, 0f, 0.2f),
                    sclOffsetFaceUpPerpAxesFactor: 1f,
                    sclOffsetFaceDown: new Vector3(0f, 0f, 0.2f),
                    sclOffsetFaceDownPerpAxesFactor: 1f
                    )
                );

            #endregion

        }


        private void AddSettingChangedParam(object obj, EventHandler handler)
        {
            var fields = obj.GetType()
                .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);

            var configEntryType = typeof(ConfigEntry<Effect>);

            foreach (var field in fields)
            {
                var fieldType = field.FieldType;

                if (fieldType.IsGenericType &&
                    fieldType.GetGenericTypeDefinition() == configEntryType)
                {
                    var instance = field.GetValue(obj);

                    if (instance == null)
                        continue;

                    var eventInfo = fieldType.GetEvent("SettingChanged");

                    if (eventInfo == null)
                        continue;

                    eventInfo.AddEventHandler(instance, handler);
                }
            }
        }

        private void OnSettingChanged(object sender, EventArgs e) => _settingChangedTimestamp = Time.time + 0.44f;

        private void AdjustAllowedEffects(object sender, EventArgs e)
        {
            foreach (var kv in ConfigDic)
            {
                var allowedEffects = kv.Value.allowedEffects;

                foreach (var effect in effectValues)
                {
                    if ((allowedEffects & effect) == 0)
                    {
                        kv.Value.Effects.Value &= ~effect;
                    }
                }

                if ((kv.Value.PosFx.Value & PosFx.Auto) != 0)
                {
                    kv.Value.PosFx.Value = PosFx.Auto;
                }
            }
        }


        #region Types


        [Flags]
        public enum Effect
        {
            None = 0,
            Pos = 1 << 0,
            Rot = 1 << 1,
            Scl = 1 << 2,
            Tether = 1 << 3,
            PosOffset = 1 << 4,
            RotOffset = 1 << 5,
            SclOffset = 1 << 6,
            //DevAnything = 1 << 7,
        }

        public enum Body
        {
            //Cheeks,
            Head,
            Shoulders,
            Ribcage,
            Breast,
            //Tummy,
            Pelvis,
            Leg,
        }

        internal enum IK_BodyPart
        {
            None      = -1,
            Core      = 0,
            ShoulderL = 1,
            ShoulderR = 2,
            HipL      = 3,
            HipR      = 4,
            HandL     = 5,
            HandR     = 6,
            FeetL     = 7,
            FeelR     = 8
        }

        [Flags]
        public enum IK_BodyPartMask
        {
            None      = 0,
            Core      = 1 << 0,
            ShoulderL = 1 << 1,
            ShoulderR = 1 << 2,
            HipL      = 1 << 3,
            HipR      = 1 << 4,
            HandL     = 1 << 5,
            HandR     = 1 << 6,
            FeetL     = 1 << 7,
            FeelR     = 1 << 8
        }


        [Flags]
        public enum Axis
        {
            All = 0,
            X = 1 << 0,
            Y = 1 << 1,
            Z = 1 << 2,
        }

        [Flags]
        public enum Sex
        {
            None = 0,
            Male = 1 << 0,
            Female = 1 << 1,
        }

        [Flags]
        public enum Scn
        {
            None = 0,
            Adv = 1 << 0,
            Talk = 1 << 1,
            HScene = 1 << 2,
        }

        [Flags]
        public enum ClothesKind
        {
            None = 0,
            Top = 1 << 0,
            Bot = 1 << 1,
            Bra = 1 << 2,
            Panty = 1 << 3,
            Gloves = 1 << 4,
            Pantyhose = 1 << 5,
            Socks = 1 << 6,
#if KK
            ShoesIn = 1 << 7,
            ShoesOut = 1 << 8,
#elif KKS
            Shoes = 1 << 7,
#endif
        }

        [Flags]
        public enum PosFx
        {
            None     = 0,
            Freeze = 1 << 0,
            Slow = 1 << 1,
            Impulse   = 1 << 2,

            // TODO.
            Mixed = 1 << 3,
            // Editor's choice. Get what I like.
            Auto = 1 << 4,
        }
        [Flags]
        public enum RotFx
        {
            None    = 0,
            Freeze  = (1 << 0),
            Slow    = (1 << 1),
            Impulse = (1 << 2),
            Wobble = (1 << 3),
        }
        [Flags]
        internal enum FxAux
        {
            None = 0,
            // Increases damping.
            Stabilize = (1 << 0),
            // Decreases torque.
            Bleed = (1 << 1),
        }



        [Flags]
        public enum NoiseType
        {
            None     = 0,
            Flat     = (1 << 0),
            Delta    = (1 << 1),
            Damping  = (1 << 2),
        }



        public class ConfigType
        {
            private const float _ceil =
#if DEBUG
                3f
#else
                1f
#endif
                ;
            public ConfigType(
                Body body,
                ConfigFile config,
                int order,

                Effect effect,
                //bool adjustForSize,


                //Axis noisePosAxes,
                //Axis noiseRotAxes,
                //Axis noiseSclAxes,

                float posSpring,
                float posDamping,

                PosFx posFx,
                float posFxStr,
                float posFxLen,

                NoiseType? noiseTypePos = null,
                NoiseType? noiseTypeRot = null,
                NoiseType? noiseTypeScl = null,

                float? noiseAmplPos = null,
                float? noiseAmplRot = null,
                float? noiseAmplScl = null,

                ClothesKind? disableWhenClothes = null,

                float? rotSpring = null,
                float? rotDamping = null,
                float? rotRate = null,

                RotFx? rotFx = null,
                float? rotFxStr = null,
                float? rotFxLen = null,

                float? sclSpring = null,
                float? sclDamping = null,
                float? sclRate = null,
                float? sclDistortion = null,
                bool? sclPreserveVolume = null,

                float? tetherMultiplier = null,
                float? tetherFrequency = null,
                float? tetherDamping = null,
                int? tetherMaxDeg = null,

                int? rotOffsetRollDeg = null,
                float? rotOffsetRollFaceUpFactor = null,

                float? posOffsetPitchFaceDown = null,
                float? posOffsetPitchUpsideDown = null,
                Vector3? posOffsetRoll = null,

                Vector3? sclOffsetFaceUp = null,
                float? sclOffsetFaceUpPerpAxesFactor = null,
                Vector3? sclOffsetFaceDown = null,
                float? sclOffsetFaceDownPerpAxesFactor = null

                )
            {
                var name = body.ToString();

                Effects = config.Bind(name, "Effects",
                effect,
                new ConfigDescription("Select effects to apply to the breast (bone)\nOnly appropriate effects can be selected\n" +
                "Linear – position of the bone is adjusted as if the bone was attached by an elastic band\n" +
                "Angular – rotation of the bone is adjusted as if the bone was a rod with an elastic attachment point, uses rotation of the bone\n" +
                "Tethering – rotation of the bone is adjusted as if the bone was a rod with an elastic attachment point, uses 'Linear' effect, synergies with 'Angular' effect\n" +
                "Acceleration – scale of the bone is extended along the axis of velocity and shrunk along perpendicular ones\n" +
                "Deceleration – scale of the bone is shrunk along the axis of deceleration and extended along perpendicular ones\n" +
                "gravityLinear – position of the bone is adjusted based on the rotation of the bone in the world space as imitation of the gravity\n" +
                "gravityAngular – rotation of the bone is adjusted based on the rotation of the bone in the world space as imitation of the gravity\n" +
                "gravityScale – scale of the bone is adjusted based on the rotation of the bone in the world space as imitation of the gravity",
                null, new ConfigurationManagerAttributes { Order = order }));

                DisableWhenClothes = disableWhenClothes == null ? null :config.Bind(name, "DisableClothed", (ClothesKind)disableWhenClothes,
                    new ConfigDescription("Don't apply effects when particular piece of clothing is fully present", null, new ConfigurationManagerAttributes { Order = order - 5 }));


                //AdjustForSize = config.Bind(name, "AdjustForSize", adjustForSize,
                //    new ConfigDescription("Adjust effects for the breast size\nUpdates after the scene change", null, new ConfigurationManagerAttributes { Order = order - 6 }));

                // ExtraChaos Rot 
                // RotAxes
                // RotFactor
                //ExtraChaos = config.Bind(name, "AdjustForSize", adjustForSize,
                //    new ConfigDescription("Adjust effects for the breast size\nUpdates after the scene change", null, new ConfigurationManagerAttributes { Order = order - 6 }));


                var isRot = rotSpring != null && rotDamping != null && rotRate != null && rotFx != null && rotFxStr != null && rotFxLen != null; 
                var isScl = sclSpring != null && sclDamping != null && sclDistortion != null && sclRate != null && sclPreserveVolume != null;
                var isTether = tetherMultiplier != null && tetherFrequency != null && tetherDamping != null && tetherMaxDeg != null;
                var isPosOffset = posOffsetPitchFaceDown != null && posOffsetPitchUpsideDown != null && posOffsetRoll != null;
                var isRotOffset = rotOffsetRollDeg != null && rotOffsetRollFaceUpFactor != null;
                var isSclOffset = sclOffsetFaceUp != null && sclOffsetFaceUpPerpAxesFactor != null && sclOffsetFaceDown != null && sclOffsetFaceDownPerpAxesFactor != null;

                if (noiseTypePos != null && noiseAmplPos != null)
                {
                    NoiseTypePos = config.Bind(name, "Noise Type Pos", (NoiseType)noiseTypePos,
                        new ConfigDescription(
                            "Works best solo or in pairs, otherwise will feel oversaturated and incoherent.\n" +
                            "Amplitude and frequency scale with the speed of animation and linear velocity of the body part.\n\n" +
                            $"[{NoiseType.Flat}] – adds subtle movement, prominence coincides with the speed.\n" +
                            $"[{NoiseType.Delta}] – corrupts the movement, prominent at medium-high speeds.\n" +
                            $"[{NoiseType.Damping}] – corrupts the movement, prominent at low-medium speeds.", 
                            null,
                            new ConfigurationManagerAttributes { Order = order - 7, ShowRangeAsPercent = false }));

                    NoiseAmplitudePos = config.Bind(name, "Noise Amplitude Pos", (float)noiseAmplPos,
                        new ConfigDescription("Intensity of noise.", new AcceptableValueRange<float>(0f, 1f),
                        new ConfigurationManagerAttributes { Order = order - 10, ShowRangeAsPercent = false }));                    
                }

                if (noiseTypeRot != null && noiseAmplRot != null)
                {
                    NoiseTypeRot = config.Bind(name, "Noise Type Rot", (NoiseType)noiseTypeRot,
                        new ConfigDescription("", null,
                        new ConfigurationManagerAttributes { Order = order - 8, ShowRangeAsPercent = false }));

                    NoiseAmplitudeRot = config.Bind(name, "Noise Amplitude Rot", (float)noiseAmplRot,
                        new ConfigDescription("", new AcceptableValueRange<float>(0f, _ceil),
                        new ConfigurationManagerAttributes { Order = order - 11, ShowRangeAsPercent = false }));

                }

                if (noiseTypeScl != null && noiseAmplScl != null)
                {
                    NoiseTypeScl = config.Bind(name, "Noise Type Scl", (NoiseType)noiseTypeScl,
                        new ConfigDescription("", null,
                        new ConfigurationManagerAttributes { Order = order - 9, ShowRangeAsPercent = false }));

                    NoiseAmplitudeScl = config.Bind(name, "Noise Amplitude Rot", (float)noiseAmplScl,
                        new ConfigDescription("", new AcceptableValueRange<float>(0f, _ceil),
                        new ConfigurationManagerAttributes { Order = order - 12, ShowRangeAsPercent = false }));
                }



                //NoisePosAxes = config.Bind(name, "NoisePosAxes", noisePosAxes,
                //    new ConfigDescription("", null, new ConfigurationManagerAttributes { Order = order - 11 }));

                //NoiseRotAxes = config.Bind(name, "NoiseRotAxes", noiseRotAxes,
                //    new ConfigDescription("", null, new ConfigurationManagerAttributes { Order = order - 12 }));

                //NoiseSclAxes = config.Bind(name, "NoiseSclAxes", noiseSclAxes,
                //    new ConfigDescription("", null, new ConfigurationManagerAttributes { Order = order - 13 }));



                PosSpring = config.Bind(name, "Position Spring", posSpring,
                    new ConfigDescription(
                        "0 – stretches like a cotton candy\n" +
                        "1 – stretches like a jelly\n" +
                        "The balance between Spring and Damping is the main defining factor of the positional catch-up.",
                   new AcceptableValueRange<float>(0f, Ceiling), new ConfigurationManagerAttributes { Order = order - 15, ShowRangeAsPercent = false }));

                PosDamping = config.Bind(name, "Position Damping", posDamping,
                    new ConfigDescription(
                        "0 – returns back like a jelly\n" +
                        "1 – returns back like a cotton candy\n" +
                        "The balance between Spring and Damping is the main defining factor of the positional catch-up.",
                    new AcceptableValueRange<float>(0f, Ceiling), new ConfigurationManagerAttributes { Order = order - 20, ShowRangeAsPercent = false }));

                PosFx = config.Bind(name, "Position Fx", posFx,
                    new ConfigDescription(
                        "Works best solo or in pairs. Reduce length when in a pair.\n" +
                        "Triggered after velocity reverse." +
                        $"{AniMorphPlugin.PosFx.Freeze} – stands still for a moment.\n" +
                        $"{AniMorphPlugin.PosFx.Slow} – slows-down the acceleration.\n" +
                        $"{AniMorphPlugin.PosFx.Impulse} – speeds-up the acceleration.", 
                        null,
                    new ConfigurationManagerAttributes { Order = order - 21 }));

                PosFxStr = config.Bind(name, "Position Fx Strength", posFxStr,
                    new ConfigDescription(
                        $"{AniMorphPlugin.PosFx.Freeze} – no effect.\n" +
                        $"{AniMorphPlugin.PosFx.Slow} – how slow to go.\n" +
                        $"{AniMorphPlugin.PosFx.Impulse} – how fast to go.",
                    new AcceptableValueRange<float>(0f, 1f), new ConfigurationManagerAttributes { Order = order - 22, ShowRangeAsPercent = false }));

                PosFxLen = config.Bind(name, "Position Fx Length", posFxLen,
                    new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f), 
                    new ConfigurationManagerAttributes { Order = order - 23, ShowRangeAsPercent = false }));

                if (isRot)
                {
                    RotSpring = config.Bind(name, "Rotation Spring", (float)rotSpring,
                        new ConfigDescription("How much of angular movement to consider for calculations.\nArbitrary, has no direct correlation to units of rotation.",
                            new AcceptableValueRange<float>(0.1f, 2f), new ConfigurationManagerAttributes { Order = order - 40, ShowRangeAsPercent = false }));

                    RotDamping = config.Bind(name, "Rotation Damping", (float)rotDamping,
                        new ConfigDescription("How fast passive negation of rotational catch-up happens.\nArbitrary, has no direct correlation to units of rotation.",
                        new AcceptableValueRange<float>(0.1f, 2f), new ConfigurationManagerAttributes { Order = order - 45, ShowRangeAsPercent = false }));

                    RotRate = config.Bind(name, "Rotation Rate", (float)rotRate,
                        new ConfigDescription("How much change is allowed per iteration.", // Probably
                        new AcceptableValueRange<float>(1f, 10f), new ConfigurationManagerAttributes { Order = order - 50, ShowRangeAsPercent = false }));

                    RotFx = config.Bind(name, "Rotation Fx", (RotFx)rotFx,
                        new ConfigDescription(
                            "Activates on the momentum reversal for the length of the effect\n" +
                            "   Freeze  – freeze the rotation\n" +
                            "   Slow    – slowdown the rotation\n" +
                            "   Impulse – add extra angular velocity to the rotation\n" +
                            "   Haywire – send the rotation haywire", 
                            null,
                        new ConfigurationManagerAttributes { Order = order - 51 }));

                    RotFxStr = config.Bind(name, "Rotation Fx Strength", (float)rotFxStr,
                        new ConfigDescription(
                            "Freeze  – bigger value makes rotation settle down faster after freeze.\n" +
                            "Slow    – tba.n\n" +
                            "Impulse – bigger value makes impulse bigger." ,
                        new AcceptableValueRange<float>(0f, 3f), new ConfigurationManagerAttributes { Order = order - 52 }));

                    RotFxLen = config.Bind(name, "Rotation Fx Length", (float)rotFxLen,
                        new ConfigDescription("", new AcceptableValueRange<float>(0f, 1f),
                        new ConfigurationManagerAttributes { Order = order - 53, ShowRangeAsPercent = false }));
                }


                if (isScl)
                {
                    SclSpring = config.Bind(name, "Scale Spring", (float)sclSpring,
                        new ConfigDescription("How much the velocity influences the scale.",
                        null/*new AcceptableValueRange<float>(0.1f, 1f)*/, new ConfigurationManagerAttributes { Order = order - 65, ShowRangeAsPercent = false }));

                    SclDamping = config.Bind(name, "Scale Damping", (float)sclDamping,
                        new ConfigDescription("",
                        null/*new AcceptableValueRange<float>(0.1f, _ceil)*/, new ConfigurationManagerAttributes { Order = order - 66, ShowRangeAsPercent = false }));

                    SclDistort = config.Bind(name, "Scale Distortion", (float)sclDistortion,
                        new ConfigDescription("How much the scale can change, 1 ± this value.",
                        new AcceptableValueRange<float>(0f, 1f), new ConfigurationManagerAttributes { Order = order - 70, ShowRangeAsPercent = false }));

                    SclRate = config.Bind(name, "Scale Interpolation Speed", (float)sclRate,
                        new ConfigDescription("How fast the scale offset changes.",
                        null/*new AcceptableValueRange<float>(0f, 10f)*/, new ConfigurationManagerAttributes { Order = order - 75, ShowRangeAsPercent = false }));

                    SclPreserveVol = config.Bind(name, "Scale Preserve Volume", (bool)sclPreserveVolume,
                        new ConfigDescription("Keep volume consistent", null, new ConfigurationManagerAttributes { Order = order - 80 }));
                }
                

                if (isTether)
                {
                    TetherFactor = config.Bind(name, "TetheringMultiplier", (float)tetherMultiplier,
                        new ConfigDescription("Strength of tethering", new AcceptableValueRange<float>(-5f, 5f),
                        new ConfigurationManagerAttributes { Order = order - 95, ShowRangeAsPercent = false }));

                    TetherFreq = config.Bind(name, "TetheringFrequency", (float)tetherFrequency,
                        new ConfigDescription("Ceiling for the amount oscillation per second",
                        null, new ConfigurationManagerAttributes { Order = order - 100 }));

                    TetherDamp = config.Bind(name, "TetheringDamping", (float)tetherDamping,
                        new ConfigDescription("Strength of negation of tethering",
                        new AcceptableValueRange<float>(0f, 2f), new ConfigurationManagerAttributes { Order = order - 105, ShowRangeAsPercent = false }));

                    TetherMaxDeg = config.Bind(name, "TetheringMaxAngle", (int)tetherMaxDeg,
                        new ConfigDescription("Tethering won't exceed this value in degrees ",
                        new AcceptableValueRange<int>(10, 60), new ConfigurationManagerAttributes { Order = order - 110 }));
                }


                if (isRotOffset)
                {
                    RotOffsetRollDeg = config.Bind(name, "RotOffsetRollDeg", (int)rotOffsetRollDeg,
                    new ConfigDescription("",
                    new AcceptableValueRange<int>(10, 30), new ConfigurationManagerAttributes { Order = order - 115, ShowRangeAsPercent = false }));

                    RotOffsetRollFaceUpFactor = config.Bind(name, "RotOffsetRollFaceUpFactor", (float)rotOffsetRollFaceUpFactor,
                        new ConfigDescription("",
                        new AcceptableValueRange<float>(0f, 1f), new ConfigurationManagerAttributes { Order = order - 120, ShowRangeAsPercent = false }));
                }


                if (isPosOffset)
                {
                    PosOffsetPitchFaceDown = config.Bind(name, "PosOffsetPitchFaceDown", (float)posOffsetPitchFaceDown,
                        new ConfigDescription("",
                        new AcceptableValueRange<float>(0f, 0.1f), new ConfigurationManagerAttributes { Order = order - 125, ShowRangeAsPercent = false }));

                    PosOffsetPitchUpsideDown = config.Bind(name, "PosOffsetPitchUpsideDown", (float)posOffsetPitchUpsideDown,
                        new ConfigDescription("",
                        new AcceptableValueRange<float>(0f, 0.1f), new ConfigurationManagerAttributes { Order = order - 130, ShowRangeAsPercent = false }));

                    PosOffsetRoll = config.Bind(name, "PosOffsetRoll", (Vector3)posOffsetRoll,
                        new ConfigDescription("",
                        null, new ConfigurationManagerAttributes { Order = order - 135, ShowRangeAsPercent = false }));
                }


                if (isSclOffset)
                {
                    SclOffsetFaceUp = config.Bind(name, "SclOffsetFaceUp", (Vector3)sclOffsetFaceUp,
                        new ConfigDescription("",
                        null, new ConfigurationManagerAttributes { Order = order - 140, ShowRangeAsPercent = false }));

                    SclOffsetFaceUpPerpAxesFactor = config.Bind(name, "SclOffsetFaceUpPerpAxesFactor", (float)sclOffsetFaceUpPerpAxesFactor,
                        new ConfigDescription("",
                        null, new ConfigurationManagerAttributes { Order = order - 145, ShowRangeAsPercent = false }));

                    SclOffsetFaceDown = config.Bind(name, "SclOffsetFaceDown", (Vector3)sclOffsetFaceDown,
                        new ConfigDescription("",
                        null, new ConfigurationManagerAttributes { Order = order - 150, ShowRangeAsPercent = false }));

                    SclOffsetFaceDownPerpAxesFactor = config.Bind(name, "SclOffsetFaceDownPerpAxesFactor", (float)sclOffsetFaceDownPerpAxesFactor,
                        new ConfigDescription("",
                        new AcceptableValueRange<float>(0f, 3f), new ConfigurationManagerAttributes { Order = order - 155, ShowRangeAsPercent = false }));
                }

                allowedEffects |= Effect.Pos;

                if (isRot) allowedEffects |= Effect.Rot;
                if (isScl) allowedEffects |= Effect.Scl;
                if (isTether) allowedEffects |= Effect.Tether;
                if (isPosOffset) allowedEffects |= Effect.PosOffset;
                if (isRotOffset) allowedEffects |= Effect.RotOffset;
                if (isSclOffset) allowedEffects |= Effect.SclOffset;
            }

            public ConfigEntry<Effect> Effects;
            //public ConfigEntry<bool> AdjustForSize;
            public ConfigEntry<ClothesKind> DisableWhenClothes;

            public ConfigEntry<NoiseType> NoiseTypePos;
            public ConfigEntry<NoiseType> NoiseTypeRot;
            public ConfigEntry<NoiseType> NoiseTypeScl;

            public ConfigEntry<float> NoiseAmplitudePos;
            public ConfigEntry<float> NoiseAmplitudeRot;
            public ConfigEntry<float> NoiseAmplitudeScl;

            //public ConfigEntry<Axis> NoisePosAxes;
            //public ConfigEntry<Axis> NoiseRotAxes;
            //public ConfigEntry<Axis> NoiseSclAxes;


            //public ConfigEntry<float> PosGravity;
            public ConfigEntry<float> PosSpring;
            public ConfigEntry<float> PosDamping;

            public ConfigEntry<PosFx> PosFx;
            public ConfigEntry<float> PosFxStr;
            public ConfigEntry<float> PosFxLen;


            public ConfigEntry<float> RotSpring;
            public ConfigEntry<float> RotDamping;
            public ConfigEntry<float> RotRate;

            public ConfigEntry<RotFx> RotFx;
            public ConfigEntry<float> RotFxStr;
            public ConfigEntry<float> RotFxLen;



            public ConfigEntry<float> SclSpring;
            public ConfigEntry<float> SclDamping;
            public ConfigEntry<float> SclRate;
            public ConfigEntry<float> SclDistort;
            public ConfigEntry<bool> SclPreserveVol;


            public ConfigEntry<float> TetherFactor;
            public ConfigEntry<float> TetherFreq;
            public ConfigEntry<float> TetherDamp;
            public ConfigEntry<int> TetherMaxDeg;


            public ConfigEntry<int> RotOffsetRollDeg;
            public ConfigEntry<float> RotOffsetRollFaceUpFactor;

            public ConfigEntry<float> PosOffsetPitchFaceDown;
            public ConfigEntry<float> PosOffsetPitchUpsideDown;
            public ConfigEntry<Vector3> PosOffsetRoll;

            public ConfigEntry<Vector3> SclOffsetFaceUp;
            public ConfigEntry<float> SclOffsetFaceUpPerpAxesFactor;
            public ConfigEntry<Vector3> SclOffsetFaceDown;
            public ConfigEntry<float> SclOffsetFaceDownPerpAxesFactor;

            internal Effect allowedEffects;

        }

        #endregion
    }
}
