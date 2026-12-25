using System.Collections.Generic;
using UnityEngine;

namespace ChessMaster.Client
{
    /// <summary>Prozedurale Netze fuer Brett, Rahmen, Beschriftung und Markierungen.</summary>
    internal static class BoardMeshes
    {
        private sealed class Builder
        {
            private readonly List<Vector3> _v = new List<Vector3>();
            private readonly List<Vector2> _uv = new List<Vector2>();
            private readonly List<int> _t = new List<int>();

            /// <summary>Viereck im Uhrzeigersinn von oben gesehen.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
            {
                int i = _v.Count;
                _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
                _uv.Add(ua); _uv.Add(ub); _uv.Add(uc); _uv.Add(ud);
                _t.Add(i); _t.Add(i + 1); _t.Add(i + 2); _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(_v); m.SetUVs(0, _uv); m.SetTriangles(_t, 0);
                m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
                return m;
            }
        }

        public static Mesh Squares(bool light)
        {
            var b = new Builder();
            var random = new System.Random(light ? 11 : 23);
            for (int sq = 0; sq < 64; sq++)
            {
                if (ChessCore.Square.IsLight(sq) != light) continue;
                float x = ChessCore.Square.File(sq) - 4, z = ChessCore.Square.Rank(sq) - 4;
                // Jedes Feld zeigt einen anderen Ausschnitt der Maserung.
                var o = new Vector2((float)random.NextDouble(), (float)random.NextDouble());
                const float s = 0.34f;
                b.Quad(new Vector3(x, 0, z), new Vector3(x, 0, z + 1), new Vector3(x + 1, 0, z + 1), new Vector3(x + 1, 0, z),
                    o, o + new Vector2(0, s), o + new Vector2(s, s), o + new Vector2(s, 0));
            }
            return b.Build(light ? "LightSquares" : "DarkSquares");
        }

        /// <summary>Umlaufende Leiste mit Gehrung; das Profil ist (Abstand vom Zentrum, Hoehe).</summary>
        private static Mesh Sweep(string name, Vector2[] profile, float uvScale)
        {
            var b = new Builder();
            for (int side = 0; side < 4; side++)
            {
                var rot = Quaternion.Euler(0, 90 * side, 0);
                float run = 0;
                for (int i = 0; i + 1 < profile.Length; i++)
                {
                    Vector2 p = profile[i], q = profile[i + 1];
                    float next = run + Vector2.Distance(p, q);
                    b.Quad(rot * new Vector3(-p.x, p.y, p.x), rot * new Vector3(-q.x, q.y, q.x), rot * new Vector3(q.x, q.y, q.x), rot * new Vector3(p.x, p.y, p.x),
                        new Vector2(run, -p.x) * uvScale, new Vector2(next, -q.x) * uvScale, new Vector2(next, q.x) * uvScale, new Vector2(run, p.x) * uvScale);
                    run = next;
                }
            }
            return b.Build(name);
        }

        public static Mesh Frame()
        {
            return Sweep("Frame", new[]
            {
                new Vector2(4.00f, -.01f), new Vector2(4.02f, .03f), new Vector2(4.56f, .03f), new Vector2(4.63f, .005f), new Vector2(4.66f, -.05f), new Vector2(4.66f, -.36f)
            }, .3f);
        }

        public static Mesh Inlay() { return Sweep("Inlay", new[] { new Vector2(4.055f, .0315f), new Vector2(4.085f, .0315f) }, 1f); }

        public static Mesh Ground(float radius)
        {
            var b = new Builder();
            b.Quad(new Vector3(-radius, 0, -radius), new Vector3(-radius, 0, radius), new Vector3(radius, 0, radius), new Vector3(radius, 0, -radius),
                Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
            return b.Build("Ground");
        }

        /// <summary>Beschriftung a-h und 1-8 an allen Seiten, aus dem Koordinaten-Atlas (8 x 2 Zeichen).</summary>
        public static Mesh Coordinates()
        {
            var b = new Builder();
            const float half = .155f, edge = 4.325f;
            for (int i = 0; i < 8; i++)
                for (int side = 0; side < 4; side++)
                {
                    bool files = side % 2 == 0;
                    float along = i - 3.5f;
                    var center = side == 0 ? new Vector3(along, .033f, -edge) : side == 2 ? new Vector3(along, .033f, edge)
                        : side == 1 ? new Vector3(-edge, .033f, along) : new Vector3(edge, .033f, along);
                    var rot = side == 2 ? Quaternion.Euler(0, 180, 0) : side == 3 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
                    float u0 = i / 8f, v0 = files ? .5f : 0f;
                    b.Quad(center + rot * new Vector3(-half, 0, -half), center + rot * new Vector3(-half, 0, half), center + rot * new Vector3(half, 0, half), center + rot * new Vector3(half, 0, -half),
                        new Vector2(u0, v0), new Vector2(u0, v0 + .5f), new Vector2(u0 + .125f, v0 + .5f), new Vector2(u0 + .125f, v0));
                }
            return b.Build("Coordinates");
        }

        public static Mesh Tile()
        {
            var b = new Builder();
            b.Quad(new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f), Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
            return b.Build("Tile");
        }

        /// <summary>Flacher Pfeil entlang +Z mit der angegebenen Laenge.</summary>
        public static Mesh Arrow(float length)
        {
            var b = new Builder();
            const float w = .085f, hw = .22f, hl = .36f;
            float neck = Mathf.Max(.1f, length - hl);
            b.Quad(new Vector3(-w, 0, .12f), new Vector3(-w, 0, neck), new Vector3(w, 0, neck), new Vector3(w, 0, .12f), Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
            b.Quad(new Vector3(-hw, 0, neck), new Vector3(0, 0, length), new Vector3(0, 0, length), new Vector3(hw, 0, neck), Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
            return b.Build("Arrow");
        }
    }
}
