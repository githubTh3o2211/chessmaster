using ChessMaster.ChessCore;
using ChessMaster.Protocol;

namespace ChessMaster.Client.UI
{
    /// <summary>Alle aus Codes abgeleiteten deutschen Texte an einer Stelle.</summary>
    public static class Texts
    {
        public static string Outcome(Match m)
        {
            if (m.Result == "*") return "Partie abgebrochen";
            if (m.Result == "1/2-1/2") return "Remis";
            bool white = m.Result == "1-0";
            if (m.Record.PlayerColor == null) return white ? "Weiß gewinnt" : "Schwarz gewinnt";
            return white == (m.ViewSide == Side.White) ? "Du hast gewonnen" : "Du hast verloren";
        }

        public static string Reason(string reason)
        {
            switch (reason)
            {
                case EndReasons.Checkmate: return "Schachmatt";
                case EndReasons.Stalemate: return "Patt";
                case EndReasons.Repetition: return "Dreifache Stellungswiederholung";
                case EndReasons.FiftyMoves: return "50 Züge ohne Schlagen oder Bauernzug";
                case EndReasons.InsufficientMaterial: return "Zu wenig Material zum Mattsetzen";
                case EndReasons.Resign: return "Aufgabe";
                case EndReasons.Timeout: return "Zeit abgelaufen";
                case EndReasons.TimeoutInsufficient: return "Zeit abgelaufen, aber kein Mattmaterial";
                case EndReasons.DrawAgreed: return "Einigung auf Remis";
                case EndReasons.Abandoned: return "Gegner hat die Partie verlassen";
                case EndReasons.Aborted: return "Ohne Wertung beendet";
                default: return "";
            }
        }

        public static string Error(string code)
        {
            switch (code)
            {
                case ErrorCodes.Unauthorized: return "Die Anmeldung wurde abgelehnt. Bitte melde dich neu an.";
                case ErrorCodes.Version: return "Client und Server haben verschiedene Versionen. Bitte aktualisiere das Spiel.";
                case ErrorCodes.RateLimited: return "Das ging zu schnell. Bitte warte einen Moment.";
                case ErrorCodes.AlreadyPlaying: return "Du spielst bereits eine Partie.";
                case ErrorCodes.RoomNotFound: return "Zu diesem Code gibt es keine offene Partie.";
                case ErrorCodes.CodeRequired: return "Diese Partie ist privat. Gib den Einladungscode ein.";
                case ErrorCodes.PlayerOffline: return "Der Spieler ist gerade nicht erreichbar.";
                case ErrorCodes.RatedNeedsAccount: return "Gewertete Partien brauchen ein Konto. Als Gast spielst du ungewertet.";
                case ErrorCodes.Superseded: return "Du hast dich an einem anderen Ort angemeldet.";
                case ErrorCodes.ServerFull: return "Der Server ist voll. Versuche es später noch einmal.";
                case ErrorCodes.InvalidTimeControl: return "Diese Bedenkzeit ist hier nicht möglich.";
                case ErrorCodes.IllegalMove: case ErrorCodes.StalePosition: case ErrorCodes.NotYourTurn: return "Der Server hat den Zug nicht angenommen.";
                case "unreachable": return "Keine Verbindung möglich. Prüfe Adresse und Netzwerk.";
                default: return "Etwas ist schiefgelaufen (" + code + ").";
            }
        }

        public static string Category(string id)
        {
            switch (id) { case "bullet": return "Bullet"; case "blitz": return "Blitz"; case "rapid": return "Schnellschach"; case "classical": return "Klassisch"; default: return "Ohne Uhr"; }
        }

        public static string Clock(long ms)
        {
            long s = (ms + 999) / 1000;
            if (ms < 10000) return (ms / 1000) + "." + (ms % 1000 / 100);
            return s >= 3600 ? s / 3600 + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00") : s / 60 + ":" + (s % 60).ToString("00");
        }
    }
}
