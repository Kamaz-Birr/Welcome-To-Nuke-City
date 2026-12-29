using System.IO;
using NukeCity.CameraRig;
using NukeCity.Input;
using NukeCity.Tracks;
using NukeCity.UI;
using NukeCity.Vehicles;
using NukeCity.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace NukeCity.Editor
{
    /// <summary>
    /// Builds the game's scenes from code: the daylight look (sun, sky, fog,
    /// post-processing), the car, the chase camera and the HUD, plus whatever
    /// the scene is about. Re-run after changing any of it; the scene files are
    /// outputs, this is the source.
    /// </summary>
    public static class SceneBuilder
    {
        public const string TestbedScene = "Assets/Scenes/Testbed.unity";
        const string PanelSettingsPath = "Assets/UI/HudPanelSettings.asset";
        const string ThemePath = "Assets/UI/HudTheme.tss";
        const string HudPath = "Assets/UI/Hud/Hud.uxml";
        const string VolumePath = "Assets/Settings/DayVolume.asset";
        const string SkyPath = "Assets/Materials/DaySky.mat";
        const string TestbedGroundPath = "Assets/Materials/TestbedGround.mat";

        [MenuItem("Nuke City/Build Testbed Scene")]
        public static void BuildTestbed()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(CarBuilder.PrefabPath) == null)
                CarBuilder.Build();
            Directory.CreateDirectory("Assets/Scenes");
            Directory.CreateDirectory("Assets/Materials");
            // put back whatever was open afterwards, so Play still starts the game
            string previous = EditorSceneManager.GetActiveScene().path;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Light sun = Daylight();
            Vehicle car = PlaceCar(new Vector3(0f, 0.05f, 0f), Quaternion.identity);
            ChaseCamera camera = PlaceCamera(car);
            Gauges gauges = PlaceHud();
            PadRumble rumble = new GameObject("PadRumble").AddComponent<PadRumble>();
            rumble.vehicle = car;

            var testbed = new GameObject("Testbed").AddComponent<Testbed>();
            testbed.car = car;
            testbed.chaseCamera = camera;
            testbed.gauges = gauges;
            testbed.rumble = rumble;
            testbed.groundMaterial = MaterialAsset(TestbedGroundPath, "NukeCity/Testbed Ground");

            // Godot's sun: rotation (-42°, 28°, 0°), shining forward and to the left.
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(-0.349f, -0.669f, 0.656f));

            EditorSceneManager.SaveScene(scene, TestbedScene);
            BakeSkyLighting(scene);
            Debug.Log("[SceneBuilder] Saved " + TestbedScene);
            if (previous.Length > 0 && previous != TestbedScene && File.Exists(previous))
                EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        public const string LagosScene = "Assets/Scenes/LagosIsland.unity";
        const string LagosData = "Assets/Tracks/LagosIsland";

        [MenuItem("Nuke City/Build Lagos Island Scene")]
        public static void BuildLagosIsland()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(CarBuilder.PrefabPath) == null)
                CarBuilder.Build();
            Directory.CreateDirectory("Assets/Scenes");
            Directory.CreateDirectory("Assets/Materials/Track");

            // The ground map is 4096 px across and must not wrap at the edges.
            var importer = (TextureImporter)AssetImporter.GetAtPath(LagosData + "/ground.png");
            importer.maxTextureSize = 4096;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.SaveAndReimport();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Light sun = Daylight();
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(-0.349f, -0.669f, 0.656f));
            sun.shadowBias = 0.15f;
            sun.shadowNormalBias = 1.2f;

            var trackGo = new GameObject("Track");
            var track = trackGo.AddComponent<NukeCity.Tracks.Track>();
            track.trackData = AssetDatabase.LoadAssetAtPath<TextAsset>(LagosData + "/track.json");
            track.roadsData = AssetDatabase.LoadAssetAtPath<TextAsset>(LagosData + "/roads.json");
            track.sceneryData = AssetDatabase.LoadAssetAtPath<TextAsset>(LagosData + "/scenery.json");
            track.groundMap = AssetDatabase.LoadAssetAtPath<Texture2D>(LagosData + "/ground.png");
            track.roadMaterial = MaterialAsset("Assets/Materials/Track/Road.mat", "NukeCity/Road");
            track.surfaceMaterial = MaterialAsset("Assets/Materials/Track/Surface.mat", "NukeCity/Surface");
            track.buildingMaterial = MaterialAsset("Assets/Materials/Track/Building.mat", "NukeCity/Building");
            track.groundMaterial = MaterialAsset("Assets/Materials/Track/Ground.mat", "NukeCity/Ground");
            track.boardMaterial = MaterialAsset("Assets/Materials/Track/Board.mat", "NukeCity/Board");
            track.palm = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Props/palm.glb");
            track.shadeTree = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Props/shade_tree.glb");

            Vehicle car = PlaceCar(Vector3.up * 0.05f, Quaternion.identity);
            ChaseCamera camera = PlaceCamera(car);
            Gauges gauges = PlaceHud();
            var raceHud = gauges.gameObject.AddComponent<RaceHud>();
            var minimap = gauges.gameObject.AddComponent<Minimap>();
            PadRumble rumble = new GameObject("PadRumble").AddComponent<PadRumble>();
            var timer = new GameObject("LapTimer").AddComponent<NukeCity.Race.LapTimer>();

            var circuit = new GameObject("Circuit").AddComponent<NukeCity.Race.Circuit>();
            circuit.track = track;
            circuit.car = car;
            circuit.chaseCamera = camera;
            circuit.gauges = gauges;
            circuit.raceHud = raceHud;
            circuit.minimap = minimap;
            circuit.rumble = rumble;
            circuit.timer = timer;
            circuit.catalog = BuildCircuitCatalog();
            circuit.cars = AssetDatabase.LoadAssetAtPath<CarCatalog>(CarBuilder.CatalogPath);
            circuit.opponentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarBuilder.PrefabPath);

            // pause and results, over the HUD, driven by mouse, keys or pad (no EventSystem: see the note below BuildAll)
            var overlayGo = new GameObject("Race Menus");
            var overlay = overlayGo.AddComponent<UIDocument>();
            overlay.panelSettings = HudPanelSettings();
            overlay.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(OverlayPath);
            overlay.sortingOrder = 10;
            overlayGo.AddComponent<RaceMenus>().circuit = circuit;

            EditorSceneManager.SaveScene(scene, LagosScene);
            BakeSkyLighting(scene);
            AddToBuild(LagosScene);
            Debug.Log("[SceneBuilder] Saved " + LagosScene);
        }

        // ------------------------------------------------------------------
        // Circuits and the title screen

        public const string CatalogPath = "Assets/Tracks/Circuits.asset";
        public const string MenuScene = "Assets/Scenes/Menu.unity";
        const string OverlayPath = "Assets/UI/Menu/Overlay.uxml";
        const string MenuPath = "Assets/UI/Menu/MainMenu.uxml";

        /// <summary>How each circuit is presented: menu order, name, race length, a line about it.</summary>
        static readonly (string id, string name, int laps, string blurb)[] CircuitInfo =
        {
            ("ObalendeLoop", "Obalende Loop", 2,
                "Out of Simpson Street, up and round the Ring Road's loop ramp twelve metres above the junction, " +
                "and back down Igbosere and Moloney Streets. Short and tight: about two minutes a lap."),
            ("MarinaRun", "Marina Run", 1,
                "The lagoon side of Lagos Island: out along Old Marina Street, a hairpin at each end, " +
                "and back on King George V Road and the Ring Road."),
            ("IslandLoop", "Island Loop", 1,
                "Across the old island on Bamgboshe Street and Idumagbo Avenue, then the Ring Road " +
                "and its loop ramp, twelve metres up."),
            ("LagosIsland", "Lagos Island Grand Prix", 1,
                "The whole island in one lap: New Marina Road, the old town's market streets, " +
                "Tafawa Balewa Square and the Ring Road twelve metres over the lagoon shore."),
        };

        /// <summary>
        /// Lists every circuit folder under Assets/Tracks (each made by
        /// tools/osm/build_track.py) in the catalog the menu and the race scene read.
        /// </summary>
        [MenuItem("Nuke City/Build Circuit Catalog")]
        public static CircuitCatalog BuildCircuitCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<CircuitCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<CircuitCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            var entries = new System.Collections.Generic.List<CircuitCatalog.Entry>();
            var known = new System.Collections.Generic.HashSet<string>();
            foreach (var info in CircuitInfo)
            {
                known.Add(info.id);
                CircuitCatalog.Entry e = CatalogEntry(info.id, info.name, info.laps, info.blurb);
                if (e != null)
                    entries.Add(e);
            }
            foreach (string dir in Directory.GetDirectories("Assets/Tracks"))
            {
                string id = Path.GetFileName(dir);
                if (known.Contains(id))
                    continue;
                CircuitCatalog.Entry e = CatalogEntry(id, null, 2, "");
                if (e != null)
                    entries.Add(e);
            }
            catalog.circuits = entries.ToArray();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"[SceneBuilder] Circuit catalog: {string.Join(", ", entries.ConvertAll(e => e.displayName))}");
            return catalog;
        }

        static CircuitCatalog.Entry CatalogEntry(string id, string name, int laps, string blurb)
        {
            string dir = "Assets/Tracks/" + id;
            var track = AssetDatabase.LoadAssetAtPath<TextAsset>(dir + "/track.json");
            if (track == null)
                return null;
            var importer = (TextureImporter)AssetImporter.GetAtPath(dir + "/ground.png");
            if (importer != null && (importer.maxTextureSize != 4096 || importer.wrapMode != TextureWrapMode.Clamp))
            {
                importer.maxTextureSize = 4096;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.sRGBTexture = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.SaveAndReimport();
            }
            var data = Newtonsoft.Json.Linq.JObject.Parse(track.text);
            return new CircuitCatalog.Entry
            {
                id = id,
                displayName = name ?? (string)data["name"],
                blurb = blurb,
                raceLaps = laps,
                lengthKm = (float)data["length"] / 1000f,
                track = track,
                roads = AssetDatabase.LoadAssetAtPath<TextAsset>(dir + "/roads.json"),
                scenery = AssetDatabase.LoadAssetAtPath<TextAsset>(dir + "/scenery.json"),
                ground = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/ground.png"),
            };
        }

        /// <summary>The title screen: mode, circuit, options. First in the build.</summary>
        [MenuItem("Nuke City/Build Menu Scene")]
        public static void BuildMenu()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.047f, 0.043f, 0.07f);
            camGo.AddComponent<AudioListener>();
            var go = new GameObject("Main Menu");
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = HudPanelSettings();
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(MenuPath);
            var menu = go.AddComponent<MainMenu>();
            menu.catalog = BuildCircuitCatalog();
            menu.cars = AssetDatabase.LoadAssetAtPath<CarCatalog>(CarBuilder.CatalogPath);
            menu.raceScene = Path.GetFileNameWithoutExtension(LagosScene);
            EditorSceneManager.SaveScene(scene, MenuScene);
            AddToBuild(MenuScene, first: true);
            Debug.Log("[SceneBuilder] Saved " + MenuScene);
        }

        /// <summary>Everything the game is built from: the catalog, the race scene, the title screen.</summary>
        [MenuItem("Nuke City/Build All Scenes")]
        public static void BuildAll()
        {
            BuildCircuitCatalog();
            CarBuilder.Build();
            BuildLagosIsland();
            BuildMenu();
        }

        // No EventSystem in either scene, on purpose. With one, UI Toolkit takes
        // keys and pad only once the EventSystem has the menu's panel selected,
        // which takes a mouse click: from a pad the menus were dead. Without
        // one, UI Toolkit reads the Input System itself, through the UI map of
        // the project-wide actions (Assets/InputSystem_Actions.inputactions):
        // keep that asset.

        // ------------------------------------------------------------------
        // Shared pieces

        /// <summary>Sun, sky, fog and post-processing: the clean, realistic daylight look.</summary>
        public static Light Daylight()
        {
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.96f, 0.9f);
            sun.intensity = 1.45f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            var sunData = sunGo.AddComponent<UniversalAdditionalLightData>();
            sunData.softShadowQuality = SoftShadowQuality.High;

            Material sky = MaterialAsset(SkyPath, "Skybox/Procedural");
            sky.SetFloat("_SunDisk", 2f);            // high quality
            sky.SetFloat("_SunSize", 0.035f);
            sky.SetFloat("_SunSizeConvergence", 6f);
            sky.SetFloat("_AtmosphereThickness", 0.9f);
            sky.SetColor("_SkyTint", new Color(0.5f, 0.55f, 0.62f));
            sky.SetColor("_GroundColor", new Color(0.36f, 0.33f, 0.29f));
            sky.SetFloat("_Exposure", 1.25f);
            EditorUtility.SetDirty(sky);

            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.00035f;
            RenderSettings.fogColor = new Color(0.78f, 0.84f, 0.92f);

            var volumeGo = new GameObject("Global Volume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = DayProfile();
            return sun;
        }

        const string SkyLightingPath = "Assets/Settings/SkyLightingOnly.lighting";

        /// <summary>
        /// Works out the sky's ambient light and reflections for a saved scene and
        /// stores them with it (LightingData.asset in a folder beside the scene).
        /// Nothing else is baked: no lightmaps, no probes, so it takes seconds.
        /// Without it the cars reflect Unity's built-in default sky instead of
        /// the scene's own.
        /// </summary>
        public static void BakeSkyLighting(Scene scene)
        {
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(SkyLightingPath);
            if (settings == null)
            {
                settings = new LightingSettings { name = "SkyLightingOnly" };
                AssetDatabase.CreateAsset(settings, SkyLightingPath);
            }
            settings.bakedGI = false;
            settings.realtimeGI = false;
            EditorUtility.SetDirty(settings);
            SceneManager.SetActiveScene(scene);
            Lightmapping.lightingSettings = settings;
            RenderSettings.defaultReflectionResolution = 256;
            if (!Lightmapping.Bake())
                Debug.LogError("[SceneBuilder] Sky lighting didn't bake for " + scene.path);
            EditorSceneManager.SaveScene(scene);
        }

        static VolumeProfile DayProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumePath);
            if (profile != null)
                return profile;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, VolumePath);

            var tonemap = profile.Add<Tonemapping>(true);
            tonemap.mode.Override(TonemappingMode.ACES);
            var colour = profile.Add<ColorAdjustments>(true);
            colour.postExposure.Override(0.14f);   // Godot's exposure 1.1
            colour.contrast.Override(6f);
            colour.saturation.Override(15f);
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.4f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.6f);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.18f);
            foreach (var component in profile.components)
                AssetDatabase.AddObjectToAsset(component, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        public static Vehicle PlaceCar(Vector3 position, Quaternion rotation)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarBuilder.PrefabPath);
            var car = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            car.transform.SetPositionAndRotation(position, rotation);
            return car.GetComponent<Vehicle>();
        }

        public static ChaseCamera PlaceCamera(Vehicle car)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 4000f;
            cam.fieldOfView = 66f;
            go.AddComponent<AudioListener>();
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            var chase = go.AddComponent<ChaseCamera>();
            var so = new SerializedObject(chase);
            so.FindProperty("_target").objectReferenceValue = car;
            so.ApplyModifiedPropertiesWithoutUndo();
            go.transform.position = car.transform.position + new Vector3(0f, 1.8f, -5.8f);
            go.transform.LookAt(car.transform.position + Vector3.up * 0.9f);
            return chase;
        }

        public static Gauges PlaceHud()
        {
            var go = new GameObject("HUD");
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = HudPanelSettings();
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudPath);
            return go.AddComponent<Gauges>();
        }

        /// <summary>
        /// The HUD panel scales with the window's height from a 1280x720
        /// reference, the way the Godot HUD did, so it is the same size on
        /// screen at 720p and at 4K.
        /// </summary>
        static PanelSettings HudPanelSettings()
        {
            if (!File.Exists(ThemePath))
            {
                File.WriteAllText(ThemePath, "@import url(\"unity-theme://default\");\n");
                AssetDatabase.ImportAsset(ThemePath);
            }
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(settings, PanelSettingsPath);
            }
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 720);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return settings;
        }

        public static Material MaterialAsset(string path, string shaderName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null)
                return m;
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
                throw new System.InvalidOperationException("No shader " + shaderName);
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        public static void AddToBuild(string path, bool first = false)
        {
            var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == path);
            var entry = new EditorBuildSettingsScene(path, true);
            if (first)
                scenes.Insert(0, entry);
            else
                scenes.Add(entry);
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
