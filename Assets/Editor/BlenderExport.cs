using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Export;
using NukeCity.Race;
using NukeCity.Tracks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NukeCity.Editor
{
    /// <summary>
    /// Writes a circuit's generated city to glTF (.glb) files for Blender:
    /// built exactly as the game builds it, then split by kind so each file
    /// can be opened on its own. Into Exports/&lt;circuit&gt;/ at the project root
    /// (ignored by git). Collision meshes are left out; vertex colours and
    /// texture coordinates are kept.
    ///
    /// These are a snapshot: the game still builds the city from the track
    /// data every time, so changes made in Blender don't come back by
    /// themselves.
    /// </summary>
    public static class BlenderExport
    {
        public const string OutputRoot = "Exports";

        /// <summary>Which file each of the track's objects goes in, by the start of its name.</summary>
        static readonly (string file, string[] prefixes)[] Groups =
        {
            ("circuit", new[] { "Road", "Barriers", "StartGantry", "Label" }),
            ("side_roads", new[] { "SideRoad_", "SideDeck_" }),
            ("bridges", new[] { "Supports", "Flyovers_" }),
            ("rail", new[] { "Rail_" }),
            ("buildings", new[] { "Buildings_" }),
            ("ground", new[] { "Ground", "Sea" }),
            ("trees", new[] { "Trees" }),
            ("barricades", new[] { "Barricade_", "RoadClosed", "ArrowBoards" }),
        };

        static readonly HashSet<string> CollisionOnly = new HashSet<string> { "RoadBody", "BarrierBody", "SideRoadBody", "GroundBody" };

        [MenuItem("Nuke City/Export Circuit for Blender/Lagos Island Grand Prix")]
        static void ExportGrandPrix() => FromMenu("LagosIsland");

        [MenuItem("Nuke City/Export Circuit for Blender/Obalende Loop")]
        static void ExportObalende() => FromMenu("ObalendeLoop");

        [MenuItem("Nuke City/Export Circuit for Blender/Marina Run")]
        static void ExportMarina() => FromMenu("MarinaRun");

        [MenuItem("Nuke City/Export Circuit for Blender/Island Loop")]
        static void ExportIsland() => FromMenu("IslandLoop");

        static async void FromMenu(string circuitId)
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                Debug.Log(await Export(circuitId));
        }

        /// <summary>
        /// Builds the circuit in the race scene, exports it, then puts back the
        /// scene that was open. Refuses while an open scene has unsaved changes.
        /// </summary>
        public static async Task<string> Export(string circuitId)
        {
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var open = EditorSceneManager.GetSceneAt(i);
                if (open.isDirty)
                    return $"[BlenderExport] '{(open.path.Length > 0 ? open.path : open.name)}' has unsaved changes: save or discard them first";
            }
            string previous = EditorSceneManager.GetActiveScene().path;
            EditorSceneManager.OpenScene(SceneBuilder.LagosScene, OpenSceneMode.Single);
            var circuit = Object.FindAnyObjectByType<Circuit>();
            Track track = circuit.track;
            CircuitCatalog.Entry entry = circuit.catalog != null ? circuit.catalog.Find(circuitId) : null;
            if (entry == null)
                return $"[BlenderExport] no circuit '{circuitId}' in the catalog";
            track.Use(entry);
            track.buildScenery = true;
            track.Build();

            string dir = Path.Combine(OutputRoot, circuitId);
            Directory.CreateDirectory(dir);
            var lines = new List<string> { $"[BlenderExport] {entry.displayName} -> {Path.GetFullPath(dir)}" };
            var children = new List<GameObject>();
            foreach (Transform t in track.transform)
                children.Add(t.gameObject);
            var used = new HashSet<GameObject>();
            try
            {
                foreach (var (file, prefixes) in Groups)
                {
                    GameObject[] objects = children
                        .Where(c => !CollisionOnly.Contains(c.name) && !used.Contains(c) && prefixes.Any(p => c.name.StartsWith(p)))
                        .ToArray();
                    if (objects.Length == 0)
                        continue;
                    foreach (GameObject o in objects)
                        used.Add(o);
                    string path = Path.Combine(dir, file + ".glb");
                    bool ok = await Save(objects, file, path);
                    long kb = File.Exists(path) ? new FileInfo(path).Length / 1024 : 0;
                    lines.Add($"  {file}.glb: {objects.Length} objects, {Triangles(objects):N0} triangles, {kb:N0} KB{(ok ? "" : "  (FAILED)")}");
                }
                var leftover = children.Where(c => !used.Contains(c) && !CollisionOnly.Contains(c.name)).Select(c => c.name).ToList();
                if (leftover.Count > 0)
                    lines.Add("  not exported: " + string.Join(", ", leftover.Take(20)));
            }
            finally
            {
                // throw away the built city (the race scene's file is untouched) and go back
                EditorSceneManager.OpenScene(previous.Length > 0 ? previous : SceneBuilder.LagosScene, OpenSceneMode.Single);
            }
            return string.Join("\n", lines);
        }

        static async Task<bool> Save(GameObject[] objects, string name, string path)
        {
            var settings = new ExportSettings
            {
                Format = GltfFormat.Binary,
                FileConflictResolution = FileConflictResolution.Overwrite,
                PreservedVertexAttributes = VertexAttributeUsage.Color | VertexAttributeUsage.TexCoord0 | VertexAttributeUsage.TexCoord1,
            };
            var export = new GameObjectExport(settings, new GameObjectExportSettings { OnlyActiveInHierarchy = true });
            if (!export.AddScene(objects, name))
                return false;
            // synchronous: in Edit Mode, from a menu, an awaited save may never resume
            return await export.SaveToFileAndDispose(path, forceSync: true);
        }

        static long Triangles(GameObject[] objects)
        {
            long n = 0;
            foreach (GameObject o in objects)
                foreach (MeshFilter f in o.GetComponentsInChildren<MeshFilter>())
                    if (f.sharedMesh != null)
                        n += f.sharedMesh.triangles.Length / 3;
            return n;
        }
    }
}
