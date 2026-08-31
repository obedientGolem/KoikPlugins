using KK_Plugins.MaterialEditor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace KK_Things
{
    internal static class DevFiddleHSceneShaderHelper
    {
        private static Shader _shader;
        private const string ShaderName = "Az/StandardItemCutout";
        private const string AtributeGloss = "_Glossiness";
        internal static void OnSetItem(HandCtrl handCtrl, int area)
        {
            var shader = _shader;

            if (shader == null)
            {
                shader = MaterialEditorPlugin.LoadedShaders
                    .Where(kv => kv.Key.Equals(ShaderName))
                    .FirstOrDefault().Value.Shader;

                if (shader == null)
                {
                    DevFiddlePlugin.Logger.LogWarning($"Couldn't find Shader[{ShaderName}]");
                    return;
                }

                _shader = shader;
            }

            var item = handCtrl.useAreaItems[area];
            var mat = item.renderBody.sharedMaterial;
            var name = item.obj.name;
            
            if (mat.shader == shader) return;
            
            mat.shader = shader;
            mat.SetFloat("_NormalMapScale", 2f);
            mat.SetFloat("_ShadowTransitionPower", 1f);

            if (name.Equals("p_tang") || name.Equals("p_item_vibe"))
            {
                mat.SetFloat(AtributeGloss, 0.9f);
            }
            else if (name.StartsWith("p_item_denma", StringComparison.Ordinal))
            {
                mat.SetFloat(AtributeGloss, 0.7f);
            }
        }
    }
}
