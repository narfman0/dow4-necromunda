using System;
using System.Collections.Generic;
using System.Text.Json;
using KingArt.Entities.Components;
using UnityEngine;

namespace DoW4Gang
{
    /// <summary>
    /// Crew colours on the shipped soldiers: their own colour picture, read back from the running game, with the dull green
    /// plate and the tan cloth moved to the crew's two colours. Skin, metal, leather and lights keep theirs.
    /// </summary>
    internal static class Colours
    {
        static readonly Dictionary<string, (Color plate, Color cloth)> Crews = new Dictionary<string, (Color, Color)>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Bodies to look after. The game swaps a body's meshes with the camera distance, so once is not enough.</summary>
        static readonly Dictionary<int, (GameObject go, float until)> Bodies = new Dictionary<int, (GameObject, float)>();
        static readonly Dictionary<string, Texture2D> Painted = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Material> Made = new Dictionary<string, Material>();
        static readonly Dictionary<IntPtr, (string crew, Material from)> Own = new Dictionary<IntPtr, (string, Material)>();
        static readonly Dictionary<int, (Renderer r, Material[] was)> Worn = new Dictionary<int, (Renderer, Material[])>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static float _next;

        internal static void Set(string crew, JsonElement plate, JsonElement cloth)
        {
            Color C(JsonElement e) => new Color(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
            Crews[crew] = (C(plate), C(cloth));
        }

        public static void Ready(KingArt.Dow.Pool.ModelInstance __instance)
        {
            if (!Fight.On) return;
            try
            {
                var t = __instance == null ? null : __instance.transform;
                if (t != null) Bodies[t.gameObject.GetInstanceID()] = (t.gameObject, Time.realtimeSinceStartup + 20f);
            }
            catch
            {
            }
        }

        /// <summary>Before the next battle: pooled meshes get their own materials back, and what was made here goes.</summary>
        internal static void Clear()
        {
            foreach (var (r, was) in Worn.Values)
                if (r != null) r.sharedMaterials = was;
            foreach (var m in Made.Values)
                if (m != null) UnityEngine.Object.Destroy(m);
            foreach (var t in Painted.Values)
                if (t != null) UnityEngine.Object.Destroy(t);
            Worn.Clear();
            Made.Clear();
            Painted.Clear();
            Own.Clear();
            Bodies.Clear();
            Said.Clear();
        }

        public static void Tick()
        {
            if (Bodies.Count == 0 || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 0.2f;
            foreach (var kv in new List<KeyValuePair<int, (GameObject go, float until)>>(Bodies))
            {
                try
                {
                    if (kv.Value.go == null || !Dress(kv.Value.go, kv.Value.until)) Bodies.Remove(kv.Key);
                }
                catch (Exception e)
                {
                    Bodies.Remove(kv.Key);
                    if (Said.Add(e.Message)) Plugin.Note("colours: " + e);
                }
            }
        }

        /// <summary>False when this body needs no more looking after.</summary>
        static bool Dress(GameObject go, float until)
        {
            var info = go.GetComponent<EntityInfoComponent>();
            if (info == null) return false;
            var key = Fight.Key(info.Identifier);
            if (key == null || !Fight.All.TryGetValue(key, out var x) || !Crews.TryGetValue(x.Crew, out var crew))
                return Time.realtimeSinceStartup < until; // its name may still come
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;
                Material[] now = null;
                for (var i = 0; i < mats.Length; i++)
                {
                    var from = mats[i];
                    if (from == null) continue;
                    if (Own.TryGetValue(from.Pointer, out var own))
                    {
                        if (own.crew == x.Crew || own.from == null) continue;
                        from = own.from; // a pooled mesh the other crew wore
                    }

                    if (!from.HasProperty("_BaseColorMap")) continue;
                    var pic = from.GetTexture("_BaseColorMap");
                    if (pic == null || pic.width < 128) continue;
                    var name = x.Crew + "|" + from.GetInstanceID();
                    if (!Made.TryGetValue(name, out var m) || m == null)
                    {
                        var look = x.Crew + "|" + pic.name + "|" + pic.width;
                        if (!Painted.TryGetValue(look, out var paint) || paint == null) Painted[look] = paint = Paint(pic, crew.plate, crew.cloth, x.Crew);
                        m = new Material(from) { hideFlags = HideFlags.DontUnloadUnusedAsset };
                        m.SetTexture("_BaseColorMap", paint);
                        Made[name] = m;
                        Own[m.Pointer] = (x.Crew, from);
                    }

                    now ??= Copy(mats);
                    now[i] = m;
                }

                if (now == null) continue;
                var id = r.GetInstanceID();
                if (!Worn.ContainsKey(id)) Worn[id] = (r, Copy(mats));
                r.sharedMaterials = now;
                if (Said.Add(x.Crew + r.name)) Plugin.Note($"colours: {x.Crew} wears {r.name}, first on {x.Name}");
            }

            return true;
        }

        static Material[] Copy(IReadOnlyList<Material> l)
        {
            var o = new Material[l.Count];
            for (var i = 0; i < o.Length; i++) o[i] = l[i];
            return o;
        }

        static Texture2D Paint(Texture t, Color plate, Color cloth, string crew)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(t, rt);
            RenderTexture.active = rt;
            var o = new Texture2D(t.width, t.height, TextureFormat.RGBA32, true) { hideFlags = HideFlags.DontUnloadUnusedAsset, name = "gang_" + crew + "_" + t.name };
            o.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = o.GetPixels32();
            var n = px.Length;
            var c = new Color32[n];
            int plates = 0, cloths = 0;
            for (var i = 0; i < n; i++)
            {
                c[i] = Recolour.One(px[i], plate, cloth, out var kind);
                if (kind == 1) plates++;
                else if (kind == 2) cloths++;
            }

            o.SetPixels32(c);
            o.Apply(true);
            Plugin.Note($"colours: {t.name} {t.width} x {t.height} for {crew}: {100f * plates / n:0} % plate, {100f * cloths / n:0} % cloth, {clock.ElapsedMilliseconds} ms");
            return o;
        }
    }

    internal static class Recolour
    {
        /// <summary>Same rule as tools/recolour_check.py, which shows it on the exported pictures: change both together.</summary>
        internal static Color32 One(Color32 p, Color plate, Color cloth, out int kind)
        {
            kind = 0;
            float r = p.r / 255f, g = p.g / 255f, b = p.b / 255f;
            float hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), d = hi - lo;
            if (hi < 0.04f || d < 0.004f) return p;
            var s = d / hi;
            var h = hi == r ? 60f * (g - b) / d : hi == g ? 60f * (b - r) / d + 120f : 60f * (r - g) / d + 240f;
            if (h < 0f) h += 360f;
            float Ramp(float v, float a, float z) => Math.Min(1f, Math.Max(0f, (v - a) / (z - a)));
            var green = Ramp(h, 65f, 85f) * Ramp(h, 185f, 170f) * Ramp(s, 0.05f, 0.12f) * Ramp(s, 0.75f, 0.6f);
            var tan = Ramp(h, 20f, 25f) * Ramp(h, 60f, 50f) * Ramp(s, 0.10f, 0.16f) * Ramp(s, 0.5f, 0.42f) * Ramp(hi, 0.25f, 0.36f);
            var w = Math.Max(green, tan);
            if (w <= 0f) return p;
            kind = green >= tan ? 1 : 2;
            var to = kind == 1 ? plate : cloth;
            // the picture's own light and wear stay: brightness against the usual brightness of that material
            var light = (0.3f * r + 0.59f * g + 0.11f * b) / (kind == 1 ? 0.34f : 0.50f);
            byte Mix(float was, float want) => (byte)Math.Round(255f * Math.Min(1f, Math.Max(0f, was + (want * light - was) * w)));
            return new Color32(Mix(r, to.r), Mix(g, to.g), Mix(b, to.b), p.a);
        }
    }
}
