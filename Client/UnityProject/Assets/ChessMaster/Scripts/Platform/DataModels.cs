using System;
using System.Collections.Generic;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;
using Newtonsoft.Json;

namespace ChessMaster.Client.Data
{
    public sealed class Settings
    {
        public string PlayerName = "Spieler";
        public string Theme = "classic";
        /// <summary>auto, Staunton oder Modern</summary>
        public string PieceSet = "auto";
        public int Quality = 1;
        public bool View2D;
        public bool ShowLegalMoves = true;
        public bool ShowCoordinates = true;
        public bool AutoQueen;
        public float Volume = 0.8f;
        public bool Fullscreen;
        public float AnimationSpeed = 1f;
        public string ServerUrl = "http://localhost:8080";
        public string DeviceKey;
        public string Token;
        /// <summary>Beim letzten Beenden lief noch eine Internetpartie.</summary>
        public bool OnlineGameRunning;
        public string LastDifficulty = "normal";
        public string LastColor = Colors.White;
        public int LastBase, LastIncrement;
        public int SkillLevel = 10, SearchDepth = 10, ThinkSeconds = 1;
    }

    public sealed class GameRecord
    {
        public string Id;
        /// <summary>ai, local, lan oder online</summary>
        public string Mode;
        public DateTime StartedAt, UpdatedAt;
        public string White, Black;
        /// <summary>white, black oder null (zwei Spieler am selben Geraet)</summary>
        public string PlayerColor;
        public string StartFen;
        public List<string> Moves = new List<string>();
        public string Result = "*";
        public string Reason;
        public string Difficulty;
        public int SkillLevel, SearchDepth, ThinkMs;
        public int BaseSeconds, IncrementSeconds;
        public long WhiteMs, BlackMs;

        [JsonIgnore] public bool Finished { get { return Reason != null; } }
        [JsonIgnore] public bool CanResume { get { return !Finished && (Mode == "ai" || Mode == "local"); } }

        /// <summary>1 Sieg, 0 Niederlage, 0.5 Remis, null ohne Wertung</summary>
        [JsonIgnore] public double? Score
        {
            get
            {
                if (!Finished || PlayerColor == null || Result == "*") return null;
                if (Result == "1/2-1/2") return 0.5;
                return (Result == "1-0") == (PlayerColor == Colors.White) ? 1 : 0;
            }
        }

        public string ToPgn()
        {
            var tags = new Dictionary<string, string>
            {
                { "Event", Mode == "ai" ? "Partie gegen den Computer" : Mode == "lan" ? "LAN-Partie" : Mode == "online" ? "Online-Partie" : "Partie" },
                { "Site", "ChessMaster" }, { "Date", StartedAt.ToLocalTime().ToString("yyyy.MM.dd") }, { "White", White }, { "Black", Black },
                { "TimeControl", BaseSeconds == 0 ? "-" : BaseSeconds + "+" + IncrementSeconds }
            };
            if (Reason != null) tags["Termination"] = Reason;
            return Pgn.Write(ChessGame.FromUciMoves(Moves, StartFen), tags, Result);
        }
    }

    // ---------- REST ----------

    public sealed class ApiUser
    {
        public string Id, Username, Avatar;
        public bool IsGuest;
        public DateTime CreatedAt;
        public Dictionary<string, ApiRating> Ratings = new Dictionary<string, ApiRating>();
    }
    public sealed class ApiRating { public int Rating, Games, Wins, Losses, Draws; }
    public sealed class ApiSession { public string Token; public ApiUser User; }
    public sealed class ApiFriend { public string Id, Username, Avatar, Status; public bool Online; public int Rating; }
    public sealed class ApiLeader { public int Rank; public string Id, Username, Avatar; public int Rating, Games; }
    public sealed class ApiGame
    {
        public string Id, White, Black, WhiteId, BlackId, Result, Reason, TimeControl, Category;
        public bool Rated;
        public DateTime StartedAt;
        public int Plies;
        public int? RatingDelta;
        public List<string> Moves;
    }
    public sealed class ApiProblem { public string Title, Detail; }
}
