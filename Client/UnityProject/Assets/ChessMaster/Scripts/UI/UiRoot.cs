using System;
using System.Collections.Generic;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace ChessMaster.Client.UI
{
    /// <summary>Grundgeruest der Oberflaeche: Ebenen, Skalierung, Dialoge, Hinweise. Bildschirme liegen in weiteren Teildateien.</summary>
    public sealed partial class UiRoot
    {
        private readonly App _app;
        private readonly PanelSettings _panel;
        private readonly VisualElement _root, _surface, _screens, _modal, _toasts;
        private readonly BoardInput _input;
        private Vector2Int _size;
        private bool _portrait;
        private Action _onLayout, _onUpdate, _onBack;
        private readonly List<KeyValuePair<VisualElement, float>> _toastList = new List<KeyValuePair<VisualElement, float>>();

        public UiRoot(App app, UIDocument document)
        {
            _app = app;
            _panel = document.panelSettings;
            _root = document.rootVisualElement;
            _root.AddToClassList("root");
            _surface = Layer(true);
            _screens = Layer(false);
            _modal = Layer(false);
            _toasts = new VisualElement { pickingMode = PickingMode.Ignore };
            _toasts.AddToClassList("toasts");
            _root.Add(_toasts);
            _input = new BoardInput(app, this, _surface);
            _root.focusable = true;
            _root.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            Layout();
        }

        public bool LastMoveWasDragged { get { return _input.LastMoveWasDragged; } }
        public float Scale { get { return _panel.scale; } }

        private VisualElement Layer(bool pickable)
        {
            var e = new VisualElement { pickingMode = pickable ? PickingMode.Position : PickingMode.Ignore };
            e.AddToClassList("fill");
            _root.Add(e);
            return e;
        }

        public void Update()
        {
            if (Screen.width != _size.x || Screen.height != _size.y) Layout();
            _onUpdate?.Invoke();
            for (int i = _toastList.Count - 1; i >= 0; i--)
                if (Time.unscaledTime > _toastList[i].Value) { _toastList[i].Key.RemoveFromHierarchy(); _toastList.RemoveAt(i); }
        }

        /// <summary>Skaliert so, dass Texte auf jeder Fenstergroesse lesbar bleiben, und waehlt Hoch- oder Querformat.</summary>
        private void Layout()
        {
            _size = new Vector2Int(Screen.width, Screen.height);
            _portrait = _size.x < _size.y * 1.05f;
            float scale = _portrait ? Mathf.Min(_size.x / 430f, _size.y / 780f) : Mathf.Min(_size.y / 780f, _size.x / 1080f);
            _panel.scale = Mathf.Clamp(scale, .45f, 4f);
            _root.EnableInClassList("portrait", _portrait);
            _onLayout?.Invoke();
        }

        private void OnKey(KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.Escape)
            {
                if (_modal.childCount > 0) CloseDialog(); else _onBack?.Invoke();
                e.StopPropagation();
            }
            else if (_reviewKeys != null && !(e.target is TextElement && ((VisualElement)e.target).GetFirstAncestorOfType<TextField>() != null)) _reviewKeys(e.keyCode);
        }

        // ---------- Bausteine ----------

        private static T With<T>(T e, params string[] classes) where T : VisualElement { foreach (string c in classes) e.AddToClassList(c); return e; }
        private static VisualElement Box(params string[] classes) { return With(new VisualElement(), classes); }
        private static Label Text(string text, params string[] classes) { return With(new Label(text), classes); }

        private Button Btn(string text, Action action, params string[] classes)
        {
            var b = new Button(() => { _app.PlaySound("click"); action(); }) { text = text };
            b.ClearClassList();
            return With(With(b, "btn"), classes);
        }

        private TextField Field(string label, string value, bool password = false, int max = 64)
        {
            return With(new TextField(label) { value = value ?? "", isPasswordField = password, maxLength = max }, "field");
        }

        private Toggle Switch(string label, bool value, Action<bool> changed)
        {
            var t = With(new Toggle(label) { value = value }, "field");
            t.RegisterValueChangedCallback(e => changed(e.newValue));
            return t;
        }

        private VisualElement Range(string label, float min, float max, float value, Func<float, string> format, Action<float> changed)
        {
            var box = new VisualElement();
            var head = Box("row", "between");
            var number = Text(format(value), "small", "strong");
            head.Add(Text(label, "small", "muted")); head.Add(number);
            var s = With(new Slider(min, max) { value = value }, "slider");
            s.RegisterValueChangedCallback(e => { number.text = format(e.newValue); changed(e.newValue); });
            box.Add(head); box.Add(s);
            return box;
        }

        /// <summary>Auswahl genau einer Option.</summary>
        private VisualElement Chips<T>(IEnumerable<KeyValuePair<T, string>> options, T selected, Action<T> changed)
        {
            var row = Box("wrap");
            foreach (var o in options)
            {
                T value = o.Key;
                Button b = null;
                b = new Button(() =>
                {
                    _app.PlaySound("click");
                    foreach (var c in row.Children()) c.RemoveFromClassList("on");
                    b.AddToClassList("on");
                    changed(value);
                }) { text = o.Value };
                b.ClearClassList();
                With(b, "chip");
                if (EqualityComparer<T>.Default.Equals(value, selected)) b.AddToClassList("on");
                row.Add(b);
            }
            return row;
        }

        private static KeyValuePair<T, string> Opt<T>(T value, string text) { return new KeyValuePair<T, string>(value, text); }

        private static readonly TimeControl[] Presets =
        {
            new TimeControl(60, 0), new TimeControl(120, 1), new TimeControl(180, 2), new TimeControl(300, 0), new TimeControl(600, 0), new TimeControl(900, 10)
        };

        /// <summary>Bedenkzeit mit Voreinstellungen und freier Eingabe (Fischer-Inkrement).</summary>
        private VisualElement TimePicker(TimeControl current, bool allowUnlimited, Action<TimeControl> changed)
        {
            var box = new VisualElement();
            var custom = new VisualElement();
            var options = new List<KeyValuePair<string, string>>();
            if (allowUnlimited) options.Add(Opt("0+0", "Ohne Uhr"));
            foreach (var p in Presets) options.Add(Opt(p.Key, p.Display()));
            options.Add(Opt("custom", "Eigene"));
            bool preset = options.Exists(o => o.Key == current.Key);
            var value = new TimeControl(current.BaseSeconds, current.IncrementSeconds);
            var label = Text("", "small", "muted");
            Action describe = () => label.text = value.Unlimited ? "" : Texts.Category(value.Category) + (value.IncrementSeconds > 0 ? ", " + value.IncrementSeconds + " Sekunden Zugabe pro Zug" : "");
            Action showCustom = () =>
            {
                custom.Clear();
                custom.Add(Range("Minuten", 1, 90, Mathf.Max(1, value.BaseSeconds / 60f), v => Mathf.RoundToInt(v).ToString(), v => { value = new TimeControl(Mathf.RoundToInt(v) * 60, value.IncrementSeconds); describe(); changed(value); }));
                custom.Add(Range("Sekunden Zugabe pro Zug", 0, 60, value.IncrementSeconds, v => Mathf.RoundToInt(v).ToString(), v => { value = new TimeControl(value.BaseSeconds, Mathf.RoundToInt(v)); describe(); changed(value); }));
            };
            box.Add(Chips(options, preset ? current.Key : "custom", key =>
            {
                if (key == "custom") { if (value.Unlimited) value = new TimeControl(600, 5); showCustom(); }
                else { custom.Clear(); var parts = key.Split('+'); value = new TimeControl(int.Parse(parts[0]), int.Parse(parts[1])); }
                describe();
                changed(value);
            }));
            if (!preset) showCustom();
            describe();
            box.Add(label);
            box.Add(custom);
            return box;
        }

        private VisualElement ColorPicker(string current, Action<string> changed)
        {
            return Chips(new[] { Opt(Colors.White, "Weiß"), Opt(Colors.Random, "Zufall"), Opt(Colors.Black, "Schwarz") }, current, changed);
        }

        // ---------- Bildschirmwechsel ----------

        private VisualElement Open(string cssClass, Action back)
        {
            _screens.Clear();
            _onUpdate = null; _onBack = back; _reviewKeys = null; _input.Enabled = false;
            var s = Box("screen");
            if (cssClass != null) s.AddToClassList(cssClass);
            _screens.Add(s);
            _onLayout = () => FitBoard(s);
            s.RegisterCallback<GeometryChangedEvent>(_ => FitBoard(s));
            return s;
        }

        /// <summary>Bildschirm mit Ueberschrift, Zurueck-Schaltflaeche und scrollbarem Inhalt.</summary>
        private ScrollView OpenPage(string title, Action back)
        {
            var s = Open(null, back);
            var head = Box("row");
            head.style.marginBottom = 10;
            head.Add(Text(title, "heading"));
            head.Add(Btn("Zurück", back, "slim"));
            s.Add(head);
            var scroll = With(new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden }, "list");
            s.Add(scroll);
            return scroll;
        }

        private void FitBoard(VisualElement panel)
        {
            var r = panel.worldBound;
            if (float.IsNaN(r.width) || r.width < 1) return;
            float k = _panel.scale;
            if (_portrait) _app.Rig.SetInsets(0, 0, 0, r.height * k); else _app.Rig.SetInsets(r.width * k, 0, 0, 0);
        }

        // ---------- Dialoge und Hinweise ----------

        private VisualElement Dialog(string title, bool closable = true)
        {
            _modal.Clear();
            var scrim = Box("scrim");
            if (closable) scrim.RegisterCallback<PointerDownEvent>(e => { if (e.target == scrim) CloseDialog(); });
            var d = Box("dialog");
            d.Add(Text(title, "heading"));
            scrim.Add(d);
            _modal.Add(scrim);
            return d;
        }

        public void CloseDialog() { _modal.Clear(); _dialogClosed?.Invoke(); _dialogClosed = null; }
        private Action _dialogClosed;

        private void Confirm(string title, string text, string yes, Action action)
        {
            var d = Dialog(title);
            d.Add(Text(text, "text", "muted"));
            var row = Box("row");
            row.style.marginTop = 10;
            row.Add(Btn("Abbrechen", CloseDialog, "flex"));
            row.Add(Btn(yes, () => { CloseDialog(); action(); }, "flex", "primary", "last"));
            d.Add(row);
        }

        public void AskPromotion(Side side, Action<PieceKind> chosen)
        {
            var d = Dialog("Bauer umwandeln");
            var row = Box("row");
            foreach (var kind in new[] { PieceKind.Queen, PieceKind.Rook, PieceKind.Bishop, PieceKind.Knight })
            {
                var k = kind;
                var b = new Button(() => { _dialogClosed = null; CloseDialog(); chosen(k); });
                b.ClearClassList();
                With(b, "promo", "grow").style.backgroundImage = _app.Assets.IconOf(new Piece(side, kind));
                row.Add(b);
            }
            d.Add(row);
            _dialogClosed = () => chosen(PieceKind.None);
        }

        public void Toast(string text, bool bad = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            var t = Text(text, "toast");
            if (bad) t.AddToClassList("bad");
            _toasts.Add(t);
            _toastList.Add(new KeyValuePair<VisualElement, float>(t, Time.unscaledTime + (bad ? 6 : 3.5f)));
            while (_toastList.Count > 3) { _toastList[0].Key.RemoveFromHierarchy(); _toastList.RemoveAt(0); }
        }
    }
}
