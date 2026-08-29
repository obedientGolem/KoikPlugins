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
        private static bool IsInit => _hSceneProc != null;

        private static HSceneProc _hSceneProc;
        private static Shader _shader;
        internal static void OnChangeAnimator(HSceneProc hSceneProc)
        {
            // Already initiated for this HScene.
            if (_hSceneProc != null) return;

            if (_shader == null)
            {
                _shader = MaterialEditorPlugin.LoadedShaders
                    .Where(kv => kv.Key.Equals("Az/StandardItemCutout"))
                    .FirstOrDefault().Value.Shader;

                if (_shader == null) return;
            }

            _hSceneProc = hSceneProc;
        }

        internal static void OnSetItem(HandCtrl handCtrl, int area)
        {
            if (!IsInit) return;

            var item = handCtrl.useAreaItems[area];
            var mat = item.renderBody.sharedMaterial;
            var name = item.obj.name;
            
            if (mat.shader == _shader) return;
            
            mat.shader = _shader;
            mat.SetFloat("_NormalMapScale", 2f);
            mat.SetFloat("_ShadowTransitionPower", 1f);

            if (name.Equals("p_tang") || name.Equals("p_item_vibe"))
            {
                mat.SetFloat("_Glossiness", 0.9f);
            }
            else if (name.StartsWith("p_item_denma", StringComparison.Ordinal))
            {
                mat.SetFloat("_Glossiness", 0.7f);
            }
        }
    }
}
