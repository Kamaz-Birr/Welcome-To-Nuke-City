using System.Collections.Generic;
using NukeCity.World;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace NukeCity.Tracks
{
    // The geometry: road, barriers, decks, barricades, boards and the city.
    public partial class Track
    {
        const float DeckThick = 1.3f;
        /// <summary>Barriers are slippery, so a car that touches one slides along it rather than gripping it.</summary>
        const float WallFriction = 0.08f;
        /// <summary>A plastic water-filled road barrier: length across the road, height, depth.</summary>
        static readonly Vector3 PieceSize = new Vector3(1.55f, 0.85f, 0.5f);
        const float PieceMass = 40f;
        static readonly Vector2 BoardSize = new Vector2(1.7f, 0.9f);
        const float Tile = 400f;
        const float FloorCell = 250f;      // the ground's collision is a grid of squares this big (PhysX wants triangles under 500 m)...
        const float FloorMargin = 5000f;   // ...reaching this far out past the edge of the map
        const float PillarSize = 1.3f;     // a pillar's width, unless the track data gives one

        /// <summary>Plaster, paint and concrete as Lagos wears them; 10..13 are towers.</summary>
        static readonly Color[] BuildingColours =
        {
            Hex("dcd6c8"), Hex("cdbf9f"), Hex("b07f68"), Hex("9fb0bd"), Hex("a9b89f"),
            Hex("cfb1a6"), Hex("e4e2dc"), Hex("a3a09a"), Hex("c49f5c"), Hex("aaa3ae"),
            Hex("6d8389"), Hex("8b939c"), Hex("4f5f6e"), Hex("c6c5c0"),
        };
        /// <summary>Rusty and galvanised corrugated iron, and concrete.</summary>
        static readonly Color[] RoofColours = { Hex("7c5038"), Hex("8a8d90"), Hex("9b978f"), Hex("5d4a3e"), Hex("a7a39b") };
        static readonly Color[] BandColours = { Hex("b3121f"), Hex("ececea") };
        static readonly Color SideBand = Hex("d8d3c6");       // whitewashed band on the other roads' barriers
        static readonly Color RailColour = Hex("625a52");
        static readonly Color Concrete = Hex("aeaba4");
        static readonly Color DeckColour = Hex("9e9a93");

        readonly Dictionary<float, Material> _surfaces = new Dictionary<float, Material>();
        Font _font;

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out Color c);
            return c;
        }

        static Color Darkened(Color c, float amount) => Color.Lerp(c, Color.black, amount);

        // ------------------------------------------------------------------
        // Helpers

        /// <summary>Vertex-coloured concrete or asphalt with grain (the Surface shader).</summary>
        Material Surface(float roughness = 0.85f)
        {
            if (_surfaces.TryGetValue(roughness, out Material m))
                return m;
            m = new Material(surfaceMaterial) { name = $"Surface {roughness}" };
            m.SetTexture("_Grain", Noise.Grain);
            m.SetTexture("_GrainNormal", Noise.GrainNormal);
            m.SetFloat("_Roughness", roughness);
            _surfaces[roughness] = m;
            return m;
        }

        Material Road(bool circuit)
        {
            var m = new Material(roadMaterial) { name = circuit ? "Circuit" : "Side Road" };
            m.SetTexture("_Grain", Noise.Grain);
            m.SetTexture("_GrainNormal", Noise.GrainNormal);
            m.SetFloat("_LapLength", Length);
            m.SetFloat("_Circuit", circuit ? 1f : 0f);
            return m;
        }

        GameObject AddMesh(Mesh mesh, string nodeName, Material material, bool shadows = true)
        {
            return AddMesh(mesh, nodeName, new[] { material }, shadows);
        }

        GameObject AddMesh(Mesh mesh, string nodeName, Material[] materials, bool shadows = true)
        {
            var go = new GameObject(nodeName) { layer = Layers.World };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = materials;
            mr.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        void AddCollision(Mesh mesh, string nodeName, float friction = -1f)
        {
            var go = new GameObject(nodeName) { layer = Layers.World, isStatic = true };
            go.transform.SetParent(transform, false);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            if (friction >= 0f)
            {
                mc.sharedMaterial = new PhysicsMaterial(nodeName)
                {
                    dynamicFriction = friction,
                    staticFriction = friction,
                    bounciness = 0.1f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Average,
                };
            }
        }

        static Vector2Int TileKey(float x, float z) => new Vector2Int(Mathf.FloorToInt(x / Tile), Mathf.FloorToInt(z / Tile));

        static MeshBuilder TileOf(Dictionary<Vector2Int, MeshBuilder> tiles, Vector3 at)
        {
            Vector2Int key = TileKey(at.x, at.z);
            if (!tiles.TryGetValue(key, out MeshBuilder md))
                tiles[key] = md = new MeshBuilder();
            return md;
        }

        void Label(string text, Vector3 position, Quaternion rotation, float em, Color colour)
        {
            if (_font == null)
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var go = new GameObject("Label: " + text);
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(position, rotation);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.font = _font;
            tm.fontSize = 96;
            tm.characterSize = em / 9.6f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = colour;
            go.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
        }

        // ------------------------------------------------------------------
        // The circuit

        void BuildRoad()
        {
            int n = points.Length;
            var md = new MeshBuilder();
            for (int k = 0; k <= n; k++)
            {
                int i = k % n;
                Vector3 p = points[i];
                Vector3 r = rights[i];
                float hw = widths[i] * 0.5f;
                // The surface runs on under the barriers, so a wheel next to the
                // wall always has road beneath it (on a viaduct there is nothing else).
                float reach = hw + WallGap + WallThick;
                Vector3 up = Vector3.Cross(tangents[i], r).normalized;
                if (up.y < 0f)
                    up = -up;
                float s = k == n ? Length : distances[i];
                var kerb = new Color(kerbs[i] < 0 ? 1f : 0f, kerbs[i] > 0 ? 1f : 0f, 0f, 1f);
                md.verts.Add(p - r * reach);
                md.verts.Add(p + r * reach);
                md.normals.Add(up);
                md.normals.Add(up);
                md.uvs.Add(new Vector2(-reach, s));
                md.uvs.Add(new Vector2(reach, s));
                md.uv2s.Add(new Vector2(hw, lanes[i]));
                md.uv2s.Add(new Vector2(hw, lanes[i]));
                md.colors.Add(kerb);
                md.colors.Add(kerb);
            }
            for (int k = 0; k < n; k++)
            {
                int a = 2 * k;   // a: left here, a + 1: right here, a + 2 / a + 3: the next sample's
                md.indices.AddRange(new[] { a, a + 2, a + 3, a, a + 3, a + 1 });
            }
            Mesh mesh = md.ToMesh("Road");
            AddMesh(mesh, "Road", Road(true), false);
            AddCollision(mesh, "RoadBody");
        }

        Color BandColour(int i) => BandColours[(i / 6) % BandColours.Length];

        /// <summary>
        /// Barriers along the circuit, open where another painted road leaves it
        /// (a breakable barricade closes each opening), and along the other
        /// roads, open where they meet each other or the circuit.
        /// </summary>
        void BuildWalls()
        {
            int n = points.Length;
            var md = new MeshBuilder();
            var col = new MeshBuilder();   // only the faces a car can touch
            foreach (float side in new[] { -1f, 1f })
            {
                int bit = side < 0f ? 1 : 2;
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    if ((walls[i] & bit) == 0 || (walls[j] & bit) == 0)
                        continue;
                    Vector3 outI = rights[i] * side;
                    Vector3 outJ = rights[j] * side;
                    Vector3 eI = points[i] + outI * (widths[i] * 0.5f + WallGap);
                    Vector3 eJ = points[j] + outJ * (widths[j] * 0.5f + WallGap);
                    Wall(md, col, eI, eJ, outI, outJ, BandColour(i));
                    if ((walls[(i - 1 + n) % n] & bit) == 0)
                        WallCap(md, eI, outI, -tangents[i]);
                    if ((walls[(j + 1) % n] & bit) == 0)
                        WallCap(md, eJ, outJ, tangents[j]);
                }
            }
            foreach (JToken r in _roads["roads"])
            {
                float[] p = r["p"].ToObject<float[]>();
                int[] flags = r["walls"].ToObject<int[]>();
                int nPts = p.Length / 5;
                Vector3[] pts = BranchPoints(r, p);
                Vector3[] across = BranchAcross(pts);
                foreach (float side in new[] { -1f, 1f })
                {
                    int bit = side < 0f ? 1 : 2;
                    int reachCol = side < 0f ? 3 : 4;
                    for (int k = 0; k < nPts - 1; k++)
                    {
                        if ((flags[k] & bit) == 0 || (flags[k + 1] & bit) == 0)
                            continue;
                        Vector3 outK = across[k] * side;
                        Vector3 outL = across[k + 1] * side;
                        Vector3 eK = pts[k] + outK * (p[k * 5 + reachCol] + WallGap);
                        Vector3 eL = pts[k + 1] + outL * (p[(k + 1) * 5 + reachCol] + WallGap);
                        Wall(md, col, eK, eL, outK, outL, SideBand);
                        Vector3 along = (pts[k + 1] - pts[k]).normalized;
                        if (k == 0 || (flags[k - 1] & bit) == 0)
                            WallCap(md, eK, outK, -along);
                        if (k + 2 >= nPts || (flags[k + 2] & bit) == 0)
                            WallCap(md, eL, outL, along);
                    }
                }
            }
            AddMesh(md.ToMesh("Barriers"), "Barriers", Surface());
            AddCollision(col.ToMesh("BarrierBody"), "BarrierBody", WallFriction);
        }

        /// <summary>One stretch of barrier from eA to eB (its face, on the road side), `out` pointing away from the road.</summary>
        static void Wall(MeshBuilder md, MeshBuilder col, Vector3 eA, Vector3 eB, Vector3 outA, Vector3 outB, Color band)
        {
            var down = new Vector3(0f, -0.25f, 0f);
            var bandTop = new Vector3(0f, WallHeight * 0.62f, 0f);
            var top = new Vector3(0f, WallHeight, 0f);
            Vector3 faceN = -(outA + outB).normalized;
            md.Quad(eA + down, eB + down, eB + bandTop, eA + bandTop, faceN, Concrete);
            md.Quad(eA + bandTop, eB + bandTop, eB + top, eA + top, faceN, band);
            Vector3 oA = eA + outA * WallThick;
            Vector3 oB = eB + outB * WallThick;
            md.Quad(eA + top, eB + top, oB + top, oA + top, Vector3.up, Concrete);
            md.Quad(oA + top, oB + top, oB + down, oA + down, -faceN, Concrete);
            var lip = new Vector3(0f, WallReachUp, 0f);
            col.Quad(eA + down, eB + down, eB + lip, eA + lip, faceN, Concrete);
            col.Quad(eA + lip, eB + lip, oB + lip, oA + lip, Vector3.up, Concrete);
        }

        /// <summary>The square end of a barrier where it stops at an opening.</summary>
        static void WallCap(MeshBuilder md, Vector3 e, Vector3 outward, Vector3 facing)
        {
            var down = new Vector3(0f, -0.25f, 0f);
            var top = new Vector3(0f, WallHeight, 0f);
            Vector3 o = e + outward * WallThick;
            md.Quad(e + down, o + down, o + top, e + top, new Vector3(facing.x, 0f, facing.z).normalized, Concrete);
        }

        /// <summary>
        /// The centre line of one of the other painted roads, from its [x, y, z,
        /// left, right] points, at the height its layer is drawn at.
        /// </summary>
        static Vector3[] BranchPoints(JToken r, float[] p)
        {
            int layer = r["layer"] != null ? (int)r["layer"] : 0;
            float lift = BranchLift - LayerStep * layer;
            int nPts = p.Length / 5;
            var pts = new Vector3[nPts];
            for (int k = 0; k < nPts; k++)
                pts[k] = FromData(p[k * 5], p[k * 5 + 1] + lift, p[k * 5 + 2]);
            return pts;
        }

        /// <summary>Horizontal unit vectors to the right of a centre line, at each point.</summary>
        static Vector3[] BranchAcross(Vector3[] pts)
        {
            int nPts = pts.Length;
            var output = new Vector3[nPts];
            for (int k = 0; k < nPts; k++)
            {
                Vector3 a = pts[Mathf.Max(k - 1, 0)];
                Vector3 b = pts[Mathf.Min(k + 1, nPts - 1)];
                output[k] = Vector3.Cross(Vector3.up, new Vector3(b.x - a.x, 0f, b.z - a.z).normalized).normalized;
            }
            return output;
        }

        /// <summary>
        /// The other painted roads: drivable asphalt with lane lines, running on
        /// under their barriers like the circuit, with deck edges where they're raised.
        /// </summary>
        void BuildBranches()
        {
            var tiles = new Dictionary<Vector2Int, MeshBuilder>();
            var supportTiles = new Dictionary<Vector2Int, MeshBuilder>();
            var col = new MeshBuilder();
            foreach (JToken r in _roads["roads"])
            {
                float[] p = r["p"].ToObject<float[]>();
                int nPts = p.Length / 5;
                if (nPts < 2)
                    continue;
                Vector3[] pts = BranchPoints(r, p);
                Vector3[] across = BranchAcross(pts);
                float roadLanes = (float)r["lanes"];
                MeshBuilder md = TileOf(tiles, pts[0]);
                MeshBuilder sup = TileOf(supportTiles, pts[0]);
                float run = 0f;
                for (int k = 0; k < nPts - 1; k++)
                {
                    Vector3 a = pts[k];
                    Vector3 b = pts[k + 1];
                    float hlA = p[k * 5 + 3], hrA = p[k * 5 + 4];
                    float hlB = p[(k + 1) * 5 + 3], hrB = p[(k + 1) * 5 + 4];
                    Vector3 la = a - across[k] * (hlA + WallGap + WallThick);
                    Vector3 ra = a + across[k] * (hrA + WallGap + WallThick);
                    Vector3 lb = b - across[k + 1] * (hlB + WallGap + WallThick);
                    Vector3 rb = b + across[k + 1] * (hrB + WallGap + WallThick);
                    float seg = Vector3.Distance(a, b);
                    float half = (hlA + hrA) * 0.5f;
                    float reach = half + WallGap + WallThick;
                    var none = new Color(0f, 0f, 0f, 1f);
                    md.Quad(la, lb, rb, ra, Vector3.up, none,
                        new Vector2(-reach, run), new Vector2(-reach, run + seg), new Vector2(reach, run + seg), new Vector2(reach, run),
                        new Vector2(half, roadLanes));
                    col.Quad(la, lb, rb, ra, Vector3.up, none);
                    run += seg;
                    if (Mathf.Min(a.y, b.y) > 1.2f)
                    {
                        var drop = new Vector3(0f, -1f, 0f);
                        sup.Quad(la, la + drop, lb + drop, lb, -across[k], DeckColour);
                        sup.Quad(ra, rb, rb + drop, ra + drop, across[k], DeckColour);
                        sup.Quad(la + drop, ra + drop, rb + drop, lb + drop, Vector3.down, Darkened(DeckColour, 0.25f));
                    }
                }
            }
            Material mat = Road(false);
            foreach (var pair in tiles)
                AddMesh(pair.Value.ToMesh("Side road"), $"SideRoad_{pair.Key.x}_{pair.Key.y}", mat, false);
            Material supMat = Surface();
            foreach (var pair in supportTiles)
                if (!pair.Value.IsEmpty)
                    AddMesh(pair.Value.ToMesh("Side deck"), $"SideDeck_{pair.Key.x}_{pair.Key.y}", supMat);
            AddCollision(col.ToMesh("SideRoadBody"), "SideRoadBody");
        }

        bool OnBridge(float s)
        {
            foreach (Vector2 span in _bridges)
                if (s >= span.x - 4f && s <= span.y + 4f)
                    return true;
            return false;
        }

        /// <summary>Decks, pillars and embankment walls under the raised parts of the circuit.</summary>
        void BuildSupports()
        {
            int n = points.Length;
            var md = new MeshBuilder();
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float hI = points[i].y - RoadLift;
                float hJ = points[j].y - RoadLift;
                if (Mathf.Max(hI, hJ) < 0.4f)
                    continue;
                bool bridge = OnBridge(distances[i]);
                float reachI = widths[i] * 0.5f + WallGap + WallThick;
                float reachJ = widths[j] * 0.5f + WallGap + WallThick;
                Vector3 lI = points[i] - rights[i] * reachI;
                Vector3 rI = points[i] + rights[i] * reachI;
                Vector3 lJ = points[j] - rights[j] * reachJ;
                Vector3 rJ = points[j] + rights[j] * reachJ;
                var dropI = new Vector3(0f, bridge ? -Mathf.Min(DeckThick, hI + 0.3f) : -(hI + 0.5f), 0f);
                var dropJ = new Vector3(0f, bridge ? -Mathf.Min(DeckThick, hJ + 0.3f) : -(hJ + 0.5f), 0f);
                var lift = new Vector3(0f, -0.25f, 0f);
                md.Quad(lI + lift, lJ + lift, lJ + dropJ, lI + dropI, -rights[i], DeckColour);
                md.Quad(rI + lift, rI + dropI, rJ + dropJ, rJ + lift, rights[i], DeckColour);
                if (!bridge)
                    continue;
                md.Quad(lI + dropI, lJ + dropJ, rJ + dropJ, rI + dropI, Vector3.down, Darkened(DeckColour, 0.25f));
                // the pillars come with the scenery (BuildRail): the track
                // builder keeps them off the roads that pass underneath
            }
            AddMesh(md.ToMesh("Supports"), "Supports", Surface());
        }

        /// <summary>The start/finish gantry, reading WELCOME TO NUKE CITY to the cars on the grid.</summary>
        void BuildStart()
        {
            var md = new MeshBuilder();
            Vector3 p = points[0];
            Vector3 r = rights[0];
            Vector3 t = new Vector3(tangents[0].x, 0f, tangents[0].z).normalized;
            float reach = widths[0] * 0.5f + WallGap + WallThick + 0.6f;
            Color dark = Hex("2a2630");
            foreach (float side in new[] { -1f, 1f })
                md.Box(p + r * reach * side + new Vector3(0f, -0.3f, 0f), new Vector3(0.8f, 9.2f, 0.8f), t, dark);
            Vector3 a = p - r * (reach + 0.4f);
            Vector3 b = p + r * (reach + 0.4f);
            var lo = new Vector3(0f, 6.2f, 0f);
            var hi = new Vector3(0f, 8.9f, 0f);
            Vector3 ht = t * 0.3f;
            md.Quad(a + lo - ht, b + lo - ht, b + hi - ht, a + hi - ht, -t, dark);
            md.Quad(a + lo + ht, b + lo + ht, b + hi + ht, a + hi + ht, t, dark);
            md.Quad(a + hi - ht, b + hi - ht, b + hi + ht, a + hi + ht, Vector3.up, dark);
            md.Quad(a + lo - ht, b + lo - ht, b + lo + ht, a + lo + ht, Vector3.down, dark);
            AddMesh(md.ToMesh("Start gantry"), "StartGantry", Surface());
            // A TextMesh reads from its -Z side; the cars on the grid look along +t.
            Quaternion facing = Quaternion.LookRotation(t, Vector3.up);
            Label("WELCOME TO NUKE CITY", p + new Vector3(0f, 7.85f, 0f) - t * 0.34f, facing, 1.8f, Hex("ffc300"));
            Label("LAGOS ISLAND  ·  DRIVE LIKE YOU GLOW", p + new Vector3(0f, 6.75f, 0f) - t * 0.34f, facing, 0.65f, Hex("8cff2e"));
        }

        // ------------------------------------------------------------------
        // Barricades and arrow boards

        /// <summary>
        /// Where another painted road leaves the circuit, a row of plastic water
        /// barriers a car can smash through. Where the paint stops, concrete
        /// blocks and a ROAD CLOSED board that nothing gets past.
        /// </summary>
        void BuildBarricades()
        {
            Material red = World.Look.Material(Hex("c8141c"), 0.45f);
            Material white = World.Look.Material(Hex("eeeeea"), 0.45f);
            var plastic = new PhysicsMaterial("Plastic barrier")
            {
                dynamicFriction = 0.5f,
                staticFriction = 0.5f,
                bounciness = 0.05f,
            };
            var fixedMd = new MeshBuilder();
            int k = 0;
            barricades.Clear();
            foreach (JToken b in _roads["barricades"])
            {
                float[] p = b["p"].ToObject<float[]>();
                int layer = b["layer"] != null ? (int)b["layer"] : 0;
                Vector3 at = FromData(p[0], p[1] + BranchLift - LayerStep * layer, p[2]);
                // the way the road runs, out of the circuit or towards the cut
                Vector3 along = HeadingFromData((float)b["yaw"]);
                Vector3 across = Vector3.Cross(Vector3.up, along).normalized;
                float w = (float)b["w"];
                bool breakable = (int)b["t"] == 1;
                var info = new Barricade { at = at, along = along, width = w, breakable = breakable };
                if (!breakable)
                {
                    info.root = FixedBarricade(fixedMd, at, along, w, k);
                }
                else
                {
                    var holder = new GameObject($"Barricade_{k}");
                    holder.transform.SetParent(transform, false);
                    int count = Mathf.Max(1, Mathf.CeilToInt(w / (PieceSize.x + 0.05f)));
                    float spacing = w / count;
                    for (int c = 0; c < count; c++)
                    {
                        var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        piece.name = $"Piece_{c}";
                        piece.layer = Layers.Props;
                        piece.transform.SetParent(holder.transform, false);
                        Vector3 centre = at + across * ((c + 0.5f) * spacing - w * 0.5f) + new Vector3(0f, PieceSize.y * 0.5f + 0.01f, 0f);
                        piece.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(along, Vector3.up));
                        piece.transform.localScale = PieceSize;
                        piece.GetComponent<MeshRenderer>().sharedMaterial = c % 2 == 0 ? red : white;
                        piece.GetComponent<BoxCollider>().sharedMaterial = plastic;
                        var body = piece.AddComponent<Rigidbody>();
                        body.mass = PieceMass;
                        body.Sleep();          // still until something hits it
                        info.pieces.Add(body);
                    }
                    info.root = holder;
                }
                barricades.Add(info);
                k++;
            }
            if (!fixedMd.IsEmpty)
                AddMesh(fixedMd.ToMesh("Road closed"), "RoadClosed", Surface());
        }

        GameObject FixedBarricade(MeshBuilder md, Vector3 at, Vector3 along, float w, int k)
        {
            md.Box(at + new Vector3(0f, -0.2f, 0f), new Vector3(w, 1.15f, 0.7f), along, Concrete);
            // a striped board on two posts above the blocks
            Vector3 across = Vector3.Cross(Vector3.up, along).normalized;
            int stripes = Mathf.Max(4, (int)(w / 0.8f));
            for (int c = 0; c < stripes; c++)
            {
                Vector3 a = at + across * (w * 0.45f * (2f * c / stripes - 1f));
                Vector3 b = at + across * (w * 0.45f * (2f * (c + 1) / stripes - 1f));
                var lo = new Vector3(0f, 1.05f, 0f);
                var hi = new Vector3(0f, 1.75f, 0f);
                Color colour = c % 2 == 0 ? Hex("c8141c") : Hex("eeeeea");
                Vector3 f = along * 0.2f;
                md.Quad(a + lo - f, b + lo - f, b + hi - f, a + hi - f, -along, colour);
                md.Quad(a + lo + f, b + lo + f, b + hi + f, a + hi + f, along, colour);
            }
            var body = new GameObject($"RoadClosed_{k}") { layer = Layers.World, isStatic = true };
            body.transform.SetParent(transform, false);
            body.transform.SetPositionAndRotation(at + new Vector3(0f, 0.75f, 0f), Quaternion.LookRotation(along, Vector3.up));
            body.AddComponent<BoxCollider>().size = new Vector3(w, 1.9f, 0.7f);
            // readable by the driver coming up to it, who looks along `along`
            Label("ROAD CLOSED", at + new Vector3(0f, 1.4f, 0f) - along * 0.25f, Quaternion.LookRotation(along, Vector3.up), 0.64f, Color.white);
            return body;
        }

        /// <summary>
        /// Chevron boards on the outside of the corners, facing the cars coming
        /// in. One standing in a barricaded opening is knocked flying with the barricade.
        /// </summary>
        void BuildArrows()
        {
            Mesh[] meshes = { BoardMesh(false), BoardMesh(true) };   // pointing right, left
            Material[] mats = { boardMaterial, Surface(0.5f) };
            var holder = new GameObject("ArrowBoards");
            holder.transform.SetParent(transform, false);
            int k = 0;
            foreach (JToken a in _data["arrows"] ?? new JArray())
            {
                float[] v = a.ToObject<float[]>();
                Vector3 at = FromData(v[0], v[1] + RoadLift, v[2]);
                // the panel's face looks along +Z, towards the cars coming in
                Quaternion facing = Quaternion.LookRotation(HeadingFromData(v[3]), Vector3.up);
                int which = (int)v[4] > 0 ? 0 : 1;
                var board = new GameObject($"ArrowBoard_{k}") { layer = (int)v[5] == 1 ? Layers.Props : Layers.World };
                board.transform.SetParent(holder.transform, false);
                board.transform.SetPositionAndRotation(at, facing);
                board.AddComponent<MeshFilter>().sharedMesh = meshes[which];
                board.AddComponent<MeshRenderer>().sharedMaterials = mats;
                if ((int)v[5] == 1)
                {
                    var box = board.AddComponent<BoxCollider>();
                    box.size = new Vector3(BoardSize.x, 1.7f, 0.12f);
                    box.center = new Vector3(0f, 0.85f, 0f);
                    var body = board.AddComponent<Rigidbody>();
                    body.mass = 18f;
                    body.Sleep();
                }
                k++;
            }
        }

        /// <summary>
        /// A chevron board on two posts. Its face looks along +Z, so a driver
        /// coming the other way sees it, with their right towards -X;
        /// `pointingLeft` maps the panel so the chevrons point to the driver's
        /// left instead of right.
        /// </summary>
        static Mesh BoardMesh(bool pointingLeft)
        {
            var panel = new MeshBuilder();
            float hw = BoardSize.x * 0.5f;
            float lo = 0.8f;
            float hi = lo + BoardSize.y;
            float uDriverLeft = pointingLeft ? 1f : 0f;   // at +X
            float uDriverRight = 1f - uDriverLeft;        // at -X
            panel.Quad(new Vector3(hw, lo, 0f), new Vector3(-hw, lo, 0f), new Vector3(-hw, hi, 0f), new Vector3(hw, hi, 0f),
                Vector3.forward, Color.white,
                new Vector2(uDriverLeft, 0f), new Vector2(uDriverRight, 0f), new Vector2(uDriverRight, 1f), new Vector2(uDriverLeft, 1f));
            var posts = new MeshBuilder();
            foreach (float x in new[] { -hw * 0.7f, hw * 0.7f })
                posts.Box(new Vector3(x, -0.3f, -0.06f), new Vector3(0.08f, hi + 0.25f, 0.08f), Vector3.forward, Hex("6c6e72"));
            return Submeshes(pointingLeft ? "Board (left)" : "Board (right)", panel, posts);
        }

        static Mesh Submeshes(string name, params MeshBuilder[] parts)
        {
            var all = new MeshBuilder();
            var ranges = new List<(int start, int count)>();
            foreach (MeshBuilder part in parts)
            {
                int offset = all.verts.Count;
                all.verts.AddRange(part.verts);
                all.normals.AddRange(part.normals);
                all.uvs.AddRange(part.uvs);
                all.uv2s.AddRange(part.uv2s);
                all.colors.AddRange(part.colors);
                ranges.Add((all.indices.Count, part.indices.Count));
                foreach (int i in part.indices)
                    all.indices.Add(i + offset);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(all.verts);
            mesh.SetNormals(all.normals);
            mesh.SetUVs(0, all.uvs);
            mesh.SetUVs(1, all.uv2s);
            mesh.SetColors(all.colors);
            mesh.subMeshCount = ranges.Count;
            for (int s = 0; s < ranges.Count; s++)
                mesh.SetTriangles(all.indices.GetRange(ranges[s].start, ranges[s].count), s);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ------------------------------------------------------------------
        // The city

        (float minX, float maxX, float minZ, float maxZ) GroundExtent()
        {
            JToken g = _data["ground"];
            // Godot's z runs south, so its range turns round.
            return ((float)g["min_x"], (float)g["max_x"], -(float)g["max_z"], -(float)g["min_z"]);
        }

        void BuildGround()
        {
            var (minX, maxX, minZ, maxZ) = GroundExtent();
            var ground = new Material(groundMaterial) { name = "Ground" };
            ground.SetTexture("_GroundMap", groundMap);
            ground.SetTexture("_Grain", Noise.Grain);
            ground.SetTexture("_GrainNormal", Noise.GrainNormal);
            ground.SetTexture("_Ripples", Noise.Ripples);
            ground.SetFloat("_AllWater", 0f);
            var md = new MeshBuilder();
            md.Quad(new Vector3(minX, 0f, minZ), new Vector3(maxX, 0f, minZ), new Vector3(maxX, 0f, maxZ), new Vector3(minX, 0f, maxZ),
                Vector3.up, Color.white, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f));
            AddMesh(md.ToMesh("Ground"), "Ground", ground, false);

            // open water out to the horizon past the edge of the map
            var sea = new Material(ground) { name = "Sea" };
            sea.SetFloat("_AllWater", 1f);
            var centre = new Vector3((minX + maxX) * 0.5f, -0.05f, (minZ + maxZ) * 0.5f);
            const float half = 20000f;
            var smd = new MeshBuilder();
            smd.Quad(centre + new Vector3(-half, 0f, -half), centre + new Vector3(half, 0f, -half),
                centre + new Vector3(half, 0f, half), centre + new Vector3(-half, 0f, half), Vector3.up, Color.white);
            AddMesh(smd.ToMesh("Sea"), "Sea", sea, false);
        }

        /// <summary>
        /// The ground a car lands on off the track, land and lagoon alike: flat
        /// squares at height 0 reaching FloorMargin past the map, built with or
        /// without the scenery. Squares rather than one huge face keep the
        /// contact maths precise.
        /// </summary>
        void BuildFloor()
        {
            var (minX, maxX, minZ, maxZ) = GroundExtent();
            float x0 = Mathf.Floor((minX - FloorMargin) / FloorCell) * FloorCell;
            float z0 = Mathf.Floor((minZ - FloorMargin) / FloorCell) * FloorCell;
            int across = Mathf.CeilToInt((maxX + FloorMargin - x0) / FloorCell);
            int down = Mathf.CeilToInt((maxZ + FloorMargin - z0) / FloorCell);
            var md = new MeshBuilder();
            for (int a = 0; a < across; a++)
            {
                for (int b = 0; b < down; b++)
                {
                    float x = x0 + a * FloorCell;
                    float z = z0 + b * FloorCell;
                    md.Quad(new Vector3(x, 0f, z), new Vector3(x + FloorCell, 0f, z),
                        new Vector3(x + FloorCell, 0f, z + FloorCell), new Vector3(x, 0f, z + FloorCell), Vector3.up, Color.white);
                }
            }
            floorArea = new Rect(x0, z0, across * FloorCell, down * FloorCell);
            AddCollision(md.ToMesh("GroundBody"), "GroundBody");
        }

        /// <summary>
        /// A ribbon along a polyline of [x, y, z, left, right] points: position,
        /// then how far the road reaches each side of it. Raised stretches get a
        /// deck edge and underside; pillars come separately.
        /// </summary>
        static void Ribbon(MeshBuilder md, float[] p, Color colour, float lift, MeshBuilder supports)
        {
            int nPts = p.Length / 5;
            var pts = new Vector3[nPts];
            for (int k = 0; k < nPts; k++)
            {
                float y = p[k * 5 + 1];
                pts[k] = FromData(p[k * 5], (y > 0.05f ? y : 0f) + lift, p[k * 5 + 2]);
            }
            var left = new Vector3[nPts];
            var right = new Vector3[nPts];
            for (int k = 0; k < nPts; k++)
            {
                Vector3 a = pts[Mathf.Max(k - 1, 0)];
                Vector3 b = pts[Mathf.Min(k + 1, nPts - 1)];
                Vector3 across = Vector3.Cross(Vector3.up, new Vector3(b.x - a.x, 0f, b.z - a.z).normalized).normalized;
                left[k] = pts[k] - across * p[k * 5 + 3];
                right[k] = pts[k] + across * p[k * 5 + 4];
            }
            for (int k = 0; k < nPts - 1; k++)
            {
                Vector3 a = pts[k];
                Vector3 b = pts[k + 1];
                md.Quad(left[k], left[k + 1], right[k + 1], right[k], Vector3.up, colour);
                if (Mathf.Min(a.y, b.y) <= 1.2f)
                    continue;
                var drop = new Vector3(0f, -1f, 0f);
                Vector3 outL = (left[k] - a).normalized;
                Vector3 outR = (right[k] - a).normalized;
                supports.Quad(left[k], left[k] + drop, left[k + 1] + drop, left[k + 1], outL, DeckColour);
                supports.Quad(right[k], right[k + 1], right[k + 1] + drop, right[k] + drop, outR, DeckColour);
                supports.Quad(left[k] + drop, right[k] + drop, right[k + 1] + drop, left[k + 1] + drop, Vector3.down, Darkened(DeckColour, 0.25f));
            }
        }

        /// <summary>
        /// The rail line (the Blue Line along Marina) and the pillars under every
        /// raised road and track. Only painted roads exist, so there are no others.
        /// </summary>
        void BuildRail()
        {
            var tiles = new Dictionary<Vector2Int, MeshBuilder>();
            var supportTiles = new Dictionary<Vector2Int, MeshBuilder>();
            foreach (JToken r in _scenery["rail"])
            {
                float[] p = r["p"].ToObject<float[]>();
                Vector3 start = FromData(p[0], 0f, p[2]);
                Ribbon(TileOf(tiles, start), p, RailColour, 0.06f, TileOf(supportTiles, start));
            }
            // pillars, placed by the track builder clear of the roads below:
            // [x, z, top] under the other roads and the rail line, and
            // [x, z, top, size, heading] under the circuit's bridges
            foreach (JToken pl in _scenery["pillars"])
            {
                float[] v = pl.ToObject<float[]>();
                Vector3 at = FromData(v[0], -0.5f, v[1]);
                float size = v.Length > 3 ? v[3] : PillarSize;
                Vector3 facing = v.Length > 4 ? HeadingFromData(v[4]) : Vector3.forward;
                TileOf(supportTiles, at).Box(at, new Vector3(size, v[2] + 0.5f, size), facing, DeckColour);
            }
            Material railMat = Surface(0.95f);
            Material supMat = Surface();
            foreach (var pair in tiles)
                AddMesh(pair.Value.ToMesh("Rail"), $"Rail_{pair.Key.x}_{pair.Key.y}", railMat, false);
            foreach (var pair in supportTiles)
                if (!pair.Value.IsEmpty)
                    AddMesh(pair.Value.ToMesh("Flyovers"), $"Flyovers_{pair.Key.x}_{pair.Key.y}", supMat);
        }

        void BuildBuildings()
        {
            var tiles = new Dictionary<Vector2Int, MeshBuilder>();
            foreach (JToken b in _scenery["buildings"])
            {
                float[] p = b["p"].ToObject<float[]>();
                int corners = p.Length / 2;
                float h = (float)b["h"];
                int colourIndex = (int)b["c"];
                Color colour = BuildingColours[colourIndex];
                var poly = new List<Vector2>(corners);
                for (int k = 0; k < corners; k++)
                    poly.Add(new Vector2(p[k * 2], -p[k * 2 + 1]));
                MeshBuilder md = TileOf(tiles, new Vector3(poly[0].x, 0f, poly[0].y));
                int first = md.verts.Count;
                float area = 0f;
                for (int k = 0; k < corners; k++)
                {
                    Vector2 a = poly[k], c = poly[(k + 1) % corners];
                    area += a.x * c.y - c.x * a.y;
                }
                float turn = area > 0f ? 1f : -1f;
                float run = 0f;
                for (int k = 0; k < corners; k++)
                {
                    Vector2 a2 = poly[k], c2 = poly[(k + 1) % corners];
                    Vector2 e = c2 - a2;
                    float el = e.magnitude;
                    if (el < 0.05f)
                        continue;
                    // outward: right of the edge for an anticlockwise ring in (x, z north)
                    Vector3 nrm = new Vector3(e.y, 0f, -e.x).normalized * turn;
                    var a = new Vector3(a2.x, -0.4f, a2.y);
                    var c = new Vector3(c2.x, -0.4f, c2.y);
                    var top = new Vector3(0f, h + 0.4f, 0f);
                    md.Quad(a, c, c + top, a + top, nrm, colour,
                        new Vector2(run, -0.4f), new Vector2(run + el, -0.4f), new Vector2(run + el, h), new Vector2(run, h));
                    run += el;
                }
                List<int> tris = MeshBuilder.Triangulate(poly);
                int roofPick = (int)Mathf.Abs(p[0] * 7.31f + p[1] * 3.17f) % RoofColours.Length;
                Color roof = RoofColours[colourIndex >= 10 ? 2 : roofPick];
                roof.a = 0f;
                int baseIndex = md.verts.Count;
                for (int k = 0; k < corners; k++)
                {
                    md.verts.Add(new Vector3(poly[k].x, h, poly[k].y));
                    md.normals.Add(Vector3.up);
                    md.colors.Add(roof);
                    md.uvs.Add(Vector2.zero);
                    md.uv2s.Add(Vector2.zero);
                }
                for (int k = 0; k + 2 < tris.Count; k += 3)
                {
                    int i0 = baseIndex + tris[k], i1 = baseIndex + tris[k + 1], i2 = baseIndex + tris[k + 2];
                    Vector3 v0 = md.verts[i0];
                    if (Vector3.Cross(md.verts[i1] - v0, md.verts[i2] - v0).y > 0f)
                        md.indices.AddRange(new[] { i0, i1, i2 });
                    else
                        md.indices.AddRange(new[] { i0, i2, i1 });
                }
                // towers get curtain walls; the shader also needs the height for the parapet
                float tall = colourIndex >= 10 ? 1f : 0f;
                for (int k = first; k < md.uv2s.Count; k++)
                    md.uv2s[k] = new Vector2(tall, h);
            }
            var mat = new Material(buildingMaterial) { name = "Buildings" };
            mat.SetTexture("_Grain", Noise.Grain);
            foreach (var pair in tiles)
                AddMesh(pair.Value.ToMesh("Buildings"), $"Buildings_{pair.Key.x}_{pair.Key.y}", mat);
        }

        /// <summary>Trees, only where OSM maps them: single trees, and woodland and scrub.</summary>
        void BuildProps()
        {
            if (palm == null || shadeTree == null)
                return;
            var holder = new GameObject("Trees");
            holder.transform.SetParent(transform, false);
            int k = 0;
            foreach (JToken t in _scenery["trees"])
            {
                float[] v = t.ToObject<float[]>();
                GameObject prefab = k % 3 == 0 ? palm : shadeTree;
                GameObject tree = Instantiate(prefab, holder.transform);
                tree.transform.SetPositionAndRotation(FromData(v[0], 0f, v[1]), Quaternion.AngleAxis(-v[2] * Mathf.Rad2Deg, Vector3.up));
                tree.transform.localScale = Vector3.one * v[3];
                k++;
            }
        }
    }
}
