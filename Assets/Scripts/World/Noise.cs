using UnityEngine;

namespace NukeCity.World
{
    /// <summary>
    /// The shared noise textures that give generated surfaces their grain:
    /// tileable value noise (aggregate in asphalt, texture in concrete), the
    /// same as a normal map for a little relief, and broad soft swells for
    /// water. Made once, in code, so there are no texture files to keep in step.
    /// </summary>
    public static class Noise
    {
        const int Size = 512;

        static Texture2D _grain;
        static Texture2D _grainNormal;
        static Texture2D _ripples;

        public static Texture2D Grain => _grain != null ? _grain : _grain = Make("Grain", 18, 4, 11, false, 0f);
        public static Texture2D GrainNormal => _grainNormal != null ? _grainNormal : _grainNormal = Make("Grain Normal", 18, 4, 11, true, 6f);
        public static Texture2D Ripples => _ripples != null ? _ripples : _ripples = Make("Ripples", 6, 3, 23, true, 10f);

        /// <param name="cells">lattice cells across the texture at the first octave (it tiles because it's a whole number)</param>
        static Texture2D Make(string name, int cells, int octaves, int seed, bool normalMap, float bump)
        {
            var heights = new float[Size * Size];
            float lo = float.MaxValue, hi = float.MinValue;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float v = 0f, amp = 1f;
                    int c = cells;
                    for (int o = 0; o < octaves; o++)
                    {
                        v += amp * Value(x * (float)c / Size, y * (float)c / Size, c, seed + o * 101);
                        amp *= 0.5f;
                        c *= 2;
                    }
                    heights[y * Size + x] = v;
                    lo = Mathf.Min(lo, v);
                    hi = Mathf.Max(hi, v);
                }
            }
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float h = (heights[y * Size + x] - lo) / (hi - lo);
                    if (!normalMap)
                    {
                        byte b = (byte)(h * 255f);
                        pixels[y * Size + x] = new Color32(b, b, b, 255);
                        continue;
                    }
                    float dx = (heights[y * Size + (x + 1) % Size] - heights[y * Size + (x + Size - 1) % Size]) / (hi - lo);
                    float dy = (heights[(y + 1) % Size * Size + x] - heights[(y + Size - 1) % Size * Size + x]) / (hi - lo);
                    Vector3 n = new Vector3(-dx * bump, -dy * bump, 1f).normalized;
                    pixels[y * Size + x] = new Color32((byte)((n.x * 0.5f + 0.5f) * 255f), (byte)((n.y * 0.5f + 0.5f) * 255f),
                        (byte)((n.z * 0.5f + 0.5f) * 255f), 255);
                }
            }
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        /// <summary>Smooth value noise on a lattice that wraps every `period` cells.</summary>
        static float Value(float x, float y, int period, int seed)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = x - ix;
            float fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(ix, iy, period, seed);
            float b = Hash(ix + 1, iy, period, seed);
            float c = Hash(ix, iy + 1, period, seed);
            float d = Hash(ix + 1, iy + 1, period, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static float Hash(int x, int y, int period, int seed)
        {
            x = ((x % period) + period) % period;
            y = ((y % period) + period) % period;
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xffffff) / (float)0xffffff;
            }
        }
    }
}
