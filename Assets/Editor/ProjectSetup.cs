using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NukeCity.Editor
{
    /// <summary>
    /// Project settings the game depends on, applied from code so they can be
    /// read in one place and re-applied: physics layers, the 120 Hz physics
    /// step, the window, and the render pipeline's shadows.
    /// </summary>
    public static class ProjectSetup
    {
        [MenuItem("Nuke City/Apply Project Settings")]
        public static void Apply()
        {
            SetLayer(Layers.World, "World");
            SetLayer(Layers.Vehicles, "Vehicles");
            SetLayer(Layers.Props, "Props");

            // The car's physics runs at 120 Hz, as it did in Godot. Up to 12
            // steps a frame (a 10 fps hitch) before the game slows down rather
            // than spiralling.
            Time.fixedDeltaTime = 1f / 120f;
            Time.maximumDeltaTime = 0.1f;
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            // The Time and Physics calls change the settings in memory without
            // marking them changed, so SaveAssets never wrote them (an Editor
            // restart went back to 50 Hz): mark them, and it does.
            EditorUtility.SetDirty(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset")[0]);
            EditorUtility.SetDirty(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset")[0]);

            PlayerSettings.productName = "Welcome to Nuke City";
            PlayerSettings.fullScreenMode = FullScreenMode.ExclusiveFullScreen;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.allowFullscreenSwitch = false;   // ScreenMode handles Alt+Enter
            PlayerSettings.runInBackground = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;

            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets/Settings" }))
            {
                var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (rp == null || !rp.name.StartsWith("PC"))
                    continue;
                // A racing game needs shadows well down the road.
                rp.shadowDistance = 300f;
                rp.shadowCascadeCount = 4;
                rp.cascade4Split = new Vector3(0.04f, 0.12f, 0.35f);
                rp.mainLightShadowmapResolution = 4096;
                rp.supportsHDR = true;
                EditorUtility.SetDirty(rp);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[ProjectSetup] Applied.");
        }

        static void SetLayer(int index, string name)
        {
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            SerializedProperty layers = tagManager.FindProperty("layers");
            layers.GetArrayElementAtIndex(index).stringValue = name;
            tagManager.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
