using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ChessMaster.Client
{
    /// <summary>Alle vom Setup-Skript verknuepften Inhalte. Neue Themen oder Figurensaetze werden nur hier ergaenzt.</summary>
    public sealed class GameAssets : ScriptableObject
    {
        [Serializable]
        public sealed class PieceSet
        {
            public string Id;
            /// <summary>Reihenfolge: Bauer, Springer, Laeufer, Turm, Dame, Koenig</summary>
            public Mesh[] Meshes;
        }

        [Serializable]
        public sealed class Theme
        {
            public string Id, DisplayName, DefaultPieceSet;
            public Material Light, Dark, Frame, Inlay, Ground, WhitePiece, BlackPiece, Coordinates;
            public Color Background, KeyLight = Color.white, Sky, Equator, GroundAmbient, LastMove, Select;
            public float KeyIntensity = 1.2f, Reflection = 1f;
        }

        public Theme[] Themes;
        public PieceSet[] PieceSets;
        public Material Dot, Ring, SquareMark, FrameMark, Glow, Arrow, Icon2D;
        /// <summary>Je sechs Symbole: Bauer, Springer, Laeufer, Turm, Dame, Koenig</summary>
        public Texture2D[] WhiteIcons, BlackIcons;
        public AudioClip[] Sounds;
        public VolumeProfile Volume;
        public Cubemap Reflection;

        public Theme FindTheme(string id) { foreach (var t in Themes) if (t.Id == id) return t; return Themes[0]; }
        public PieceSet FindSet(string id) { foreach (var s in PieceSets) if (s.Id == id) return s; return PieceSets[0]; }
        public Texture2D IconOf(ChessCore.Piece p) { return (p.Side == ChessCore.Side.White ? WhiteIcons : BlackIcons)[(int)p.Kind - 1]; }
        public AudioClip Sound(string name) { foreach (var s in Sounds) if (s.name == name) return s; return null; }
    }
}
