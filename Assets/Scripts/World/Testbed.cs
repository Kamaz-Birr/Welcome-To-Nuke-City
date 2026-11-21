using System;
using System.Collections;
using System.Collections.Generic;
using NukeCity.CameraRig;
using NukeCity.Input;
using NukeCity.UI;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.World
{
    /// <summary>
    /// The tuning ground: a painted straight with distance boards every 100 m,
    /// a cone slalom and a jump off to the right, a skidpad to the left, and a
    /// ring of city blocks on the horizon so there is something to judge speed
    /// against. The car starts at the origin facing +Z, up the straight.
    ///
    /// Command-line options for a built player:
    ///   --demo             the car drives itself
    ///   --showcase         fixed camera looking at the parked car
    ///   --shot=file.png    save a screenshot and quit
    ///   --shot-frame=n     frame to capture (default 240)
    /// </summary>
    public class Testbed : MonoBehaviour
    {
        static readonly Color ConeOrange = Hex("ff6a13");
        static readonly Color[] CityColours =
        {
            Hex("c9b79c"), Hex("a8b5a2"), Hex("d9a5a0"), Hex("9fb4c7"), Hex("e0c36e"), Hex("8f8a99"), Hex("b9a48a"),
        };
        static readonly Color[] Neon = { Hex("ff2bd6"), Hex("20f0ff"), Hex("8cff2e") };

        public Vehicle car;
        public ChaseCamera chaseCamera;
        public Gauges gauges;
        public PadRumble rumble;
        public Material groundMaterial;

        readonly Dictionary<string, string> _args = new Dictionary<string, string>();
        Transform _props;
        Font _font;

        void Awake()
        {
            ParseArgs();
            _props = new GameObject("Props").transform;
            _props.SetParent(transform, false);
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildGround();
            BuildSign();
            BuildDistanceBoards();
            BuildSlalom();
            BuildJump();
            BuildCity();
        }

        void Start()
        {
            chaseCamera.Target = car;
            gauges.vehicle = car;
            rumble.vehicle = car;
            if (_args.ContainsKey("demo") || _args.ContainsKey("showcase"))
                car.playerControlled = false;
            if (_args.ContainsKey("showcase"))
            {
                chaseCamera.Target = null;
                chaseCamera.transform.position = new Vector3(4.6f, 1.5f, 5.4f);
                chaseCamera.transform.LookAt(new Vector3(0f, 0.7f, 0f));
            }
            if (_args.TryGetValue("shot", out string shot))
                StartCoroutine(Screenshot(shot, int.Parse(_args.GetValueOrDefault("shot-frame", "240"))));
        }

        void FixedUpdate()
        {
            if (_args.ContainsKey("demo"))
            {
                car.throttleInput = 0.8f;
                car.steerInput = 0f;
            }
        }

        IEnumerator Screenshot(string path, int frame)
        {
            for (int i = 0; i < frame; i++)
                yield return null;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("screenshot: " + path);
            yield return null;
            yield return null;
            Application.Quit();
        }

        void ParseArgs()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (!arg.StartsWith("--"))
                    continue;
                string s = arg.Substring(2);
                int eq = s.IndexOf('=');
                if (eq >= 0)
                    _args[s.Substring(0, eq)] = s.Substring(eq + 1);
                else
                    _args[s] = "";
            }
        }

        // ------------------------------------------------------------------
        // Props

        void BuildGround()
        {
            var ground = new GameObject("Ground") { layer = Layers.World };
            ground.transform.SetParent(_props, false);
            var mesh = new Mesh { name = "Ground" };
            const float half = 2000f;
            mesh.vertices = new[]
            {
                new Vector3(-half, 0f, -half), new Vector3(-half, 0f, half), new Vector3(half, 0f, half), new Vector3(half, 0f, -half),
            };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            ground.AddComponent<MeshFilter>().sharedMesh = mesh;
            ground.AddComponent<MeshRenderer>().sharedMaterial = groundMaterial;
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2f * half, 1f, 2f * half);
            box.center = new Vector3(0f, -0.5f, 0f);
        }

        void BuildSign()
        {
            const float z = 45f;
            foreach (float x in new[] { -15.5f, 15.5f })
                Block(new Vector3(0.8f, 10f, 0.8f), new Vector3(x, 5f, z), Hex("3a3640"));
            Block(new Vector3(34f, 4.6f, 0.5f), new Vector3(0f, 9f, z), Hex("2a2630"), false);
            Text("WELCOME TO NUKE CITY", new Vector3(0f, 9.15f, z - 0.3f), 2.28f, Hex("ffc300"));
            Text("LAGOS  ·  DRIVE LIKE YOU GLOW", new Vector3(0f, 7.45f, z - 0.3f), 0.77f, Hex("8cff2e"));
        }

        void BuildDistanceBoards()
        {
            for (int i = 1; i <= 10; i++)
            {
                float z = 8f + i * 100f;
                Block(new Vector3(0.3f, 2f, 0.3f), new Vector3(-13f, 1f, z), Hex("3a3640"));
                Block(new Vector3(3.2f, 1.6f, 0.2f), new Vector3(-13f, 2.6f, z), Hex("f4f1e8"), false);
                Text((i * 100).ToString(), new Vector3(-13f, 2.6f, z - 0.12f), 1.15f, Hex("120e16"));
            }
        }

        void BuildSlalom()
        {
            Mesh cone = Cone(0.03f, 0.2f, 0.7f, 12);
            Material mat = Look.Material(ConeOrange);
            for (int i = 0; i < 16; i++)
            {
                var go = new GameObject($"Cone {i + 1}") { layer = Layers.Props };
                go.transform.SetParent(_props, false);
                go.transform.position = new Vector3(32f, 0.36f, 40f + i * 20f);
                go.AddComponent<MeshFilter>().sharedMesh = cone;
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                var shape = go.AddComponent<CapsuleCollider>();
                shape.radius = 0.16f;
                shape.height = 0.7f;
                var body = go.AddComponent<Rigidbody>();
                body.mass = 3f;
            }
        }

        void BuildJump()
        {
            // A wedge 8 m wide that rises 1.6 m over 10 m, its steep face away
            // from the spawn.
            var go = new GameObject("Jump") { layer = Layers.World };
            go.transform.SetParent(_props, false);
            go.transform.position = new Vector3(32f, 0f, 420f);
            const float w = 4f, l = 5f, h = 1.6f;
            Vector3[] v =
            {
                new(-w, 0, -l), new(w, 0, -l), new(w, h, l), new(-w, h, l), // slope
                new(-w, 0, l), new(w, 0, l),                                 // back foot
            };
            var mesh = new Mesh { name = "Jump" };
            var verts = new List<Vector3>();
            var tris = new List<int>();
            void Face(params int[] idx)
            {
                int start = verts.Count;
                foreach (int i in idx)
                    verts.Add(v[i]);
                for (int i = 1; i < idx.Length - 1; i++)
                    tris.AddRange(new[] { start, start + i, start + i + 1 });
            }
            Face(0, 3, 2, 1);   // slope
            Face(5, 2, 3, 4);   // back
            Face(0, 4, 3);      // left side
            Face(1, 2, 5);      // right side
            Face(0, 1, 5, 4);   // underside
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Look.Material(Hex("e0c36e"));
            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            collider.convex = true;
        }

        void BuildCity()
        {
            var rng = new System.Random(234);
            float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            int placed = 0;
            int attempts = 0;
            while (placed < 150 && attempts < 2000)
            {
                attempts++;
                float angle = Range(0f, 2f * Mathf.PI);
                float dist = Range(280f, 750f);
                var pos = new Vector3(Mathf.Sin(angle) * dist, 0f, Mathf.Cos(angle) * dist);
                var size = new Vector3(Range(16f, 45f), Range(12f, 90f), Range(16f, 45f));
                // Keep the straight clear.
                if (Mathf.Abs(pos.x) < 30f + size.x && pos.z > -60f)
                    continue;
                pos.y = size.y * 0.5f;
                Block(size, pos, CityColours[rng.Next(CityColours.Length)]);
                if (rng.NextDouble() < 0.25)
                {
                    var band = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    band.name = "Neon";
                    Destroy(band.GetComponent<Collider>());
                    band.transform.SetParent(_props, false);
                    band.transform.position = pos + new Vector3(0f, size.y * 0.5f - 2.5f, 0f);
                    band.transform.localScale = new Vector3(size.x + 0.4f, 1.2f, size.z + 0.4f);
                    band.GetComponent<MeshRenderer>().sharedMaterial = Look.Emissive(Neon[rng.Next(Neon.Length)], 3f);
                }
                placed++;
            }
        }

        GameObject Block(Vector3 size, Vector3 pos, Color colour, bool solid = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = solid ? "Block" : "Panel";
            go.layer = Layers.World;
            go.transform.SetParent(_props, false);
            go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = Look.Material(colour);
            if (!solid)
                Destroy(go.GetComponent<Collider>());
            return go;
        }

        void Text(string text, Vector3 pos, float height, Color colour)
        {
            var go = new GameObject("Text: " + text);
            go.transform.SetParent(_props, false);
            go.transform.position = pos;
            var mesh = go.AddComponent<TextMesh>();
            mesh.text = text;
            mesh.font = _font;
            mesh.fontSize = 96;
            mesh.characterSize = height / 9.6f;   // about the height of a capital letter
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = colour;
            go.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
        }

        static Mesh Cone(float top, float bottom, float height, int segments)
        {
            var mesh = new Mesh { name = "Cone" };
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float h = height * 0.5f;
            for (int i = 0; i <= segments; i++)
            {
                float a = 2f * Mathf.PI * i / segments;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                verts.Add(d * bottom + Vector3.down * h);
                verts.Add(d * top + Vector3.up * h);
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                tris.AddRange(new[] { b, b + 3, b + 1, b, b + 2, b + 3 });
            }
            int centre = verts.Count;
            verts.Add(Vector3.down * h);
            for (int i = 0; i < segments; i++)
                tris.AddRange(new[] { centre, i * 2 + 2, i * 2 });
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out Color c);
            return c;
        }
    }
}
