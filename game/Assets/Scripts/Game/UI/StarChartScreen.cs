using System;
using System.Collections.Generic;
using System.Globalization;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>A VisualElement that paints itself through a callback (the chart map and the sketch panel).</summary>
    public sealed class PaintedElement : VisualElement
    {
        public Action<MeshGenerationContext, Rect> Paint;

        public PaintedElement()
        {
            generateVisualContent += ctx => Paint?.Invoke(ctx, contentRect);
        }
    }

    /// <summary>
    /// The star chart: a pannable (drag) and zoomable (wheel, +/-) stereographic map of the stars up to 5.5 with the
    /// constellation lines and names, over a light RA/Dec grid. It opens where the player last left it (saved per game in
    /// PlayerProgress.ChartCentre; a new game starts due south at 45 degrees up), never on the current aim: right after
    /// logging the aim IS the object, and that would give the answer away. The entry's latest sketch sits beside it at the same scale. Clicking the chart calls
    /// StarChart.Match: "Found it." / "Not here." / "Nothing on the chart here.", and a one-line "That's Betelgeuse."
    /// when a curated star's name was learned. Opens only for a logbook entry (arg = its number); with none, shows
    /// "Pick an object first." and a picker. Works without a UIDocument (tests call ClickEquatorial and friends).
    /// Meteor mode (arg "meteors", or the picker's Meteors button): the meteors noted tonight are drawn as arrows with a
    /// faint line traced back behind each; a click where they meet calls MeteorSighting.Trace (identifies the shower).
    /// </summary>
    public sealed class StarChartScreen : MonoBehaviour, IScreen
    {
        public const string Id = "chart";
        public const double DefaultFovDeg = 50.0;
        public const float ClickSlopPx = 5f;
        public const string MeteorsArg = "meteors";
        public const string MeteorsButton = "Meteors";
        /// <summary>How far back each noted meteor's path is traced on the chart, degrees.</summary>
        public const double TraceBackDeg = 40.0;

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo, _picker;
        private PaintedElement _map, _sketch;
        private Label _title, _message, _nameLine, _noSketch, _tries;
        private ChartProjection _proj = new ChartProjection(0, 0, DefaultFovDeg);
        private ChartMath.ConstellationData _constellations;
        private List<StarRecord> _stars;
        private List<ChartMath.NamedStar> _named = new List<ChartMath.NamedStar>();

        private bool _down, _dragged;
        private Vector2 _downPos;

        public bool IsOpen { get; private set; }
        /// <summary>Number of the logbook entry being charted (0 = none picked).</summary>
        public int Selected { get; private set; }
        /// <summary>Tracing tonight's meteors instead of charting an entry.</summary>
        public bool MeteorMode { get; private set; }
        /// <summary>The last meteor-mode click (null when none).</summary>
        public TraceResult LastTrace { get; private set; }
        public string Message { get; private set; } = "";
        public string NameLine { get; private set; } = "";
        public ChartProjection Projection => _proj;
        /// <summary>"Tries left: N" for the picked entry tonight ("" with none picked).</summary>
        public string TriesText { get; private set; } = "";

        private bool Blocked(GameRoot root)
        {
            var e = Selected != 0 ? root.Progress.Logbook.Find(Selected) : null;
            return e != null && TriesLeftFor(root, e) == 0;
        }

        // Tries follow the entry's night (career or Live), never the mode: switching gives no fresh tries.
        private static int TriesLeftFor(GameRoot root, LogEntry entry) => StarChart.TriesLeft(entry, root.Live.ChartNight(entry));
        public ChartMatchResult LastResult { get; private set; }
        public List<string> PickerTitles { get; private set; } = new List<string>();

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc) { document = doc; Listen(); Bind(); }

        private void OnEnable()
        {
            UiScreens.Register(Id, this);
            Listen();
            Bind();
        }

        private void OnDisable()
        {
            UiScreens.Unregister(Id, this);
            GameRoot.EntryDeleted -= OnEntryDeleted;
            IsOpen = false;
        }

        private void Listen()
        {
            GameRoot.EntryDeleted -= OnEntryDeleted;
            GameRoot.EntryDeleted += OnEntryDeleted;
        }

        // The picked entry was deleted: back to the picker.
        private void OnEntryDeleted(int number)
        {
            if (this == null) { GameRoot.EntryDeleted -= OnEntryDeleted; return; } // destroyed without OnDisable (edit mode)
            if (Selected != number) return;
            Selected = 0;
            Message = ResearchText.PickFirst;
            NameLine = "";
            LastResult = null;
            Push();
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _root = r.Q<VisualElement>("chart-root");
            _title = r.Q<Label>("title");
            _message = r.Q<Label>("message");
            _nameLine = r.Q<Label>("nameline");
            _noSketch = r.Q<Label>("nosketch");
            _tries = r.Q<Label>("tries");
            _picker = r.Q<VisualElement>("picker");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            var zin = r.Q<Button>("zoomin");
            if (zin != null) zin.clicked += () => Zoom(1.0 / 1.4);
            var zout = r.Q<Button>("zoomout");
            if (zout != null) zout.clicked += () => Zoom(1.4);

            var mapHost = r.Q<VisualElement>("map");
            if (mapHost != null)
            {
                _map = new PaintedElement { name = "mapcanvas" };
                _map.style.flexGrow = 1;
                _map.Paint = PaintMap;
                mapHost.Add(_map);
                _map.RegisterCallback<PointerDownEvent>(OnDown);
                _map.RegisterCallback<PointerMoveEvent>(OnMove);
                _map.RegisterCallback<PointerUpEvent>(OnUp);
                _map.RegisterCallback<WheelEvent>(OnWheel);
                _map.RegisterCallback<GeometryChangedEvent>(_ => { SyncSize(); _map.MarkDirtyRepaint(); });
            }
            var sk = r.Q<VisualElement>("sketch");
            if (sk != null)
            {
                _sketch = new PaintedElement { name = "sketchcanvas" };
                _sketch.style.flexGrow = 1;
                _sketch.Paint = PaintSketch;
                sk.Add(_sketch);
            }
            Push();
        }

        // ---- opening ----

        /// <summary>arg = a logbook entry number, or null (shows the picker).</summary>
        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            EnsureData(root);
            Selected = 0;
            MeteorMode = false;
            LastTrace = null;
            if (arg == MeteorsArg) { OpenMeteors(root); return; }
            GuideHooks.Raise(GuideEvent.ChartOpened, root);
            if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && root.Progress.Logbook.Find(n) != null)
                Selected = n;
            Message = Selected == 0 ? ResearchText.PickFirst : (Blocked(root) ? ResearchText.TryAgainNextNight : "");
            NameLine = "";
            LastResult = null;
            _named = ChartMath.NamedStars(root.Content, root.Catalog, root.Progress.KnownNames);
            var centre = OpeningCentre(root);
            _proj.SetCentre(centre.RaDeg, centre.DecDeg);
            _proj.SetFov(DefaultFovDeg);
            IsOpen = true;
            UiScreens.Close(UiScreens.LogbookId); // the chart replaces the logbook on screen
            Push();
            UiScreens.NotifyOpened(Id);
        }

        private void OpenMeteors(GameRoot root)
        {
            MeteorMode = true;
            var notes = TonightsNotes(root);
            Message = notes.Count < MeteorSighting.NeedMeteors ? MeteorSighting.NeedMoreText : MeteorSighting.ClickTipText;
            NameLine = "";
            LastResult = null;
            _named = ChartMath.NamedStars(root.Content, root.Catalog, root.Progress.KnownNames);
            var centre = notes.Count > 0 ? NotesCentre(notes) : OpeningCentre(root);
            _proj.SetCentre(centre.RaDeg, centre.DecDeg);
            _proj.SetFov(MeteorFovDeg);
            IsOpen = true;
            UiScreens.Close(UiScreens.LogbookId);
            Push();
            UiScreens.NotifyOpened(Id);
        }

        /// <summary>Meteor mode opens wider: the paths and the point they come from fit on one view.</summary>
        public const double MeteorFovDeg = 80.0;

        /// <summary>The meteors noted tonight at the current location.</summary>
        public static List<MeteorNote> TonightsNotes(GameRoot root)
        {
            var loc = root.CurrentLocation;
            return MeteorSighting.NotesFor(root.Progress, MeteorShowers.NightKey(root.NowJdUt, loc), loc.Id);
        }

        // The middle of the noted paths (J2000).
        private static Equatorial NotesCentre(List<MeteorNote> notes)
        {
            var sum = new Vec3d(0, 0, 0);
            foreach (var n in notes) sum = sum + MeteorShowers.Vec(n.Start) + MeteorShowers.Vec(n.End);
            return MeteorShowers.Eq(sum);
        }

        public void Close()
        {
            if (!IsOpen) return;
            RememberCentre();
            IsOpen = false;
            _down = false;
            Push();
            UiScreens.NotifyClosed(Id);
        }

        /// <summary>Picks the entry from the picker.</summary>
        public void Select(int number)
        {
            var root = Root;
            if (root == null || root.Progress.Logbook.Find(number) == null) return;
            Selected = number;
            MeteorMode = false;
            Message = Blocked(root) ? ResearchText.TryAgainNextNight : "";
            NameLine = "";
            LastResult = null;
            Push();
        }

        private void EnsureData(GameRoot root)
        {
            if (_constellations == null)
            {
                var asset = Resources.Load<TextAsset>("Data/constellations");
                _constellations = asset != null ? ChartMath.ConstellationData.Parse(asset.text) : new ChartMath.ConstellationData();
            }
            if (_stars == null || _starsCatalog != root.Catalog)
            {
                _starsCatalog = root.Catalog;
                _stars = new List<StarRecord>();
                foreach (var s in root.Catalog.Stars) if (s.VMag <= StarChart.ChartMagLimit) _stars.Add(s);
            }
        }

        private StarCatalog _starsCatalog;

        /// <summary>Where a brand-new game's chart opens: due south, 45 degrees up, at that time and place (J2000).</summary>
        public static readonly Horizontal DefaultAim = new Horizontal(45.0, 180.0);

        public static Equatorial DefaultCentre(double jdUt, Location loc) => Coords.HorizontalToJ2000(DefaultAim, jdUt, loc);

        /// <summary>The saved chart centre of this game, or DefaultCentre for a game that never opened the chart.</summary>
        public static Equatorial OpeningCentre(GameRoot root) =>
            root.Progress.ChartCentre ?? DefaultCentre(root.NowJdUt, root.CurrentLocation);

        /// <summary>Stores the current centre in the progress (saved with the game).</summary>
        private void RememberCentre()
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            var c = new Equatorial(_proj.CentreRaDeg, _proj.CentreDecDeg);
            var old = root.Progress.ChartCentre;
            if (old.HasValue && old.Value.RaDeg == c.RaDeg && old.Value.DecDeg == c.DecDeg) return;
            root.Progress.ChartCentre = c;
            root.Save();
        }

        // ---- interaction ----

        public void Zoom(double factor)
        {
            _proj.SetFov(_proj.FovDeg * factor);
            Repaint();
        }

        /// <summary>The chart click: StarChart.Match on the selected entry. Saves. Returns null when no entry is picked.</summary>
        public ChartMatchResult ClickEquatorial(Equatorial clicked)
        {
            var root = Root;
            if (root == null || root.Progress == null) return null;
            if (MeteorMode) { TraceClick(root, clicked); return null; }
            var entry = Selected != 0 ? root.Progress.Logbook.Find(Selected) : null;
            if (entry == null || entry.Observations.Count == 0)
            {
                Message = ResearchText.PickFirst;
                NameLine = "";
                Push();
                return null;
            }
            var result = StarChart.Click(entry, clicked, root.Progress, root.Content, root.Catalog, root.Live.ChartNight(entry));
            LastResult = result;
            Message = ResearchText.ChartMessage(result);
            NameLine = ResearchText.ChartNameLine(result) ?? "";
            if (result.Matched) _named = ChartMath.NamedStars(root.Content, root.Catalog, root.Progress.KnownNames);
            if (!result.Blocked) root.Save(); // a match, or a changed miss counter
            Push();
            if (result.Matched && entry.LearnedNames != null && entry.LearnedNames.Count > 0) GuideHooks.Raise(GuideEvent.NamedStar, root);
            return result;
        }

        /// <summary>Meteor mode: MeteorSighting.Trace at clicked; a new shower saves and shows its card.</summary>
        public TraceResult TraceClick(GameRoot root, Equatorial clicked)
        {
            var r = MeteorSighting.Trace(root.Progress, root.Content, clicked, root.NowJdUt, root.CurrentLocation, root.IsLive);
            LastTrace = r;
            Message = r.Message;
            NameLine = "";
            if (r.Sighting != null)
            {
                root.Save();
                if (r.Sighting.CardTitle == null && r.Sighting.MoneyDelta > 0) Message = LiveSky.PaidText(r.Sighting.MoneyDelta);
                if (r.Sighting.CardTitle != null)
                {
                    var card = FindFirstObjectByType<CongratsCard>();
                    if (card != null) card.Show(r.Sighting.CardTitle, r.Sighting.CardLine, r.Sighting.ArticleId);
                }
            }
            Push();
            return r;
        }

        /// <summary>Opens meteor mode from the picker.</summary>
        public void SelectMeteors()
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            Selected = 0;
            MeteorMode = true;
            LastTrace = null;
            var notes = TonightsNotes(root);
            Message = notes.Count < MeteorSighting.NeedMeteors ? MeteorSighting.NeedMoreText : MeteorSighting.ClickTipText;
            NameLine = "";
            if (notes.Count > 0) { var c = NotesCentre(notes); _proj.SetCentre(c.RaDeg, c.DecDeg); _proj.SetFov(MeteorFovDeg); }
            Push();
        }

        /// <summary>A click at a point of the chart view (pixels from its top-left).</summary>
        public ChartMatchResult ClickScreen(double sx, double sy) => ClickEquatorial(_proj.FromScreen(sx, sy));

        private void OnDown(PointerDownEvent e)
        {
            if (e.button != GameControls.ChartDrag.UiButton) return; // a drag moves the chart, a click points (ChartClick)
            _down = true;
            _dragged = false;
            _downPos = e.localPosition;
            _map.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (!_down) return;
            var pos = (Vector2)e.localPosition;
            if (!_dragged && (pos - _downPos).magnitude < ClickSlopPx) return;
            _dragged = true;
            var d = (Vector2)e.deltaPosition;
            _proj.Pan(d.x, d.y);
            Repaint();
            e.StopPropagation();
        }

        private void OnUp(PointerUpEvent e)
        {
            if (!_down) return;
            _down = false;
            if (_map.HasPointerCapture(e.pointerId)) _map.ReleasePointer(e.pointerId);
            if (!_dragged && e.button == GameControls.ChartClick.UiButton)
            {
                SyncSize();
                ClickScreen(e.localPosition.x, e.localPosition.y);
            }
            else RememberCentre();
            e.StopPropagation();
        }

        private void OnWheel(WheelEvent e)
        {
            float d = GameControls.ChartScroll.Scroll(e);
            if (d == 0f) return;
            Zoom(d > 0 ? 1.15 : 1.0 / 1.15);
            e.StopPropagation();
        }

        private void SyncSize()
        {
            if (_map == null) return;
            var rc = _map.contentRect;
            if (rc.width > 1 && rc.height > 1) { _proj.Width = rc.width; _proj.Height = rc.height; }
        }

        private void Repaint()
        {
            _map?.MarkDirtyRepaint();
            _sketch?.MarkDirtyRepaint();
        }

        // ---- painting ----

        private static readonly Color StarColour = SketchPainter.StarColour;
        private static readonly Color LineColour = new Color(0.45f, 0.55f, 0.75f, 0.55f);
        private static readonly Color LabelColour = new Color(0.55f, 0.62f, 0.78f, 0.8f);
        private static readonly Color NameColour = new Color(1f, 0.92f, 0.62f, 1f);
        private static readonly Color MarkColour = new Color(0.55f, 0.95f, 0.6f, 0.95f);
        private static readonly Color GridColour = new Color(0.6f, 0.62f, 0.7f, 0.16f);
        private static readonly Color GridLabelColour = new Color(0.6f, 0.62f, 0.7f, 0.5f);
        private const double GridSampleDeg = 2.0;

        /// <summary>Light RA/Dec grid (J2000) with hour and degree labels, under everything else.</summary>
        private void PaintGrid(MeshGenerationContext ctx, Rect rect)
        {
            var p = ctx.painter2D;
            ChartMath.GridSteps(_proj.FovDeg, out double raStepH, out double decStep);
            p.strokeColor = GridColour;
            p.lineWidth = 1f;
            p.BeginPath();
            // hour circles (meridians), pole to pole
            for (double h = 0; h < 24.0 - 1e-9; h += raStepH)
                for (double d = -88.0; d < 88.0 - 1e-9; d += GridSampleDeg)
                    GridSegment(p, rect, h * 15.0, d, h * 15.0, Math.Min(88.0, d + GridSampleDeg));
            // declination circles
            for (double d = -80.0; d <= 80.0 + 1e-9; d += decStep)
                for (double ra = 0; ra < 360.0 - 1e-9; ra += GridSampleDeg)
                    GridSegment(p, rect, ra, d, ra + GridSampleDeg, d);
            p.Stroke();

            // labels: hours along the grid declination nearest the centre, degrees along the nearest hour circle
            double labelDec = Math.Round(_proj.CentreDecDeg / decStep) * decStep;
            labelDec = Math.Max(-80.0, Math.Min(80.0, labelDec));
            for (double h = 0; h < 24.0 - 1e-9; h += raStepH)
            {
                if (!_proj.ToScreen(h * 15.0, labelDec, out double sx, out double sy)) continue;
                if (sx < 0 || sy < 0 || sx > rect.width - 24 || sy > rect.height - 14) continue;
                ctx.DrawText(ChartMath.RaGridLabel(h), new Vector2((float)sx + 3f, (float)sy + 2f), 11f, GridLabelColour);
            }
            double labelRa = Math.Round(_proj.CentreRaDeg / (raStepH * 15.0)) * raStepH * 15.0;
            for (double d = -80.0; d <= 80.0 + 1e-9; d += decStep)
            {
                if (!_proj.ToScreen(labelRa, d, out double sx, out double sy)) continue;
                if (sx < 0 || sy < 0 || sx > rect.width - 30 || sy > rect.height - 14) continue;
                ctx.DrawText(ChartMath.DecGridLabel(d), new Vector2((float)sx + 3f, (float)sy - 14f), 11f, GridLabelColour);
            }
        }

        private void GridSegment(Painter2D p, Rect rect, double ra1, double dec1, double ra2, double dec2)
        {
            if (!ChartMath.ProjectSegment(_proj, ra1, dec1, ra2, dec2, out double x1, out double y1, out double x2, out double y2)) return;
            if (!SegmentTouches(rect, x1, y1, x2, y2)) return;
            p.MoveTo(new Vector2((float)x1, (float)y1));
            p.LineTo(new Vector2((float)x2, (float)y2));
        }

        private void PaintMap(MeshGenerationContext ctx, Rect rect)
        {
            if (_stars == null || rect.width < 2 || rect.height < 2) return;
            _proj.Width = rect.width;
            _proj.Height = rect.height;
            var p = ctx.painter2D;

            PaintGrid(ctx, rect);

            // constellation lines
            if (_constellations != null)
            {
                p.strokeColor = LineColour;
                p.lineWidth = 1f;
                p.BeginPath();
                foreach (var line in _constellations.Lines)
                {
                    for (int i = 0; i + 1 < line.Length; i++)
                    {
                        if (!ChartMath.ProjectSegment(_proj, line[i][0], line[i][1], line[i + 1][0], line[i + 1][1],
                                out double x1, out double y1, out double x2, out double y2)) continue;
                        if (!SegmentTouches(rect, x1, y1, x2, y2)) continue;
                        p.MoveTo(new Vector2((float)x1, (float)y1));
                        p.LineTo(new Vector2((float)x2, (float)y2));
                    }
                }
                p.Stroke();
            }

            // stars
            p.fillColor = StarColour;
            foreach (var s in _stars)
            {
                if (!_proj.ToScreen(s.RaDeg, s.DecDeg, out double sx, out double sy)) continue;
                if (sx < -6 || sy < -6 || sx > rect.width + 6 || sy > rect.height + 6) continue;
                float r = ChartMath.StarRadius(s.VMag);
                p.BeginPath();
                if (r < 1.8f) SketchPainter.Poly(p, (float)sx, (float)sy, r, 4);
                else SketchPainter.Poly(p, (float)sx, (float)sy, r, 10);
                p.Fill();
            }

            // constellation names
            if (_constellations != null && _constellations.Labels != null)
            {
                foreach (var l in _constellations.Labels)
                {
                    if (!_proj.ToScreen(l.Ra, l.Dec, out double sx, out double sy)) continue;
                    if (sx < 0 || sy < 0 || sx > rect.width - 20 || sy > rect.height - 14) continue;
                    ctx.DrawText(l.Name, new Vector2((float)sx - l.Name.Length * 3.2f, (float)sy - 7f), 13f, LabelColour);
                }
            }

            // names of known curated stars
            foreach (var n in _named)
            {
                if (!_proj.ToScreen(n.RaDeg, n.DecDeg, out double sx, out double sy)) continue;
                if (sx < 0 || sy < 0 || sx > rect.width - 20 || sy > rect.height - 14) continue;
                ctx.DrawText(n.Name, new Vector2((float)sx + 7f, (float)sy - 8f), 15f, NameColour);
            }

            var root = Root;
            if (MeteorMode && root != null && root.Progress != null) PaintMeteors(p, rect, TonightsNotes(root));

            // the spot already marked on this entry
            var entry = root != null && root.Progress != null && Selected != 0 ? root.Progress.Logbook.Find(Selected) : null;
            if (entry != null && entry.ChartPosition.HasValue)
            {
                var cp = entry.ChartPosition.Value;
                if (_proj.ToScreen(cp.RaDeg, cp.DecDeg, out double sx, out double sy))
                {
                    p.strokeColor = MarkColour;
                    p.lineWidth = 1.5f;
                    p.BeginPath();
                    p.Arc(new Vector2((float)sx, (float)sy), 11f, 0f, 360f);
                    p.Stroke();
                }
            }
        }

        private static readonly Color MeteorColour = new Color(1f, 0.85f, 0.45f, 0.95f);
        private static readonly Color TraceColour = new Color(1f, 0.85f, 0.45f, 0.3f);

        /// <summary>Each noted meteor: its path as an arrow, and a faint line traced back behind it.</summary>
        private void PaintMeteors(Painter2D p, Rect rect, List<MeteorNote> notes)
        {
            const double step = 2.0;
            foreach (var n in notes)
            {
                Vec3d a = MeteorShowers.Vec(n.Start), b = MeteorShowers.Vec(n.End);
                double len = Coords.SeparationDeg(n.Start, n.End);
                if (len < 1e-6) continue;
                var dir = (b - a * Math.Cos(len * Math.PI / 180.0)).Normalized();
                // Points along the great circle: f degrees from the start, negative = traced back.
                Equatorial At(double f)
                {
                    double t = f * Math.PI / 180.0;
                    return MeteorShowers.Eq(a * Math.Cos(t) + dir * Math.Sin(t));
                }
                p.lineWidth = 1f;
                p.strokeColor = TraceColour;
                p.BeginPath();
                for (double f = -TraceBackDeg; f < 0.0; f += step) Segment(p, rect, At(f), At(Math.Min(0.0, f + step)));
                p.Stroke();
                p.lineWidth = 2f;
                p.strokeColor = MeteorColour;
                p.BeginPath();
                for (double f = 0.0; f < len; f += step) Segment(p, rect, At(f), At(Math.Min(len, f + step)));
                p.Stroke();
                // arrow head at the end
                var before = At(Math.Max(0.0, len - 1.0));
                if (_proj.ToScreen(n.End.RaDeg, n.End.DecDeg, out double ex, out double ey)
                    && _proj.ToScreen(before.RaDeg, before.DecDeg, out double bx, out double by))
                {
                    var d = new Vector2((float)(ex - bx), (float)(ey - by));
                    if (d.sqrMagnitude > 1e-6f)
                    {
                        d.Normalize();
                        var nrm = new Vector2(-d.y, d.x);
                        var tip = new Vector2((float)ex, (float)ey);
                        p.fillColor = MeteorColour;
                        p.BeginPath();
                        p.MoveTo(tip);
                        p.LineTo(tip - d * 9f + nrm * 4f);
                        p.LineTo(tip - d * 9f - nrm * 4f);
                        p.ClosePath();
                        p.Fill();
                    }
                }
            }
        }

        private void Segment(Painter2D p, Rect rect, Equatorial a, Equatorial b)
        {
            if (!ChartMath.ProjectSegment(_proj, a.RaDeg, a.DecDeg, b.RaDeg, b.DecDeg, out double x1, out double y1, out double x2, out double y2)) return;
            if (!SegmentTouches(rect, x1, y1, x2, y2)) return;
            p.MoveTo(new Vector2((float)x1, (float)y1));
            p.LineTo(new Vector2((float)x2, (float)y2));
        }

        private static bool SegmentTouches(Rect r, double x1, double y1, double x2, double y2)
        {
            if (x1 < 0 && x2 < 0) return false;
            if (y1 < 0 && y2 < 0) return false;
            if (x1 > r.width && x2 > r.width) return false;
            if (y1 > r.height && y2 > r.height) return false;
            return true;
        }

        /// <summary>The selected entry's latest observation (null when none).</summary>
        public Observation LatestObservation()
        {
            var root = Root;
            var entry = root != null && root.Progress != null && Selected != 0 ? root.Progress.Logbook.Find(Selected) : null;
            if (entry == null || entry.Observations.Count == 0) return null;
            var latest = entry.Observations[0];
            foreach (var o in entry.Observations) if (o.JdUt > latest.JdUt) latest = o;
            return latest;
        }

        /// <summary>
        /// The sketch panel: the star pattern round the object (the crosshair), at the chart's current scale, East left.
        /// It shows what surrounds the object, not where on the chart it is.
        /// </summary>
        private void PaintSketch(MeshGenerationContext ctx, Rect rect) =>
            SketchPainter.Paint(ctx, rect, LatestObservation(), (float)(_proj.PxPerUnit * Math.PI / 180.0));

        // ---- UI state ----

        private void Push()
        {
            if (_root != null) _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            var root = Root;
            PickerTitles = new List<string>();
            if (!IsOpen || root == null || root.Progress == null) return;
            var entry = Selected != 0 ? root.Progress.Logbook.Find(Selected) : null;
            int notes = TonightsNotes(root).Count;
            bool picking = entry == null && !MeteorMode;
            if (picking)
            {
                foreach (var e in root.Progress.Logbook.Entries) PickerTitles.Add("Object #" + e.Number); // titles only, never a name
                if (notes > 0) PickerTitles.Add(MeteorsButton);
            }
            TriesText = entry != null ? ResearchText.TriesLeft(TriesLeftFor(root, entry)) : "";
            if (_root == null) return;
            if (_title != null) _title.text = MeteorMode ? "Star chart — " + MeteorsButton
                : entry != null ? "Star chart — " + UiText.EntryTitle(entry, root.Progress, root.Content) : "Star chart";
            if (_message != null) _message.text = Message;
            if (_nameLine != null) _nameLine.text = NameLine;
            if (_tries != null) _tries.text = TriesText;
            SyncSize();
            Repaint();

            if (_picker != null)
            {
                _picker.Clear();
                _picker.style.display = picking ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (picking)
            {
                foreach (var e in root.Progress.Logbook.Entries)
                {
                    string title = "Object #" + e.Number;
                    if (_picker == null) continue;
                    int number = e.Number;
                    var b = new Button(() => Select(number)) { text = title };
                    b.AddToClassList("btn");
                    _picker.Add(b);
                }
                if (notes > 0 && _picker != null)
                {
                    var mb = new Button(SelectMeteors) { text = MeteorsButton };
                    mb.AddToClassList("btn");
                    _picker.Add(mb);
                }
                if (root.Progress.Logbook.Entries.Count == 0 && notes == 0 && _picker != null)
                {
                    var l = new Label("Nothing logged yet.");
                    l.AddToClassList("line-dim");
                    _picker.Add(l);
                }
            }
            if (_noSketch != null)
            {
                var obs = LatestObservation();
                _noSketch.style.display = entry != null && obs != null && obs.Sketch.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
    }
}
