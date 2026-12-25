using System.Collections.Generic;

namespace ChessMaster.ChessAI
{
    /// <summary>
    /// Engine-Parameter einer Spielstaerke. Staerke entsteht durch Suchgrenzen, Stockfishs "Skill Level"
    /// und (nur unterhalb von dessen Untergrenze) durch gelegentliche Wahl eines schlechteren Kandidaten.
    /// </summary>
    public sealed class EngineSettings
    {
        /// <summary>Stockfish "Skill Level" 0..20.</summary>
        public int SkillLevel = 20;
        /// <summary>Maximale Suchtiefe, 0 = unbegrenzt.</summary>
        public int Depth;
        /// <summary>Maximale Knotenzahl, 0 = unbegrenzt. Haelt die Staerke rechnerunabhaengig.</summary>
        public long Nodes;
        /// <summary>Maximale Bedenkzeit in Millisekunden.</summary>
        public int MoveTimeMs = 1000;
        /// <summary>Zahl der berechneten Kandidatenzuege.</summary>
        public int MultiPv = 1;
        /// <summary>Zuege innerhalb dieses Abstands (Centipawns) gelten als gleichwertig und werden zufaellig gewaehlt.</summary>
        public int VariationCp;
        /// <summary>Wahrscheinlichkeit eines bewussten Fehlers (0..1).</summary>
        public double BlunderChance;
        /// <summary>Maximaler Verlust eines bewussten Fehlers in Centipawns.</summary>
        public int BlunderMaxCp;

        public EngineSettings Clone() { return (EngineSettings)MemberwiseClone(); }
    }

    public sealed class Difficulty
    {
        public readonly string Id;
        public readonly string Name;
        public readonly string Description;
        public readonly EngineSettings Settings;

        private Difficulty(string id, string name, string description, EngineSettings settings)
        {
            Id = id; Name = name; Description = description; Settings = settings;
        }

        public static readonly IReadOnlyList<Difficulty> All = new[]
        {
            new Difficulty("beginner", "Anfänger", "Übersieht oft einfache Drohungen.",
                new EngineSettings { SkillLevel = 0, Depth = 1, Nodes = 400, MoveTimeMs = 300, MultiPv = 10, VariationCp = 60, BlunderChance = 0.35, BlunderMaxCp = 500 }),
            new Difficulty("easy", "Leicht", "Kennt die Grundlagen, patzt gelegentlich.",
                new EngineSettings { SkillLevel = 1, Depth = 3, Nodes = 3000, MoveTimeMs = 400, MultiPv = 8, VariationCp = 40, BlunderChance = 0.15, BlunderMaxCp = 250 }),
            new Difficulty("normal", "Normal", "Entwickelt solide und bestraft grobe Fehler.",
                new EngineSettings { SkillLevel = 4, Depth = 6, Nodes = 20000, MoveTimeMs = 600, MultiPv = 4, VariationCp = 25 }),
            new Difficulty("advanced", "Fortgeschritten", "Erkennt Kombinationen und Stellungsvorteile.",
                new EngineSettings { SkillLevel = 9, Depth = 9, Nodes = 80000, MoveTimeMs = 800, MultiPv = 4, VariationCp = 18 }),
            new Difficulty("hard", "Schwer", "Taktisch und strategisch anspruchsvoll.",
                new EngineSettings { SkillLevel = 14, Depth = 13, Nodes = 300000, MoveTimeMs = 1200, MultiPv = 3, VariationCp = 12 }),
            new Difficulty("expert", "Experte", "Rechnet tief und verzeiht kaum etwas.",
                new EngineSettings { SkillLevel = 18, Depth = 18, Nodes = 1500000, MoveTimeMs = 2000, MultiPv = 2, VariationCp = 8 }),
            new Difficulty("master", "Meister", "Volle Stärke ohne Einschränkung.",
                new EngineSettings { SkillLevel = 20, Depth = 0, Nodes = 0, MoveTimeMs = 3000, MultiPv = 1 })
        };

        public static Difficulty ById(string id)
        {
            foreach (var d in All) if (d.Id == id) return d;
            return All[2];
        }
    }
}
