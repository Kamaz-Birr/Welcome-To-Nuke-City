using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NukeCity.World
{
    /// <summary>
    /// Collects quads and boxes into a Mesh: positions, normals, two UV sets
    /// and vertex colours, which is what the game's surface shaders read.
    /// </summary>
    public class MeshBuilder
    {
        public readonly List<Vector3> verts = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<Vector2> uv2s = new List<Vector2>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<int> indices = new List<int>();

        public bool IsEmpty => verts.Count == 0;

        /// <summary>A quad a b c d (in order round its edge) facing `normal`, whichever way round a b c winds.</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color,
            Vector2 uvA = default, Vector2 uvB = default, Vector2 uvC = default, Vector2 uvD = default, Vector2 uv2 = default)
        {
            int start = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            for (int k = 0; k < 4; k++)
            {
                normals.Add(normal);
                colors.Add(color);
                uv2s.Add(uv2);
            }
            uvs.Add(uvA); uvs.Add(uvB); uvs.Add(uvC); uvs.Add(uvD);
            // Unity's front faces wind clockwise seen from the front, which is
            // where Cross(b - a, c - a) points.
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) > 0f)
                indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            else
                indices.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
        }

        /// <summary>A box resting on `bottom` (no underside), its depth along the horizontal `forward`.</summary>
        public void Box(Vector3 bottom, Vector3 size, Vector3 forward, Color color)
        {
            forward.y = 0f;
            forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            Vector3 bx = Vector3.Cross(Vector3.up, forward) * (size.x * 0.5f);
            Vector3 bz = forward * (size.z * 0.5f);
            var up = new Vector3(0f, size.y, 0f);
            Vector3[] c = { bottom - bx - bz, bottom + bx - bz, bottom + bx + bz, bottom - bx + bz };
            for (int k = 0; k < 4; k++)
            {
                Vector3 p0 = c[k];
                Vector3 p1 = c[(k + 1) % 4];
                Vector3 n = ((p0 + p1) * 0.5f - bottom).normalized;
                Quad(p0, p1, p1 + up, p0 + up, n, color);
            }
            Quad(c[0] + up, c[1] + up, c[2] + up, c[3] + up, Vector3.up, color);
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            if (verts.Count > 65000)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uv2s);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0, true);
            return mesh;
        }

        /// <summary>
        /// Splits a simple polygon (x, z) into triangles by ear clipping, as
        /// index triples into it.
        /// </summary>
        public static List<int> Triangulate(IList<Vector2> poly)
        {
            var result = new List<int>();
            int n = poly.Count;
            if (n < 3)
                return result;
            var idx = new List<int>(n);
            float area = 0f;
            for (int i = 0; i < n; i++)
            {
                idx.Add(i);
                Vector2 a = poly[i], b = poly[(i + 1) % n];
                area += a.x * b.y - b.x * a.y;
            }
            bool ccw = area > 0f;
            int guard = 0;
            while (idx.Count > 3 && guard++ < 10000)
            {
                bool clipped = false;
                for (int k = 0; k < idx.Count; k++)
                {
                    int i0 = idx[(k + idx.Count - 1) % idx.Count];
                    int i1 = idx[k];
                    int i2 = idx[(k + 1) % idx.Count];
                    Vector2 a = poly[i0], b = poly[i1], c = poly[i2];
                    float cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (ccw ? cross <= 0f : cross >= 0f)
                        continue;   // reflex corner
                    bool inside = false;
                    foreach (int j in idx)
                    {
                        if (j == i0 || j == i1 || j == i2)
                            continue;
                        if (InTriangle(poly[j], a, b, c))
                        {
                            inside = true;
                            break;
                        }
                    }
                    if (inside)
                        continue;
                    result.Add(i0);
                    result.Add(i1);
                    result.Add(i2);
                    idx.RemoveAt(k);
                    clipped = true;
                    break;
                }
                if (!clipped)
                    break;   // degenerate: give up on the rest
            }
            if (idx.Count == 3)
            {
                result.Add(idx[0]);
                result.Add(idx[1]);
                result.Add(idx[2]);
            }
            return result;
        }

        static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0f || d2 < 0f || d3 < 0f;
            bool pos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos);
        }
    }
}
