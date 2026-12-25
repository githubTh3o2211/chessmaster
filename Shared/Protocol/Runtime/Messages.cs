using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChessMaster.Protocol
{
    public static class ProtocolInfo
    {
        public const int Version = 1;
        public const string LanServiceType = "_chessmaster._tcp";
        public const int DefaultLanPort = 47624;
        public const int MaxClientMessageBytes = 8 * 1024;
        public const int MaxServerMessageBytes = 256 * 1024;
        public const string WebSocketPath = "/ws";
    }

    /// <summary>Bedenkzeit. BaseSeconds == 0 bedeutet ohne Zeitbegrenzung.</summary>
    public sealed class TimeControl
    {
        [JsonProperty("b")] public int BaseSeconds;
        [JsonProperty("i")] public int IncrementSeconds;

        public TimeControl() { }
        public TimeControl(int baseSeconds, int incrementSeconds) { BaseSeconds = baseSeconds; IncrementSeconds = incrementSeconds; }

        [JsonIgnore] public bool Unlimited { get { return BaseSeconds <= 0; } }
        [JsonIgnore] public bool IsValid
        {
            get
            {
                return BaseSeconds >= 0 && BaseSeconds <= 3 * 3600 && IncrementSeconds >= 0 && IncrementSeconds <= 180
                       && (BaseSeconds > 0 || IncrementSeconds == 0);
            }
        }

        /// <summary>unlimited, bullet, blitz, rapid oder classical (geschaetzte Partiedauer fuer 40 Zuege).</summary>
        [JsonIgnore] public string Category
        {
            get
            {
                if (Unlimited) return "unlimited";
                int estimate = BaseSeconds + 40 * IncrementSeconds;
                if (estimate < 180) return "bullet";
                if (estimate < 600) return "blitz";
                if (estimate < 3600) return "rapid";
                return "classical";
            }
        }

        [JsonIgnore] public string Key { get { return BaseSeconds + "+" + IncrementSeconds; } }

        public string Display()
        {
            if (Unlimited) return "\u221E";
            string minutes = BaseSeconds % 60 == 0
                ? (BaseSeconds / 60).ToString()
                : (BaseSeconds / 60.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return minutes + "+" + IncrementSeconds;
        }
    }

    public sealed class PlayerInfo
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("name")] public string Name;
        [JsonProperty("rating")] public int Rating;
        [JsonProperty("guest")] public bool IsGuest;
        [JsonProperty("avatar", NullValueHandling = NullValueHandling.Ignore)] public string Avatar;
    }

    public static class Colors
    {
        public const string White = "white";
        public const string Black = "black";
        public const string Random = "random";
        public static bool IsValidChoice(string c) { return c == White || c == Black || c == Random; }
    }

    public static class EndReasons
    {
        public const string Checkmate = "checkmate";
        public const string Stalemate = "stalemate";
        public const string Repetition = "repetition";
        public const string FiftyMoves = "fiftyMoves";
        public const string InsufficientMaterial = "insufficientMaterial";
        public const string Resign = "resign";
        public const string Timeout = "timeout";
        public const string TimeoutInsufficient = "timeoutInsufficient";
        public const string DrawAgreed = "drawAgreed";
        public const string Abandoned = "abandoned";
        public const string Aborted = "aborted";
    }

    public static class ErrorCodes
    {
        public const string BadMessage = "badMessage";
        public const string Version = "version";
        public const string Unauthorized = "unauthorized";
        public const string RateLimited = "rateLimited";
        public const string AlreadyPlaying = "alreadyPlaying";
        public const string RoomNotFound = "roomNotFound";
        public const string CodeRequired = "codeRequired";
        public const string InvalidTimeControl = "invalidTimeControl";
        public const string NotInGame = "notInGame";
        public const string NotYourTurn = "notYourTurn";
        public const string IllegalMove = "illegalMove";
        public const string StalePosition = "stalePosition";
        public const string GameOver = "gameOver";
        public const string PlayerOffline = "playerOffline";
        public const string RatedNeedsAccount = "ratedNeedsAccount";
        public const string Unsupported = "unsupported";
        public const string Superseded = "superseded";
        public const string ServerFull = "serverFull";
    }

    /// <summary>Basisklasse aller Nachrichten; "t" ist der Typ-Diskriminator.</summary>
    public abstract class Message
    {
        [JsonProperty("t", Order = -10)] public string Type { get { return MessageCodec.TypeName(GetType()); } }
    }

    // ---------- Client -> Server ----------

    public sealed class Hello : Message
    {
        [JsonProperty("v")] public int Version = ProtocolInfo.Version;
        /// <summary>JWT (Internet) oder geheimer Geraeteschluessel (LAN).</summary>
        [JsonProperty("token")] public string Token;
        [JsonProperty("name")] public string Name;
    }

    public sealed class Ping : Message { [JsonProperty("c")] public long ClientTime; }

    public sealed class QueueJoin : Message
    {
        [JsonProperty("tc")] public TimeControl TimeControl;
        [JsonProperty("rated")] public bool Rated;
    }

    public sealed class QueueLeave : Message { }

    public sealed class RoomCreate : Message
    {
        [JsonProperty("tc")] public TimeControl TimeControl;
        [JsonProperty("color")] public string Color = Colors.Random;
        [JsonProperty("private")] public bool Private = true;
    }

    public sealed class RoomCancel : Message { }
    /// <summary>Leerer Code tritt dem ersten offenen Raum bei (nur LAN).</summary>
    public sealed class RoomJoin : Message { [JsonProperty("code")] public string Code; }

    public sealed class InviteSend : Message
    {
        [JsonProperty("to")] public string ToPlayerId;
        [JsonProperty("tc")] public TimeControl TimeControl;
        [JsonProperty("color")] public string Color = Colors.Random;
    }

    public sealed class InviteReply : Message
    {
        [JsonProperty("id")] public string InviteId;
        [JsonProperty("accept")] public bool Accept;
    }

    public sealed class MoveRequest : Message
    {
        [JsonProperty("game")] public string GameId;
        [JsonProperty("uci")] public string Uci;
        /// <summary>Anzahl der Halbzuege, auf denen der Zug aufsetzt. Schuetzt vor doppelten und verspaeteten Zuegen.</summary>
        [JsonProperty("ply")] public int Ply;
    }

    public sealed class Resign : Message { [JsonProperty("game")] public string GameId; }

    public sealed class DrawAction : Message
    {
        public const string Offer = "offer";
        public const string Accept = "accept";
        public const string Decline = "decline";
        [JsonProperty("game")] public string GameId;
        [JsonProperty("action")] public string Action;
    }

    public sealed class SyncRequest : Message { [JsonProperty("game")] public string GameId; }
    public sealed class RematchRequest : Message { [JsonProperty("game")] public string GameId; }

    // ---------- Server -> Client ----------

    public sealed class Welcome : Message
    {
        [JsonProperty("you")] public PlayerInfo You;
        [JsonProperty("server")] public string ServerName;
        [JsonProperty("activeGame")] public string ActiveGameId;
    }

    public sealed class Pong : Message { [JsonProperty("c")] public long ClientTime; }

    public sealed class ErrorMessage : Message
    {
        [JsonProperty("code")] public string Code;
        [JsonProperty("msg")] public string Text;
    }

    public sealed class QueueStatus : Message
    {
        [JsonProperty("queued")] public bool Queued;
        [JsonProperty("tc", NullValueHandling = NullValueHandling.Ignore)] public TimeControl TimeControl;
    }

    public sealed class RoomCreated : Message
    {
        [JsonProperty("code")] public string Code;
        [JsonProperty("tc")] public TimeControl TimeControl;
        [JsonProperty("private")] public bool Private;
    }

    public sealed class RoomClosed : Message { }

    public sealed class InviteReceived : Message
    {
        [JsonProperty("id")] public string InviteId;
        [JsonProperty("from")] public PlayerInfo From;
        [JsonProperty("tc")] public TimeControl TimeControl;
        /// <summary>Farbe, die der Eingeladene erhaelt.</summary>
        [JsonProperty("color")] public string Color;
    }

    public sealed class InviteResult : Message
    {
        public const string Sent = "sent";
        public const string Declined = "declined";
        public const string Expired = "expired";
        [JsonProperty("id")] public string InviteId;
        [JsonProperty("status")] public string Status;
    }

    public sealed class ClockState
    {
        [JsonProperty("w")] public long WhiteMs;
        [JsonProperty("b")] public long BlackMs;
        /// <summary>white, black oder null, wenn die Uhr steht.</summary>
        [JsonProperty("run")] public string Running;
    }

    /// <summary>Vollstaendiger, verbindlicher Spielzustand.</summary>
    public sealed class GameState : Message
    {
        [JsonProperty("game")] public string GameId;
        [JsonProperty("white")] public PlayerInfo White;
        [JsonProperty("black")] public PlayerInfo Black;
        [JsonProperty("tc")] public TimeControl TimeControl;
        [JsonProperty("rated")] public bool Rated;
        [JsonProperty("moves")] public List<string> Moves = new List<string>();
        [JsonProperty("fen")] public string Fen;
        [JsonProperty("clock")] public ClockState Clock;
        [JsonProperty("drawOffer")] public string DrawOfferBy;
        [JsonProperty("opponentOnline")] public bool OpponentOnline;
        [JsonProperty("over", NullValueHandling = NullValueHandling.Ignore)] public GameOver Over;
    }

    public sealed class MoveMade : Message
    {
        [JsonProperty("game")] public string GameId;
        [JsonProperty("uci")] public string Uci;
        [JsonProperty("san")] public string San;
        /// <summary>Anzahl der Halbzuege nach diesem Zug.</summary>
        [JsonProperty("ply")] public int Ply;
        [JsonProperty("fen")] public string Fen;
        [JsonProperty("clock")] public ClockState Clock;
    }

    public sealed class DrawState : Message
    {
        [JsonProperty("game")] public string GameId;
        /// <summary>white, black oder null.</summary>
        [JsonProperty("by")] public string OfferedBy;
        [JsonProperty("declined")] public bool Declined;
    }

    public sealed class OpponentStatus : Message
    {
        [JsonProperty("game")] public string GameId;
        [JsonProperty("online")] public bool Online;
        [JsonProperty("grace")] public int GraceSeconds;
    }

    public sealed class GameOver : Message
    {
        [JsonProperty("game")] public string GameId;
        /// <summary>1-0, 0-1, 1/2-1/2 oder * (abgebrochen).</summary>
        [JsonProperty("result")] public string Result;
        [JsonProperty("reason")] public string Reason;
        [JsonProperty("clock")] public ClockState Clock;
    }

    public sealed class RatingUpdate : Message
    {
        [JsonProperty("game")] public string GameId;
        [JsonProperty("rating")] public int Rating;
        [JsonProperty("delta")] public int Delta;
    }

    public sealed class RematchState : Message
    {
        [JsonProperty("game")] public string GameId;
        [JsonProperty("by")] public string OfferedBy;
    }

    public static class MessageCodec
    {
        private static readonly Dictionary<string, Type> ByName = new Dictionary<string, Type>();
        private static readonly Dictionary<Type, string> ByType = new Dictionary<Type, string>();

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None,
            MaxDepth = 8,
            DateParseHandling = DateParseHandling.None
        };

        static MessageCodec()
        {
            Add<Hello>("hello"); Add<Ping>("ping"); Add<QueueJoin>("queue.join"); Add<QueueLeave>("queue.leave");
            Add<RoomCreate>("room.create"); Add<RoomCancel>("room.cancel"); Add<RoomJoin>("room.join");
            Add<InviteSend>("invite.send"); Add<InviteReply>("invite.reply"); Add<MoveRequest>("game.move");
            Add<Resign>("game.resign"); Add<DrawAction>("game.draw"); Add<SyncRequest>("game.sync"); Add<RematchRequest>("game.rematch");
            Add<Welcome>("welcome"); Add<Pong>("pong"); Add<ErrorMessage>("error"); Add<QueueStatus>("queue.status");
            Add<RoomCreated>("room.created"); Add<RoomClosed>("room.closed"); Add<InviteReceived>("invite.received");
            Add<InviteResult>("invite.result"); Add<GameState>("game.state"); Add<MoveMade>("game.moved");
            Add<DrawState>("game.drawState"); Add<OpponentStatus>("game.opponent"); Add<GameOver>("game.over");
            Add<RatingUpdate>("game.rating"); Add<RematchState>("game.rematchState");
        }

        private static void Add<T>(string name) where T : Message, new() { ByName[name] = typeof(T); ByType[typeof(T)] = name; }

        public static string TypeName(Type type) { return ByType[type]; }

        public static string Encode(Message message) { return JsonConvert.SerializeObject(message, Formatting.None, Settings); }

        /// <summary>Wirft nie; liefert false bei unbekannten oder fehlerhaften Nachrichten.</summary>
        public static bool TryDecode(string json, out Message message)
        {
            message = null;
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                var obj = JsonConvert.DeserializeObject<JObject>(json, Settings);
                var typeToken = obj == null ? null : obj["t"];
                if (typeToken == null || typeToken.Type != JTokenType.String) return false;
                Type type;
                if (!ByName.TryGetValue((string)typeToken, out type)) return false;
                obj.Remove("t");
                message = (Message)obj.ToObject(type, JsonSerializer.Create(Settings));
                return message != null;
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is FormatException || e is OverflowException || e is InvalidCastException)
            {
                return false;
            }
        }
    }
}
