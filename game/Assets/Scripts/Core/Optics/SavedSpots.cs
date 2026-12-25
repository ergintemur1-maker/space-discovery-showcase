using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>Sky: a fixed place among the stars (J2000 RA/Dec). Landmark: a fixed direction over the ground (alt/az).</summary>
    public enum SpotKind { Sky, Landmark }

    /// <summary>
    /// A saved telescope spot (spec §3), true to a manual telescope: a fixed place, never a moving object (following a
    /// moving body is the later GoTo upgrade).
    /// </summary>
    public sealed class SavedSpot
    {
        public string Name { get; set; }
        public SpotKind Kind { get; set; }
        /// <summary>Sky spots: J2000 position.</summary>
        public double RaDeg { get; set; }
        public double DecDeg { get; set; }
        /// <summary>Landmark spots: apparent altitude and azimuth (from North through East).</summary>
        public double AltDeg { get; set; }
        public double AzDeg { get; set; }
        /// <summary>The Sun, the Moon or a planet the spot was saved on ("moon", "planet:jupiter"); null otherwise.</summary>
        public string BodyIdAtSave { get; set; }
        public double SavedJdUt { get; set; }
        /// <summary>Where it was saved (a landmark belongs to that place's ground).</summary>
        public string LocationId { get; set; }
    }

    public static class SavedSpots
    {
        public const int Max = 30;
        /// <summary>Saved below this altitude: a landmark.</summary>
        public const double LandmarkBelowAltDeg = 5.0;
        /// <summary>Saved within this much above the roofline (or under it): a landmark.</summary>
        public const double LandmarkAboveMaskDeg = 1.0;
        /// <summary>Aim within this of a moving body (plus its radius): the spot is named after it.</summary>
        public const double BodyNameRadiusDeg = 1.0;
        /// <summary>Aim within this of a named star: "Near Sirius".</summary>
        public const double NearStarRadiusDeg = 5.0;
        /// <summary>A moving body that has gone this far among the stars since the save "has moved on".</summary>
        public const double MovedOnDeg = 0.2;
        public const int MaxNameLength = 32;

        public const string NotUpText = "Not up now.";
        public const string OtherPlaceText = "Saved at another place.";
        public const string MoonMovedText = "The Moon has moved on.";
        public const string SunMovedText = "The Sun has moved on.";
        public const string BodyMovedText = "It has moved on.";

        private static readonly string[] Compass = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };

        /// <summary>
        /// A spot for the telescope's apparent aim at jdUt. A landmark when below 5° or within 1° above the roofline,
        /// else a sky spot. Auto name: "Moon (15 Dec)" on the Sun, Moon or a planet; "Near Sirius" near a named star;
        /// else the direction ("High in the south", "Toward the east" for a landmark). nameOf gives the name the player
        /// knows for a body id (null = none); without it the Sun, Moon and planets use their own names and stars none.
        /// </summary>
        public static SavedSpot Make(Horizontal aim, double jdUt, Location loc, SkySnapshot snapshot, Func<string, string> nameOf = null)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            nameOf = nameOf ?? DefaultName;
            var spot = new SavedSpot { SavedJdUt = jdUt, LocationId = loc.Id };
            if (IsLandmark(aim, loc))
            {
                spot.Kind = SpotKind.Landmark;
                spot.AltDeg = aim.AltDeg;
                spot.AzDeg = Coords.Norm360(aim.AzDeg);
                spot.Name = "Toward the " + Direction(aim.AzDeg);
                return spot;
            }

            spot.Kind = SpotKind.Sky;
            var eq = Coords.HorizontalToJ2000(new Horizontal(Unrefract(aim.AltDeg), aim.AzDeg), jdUt, loc);
            spot.RaDeg = eq.RaDeg;
            spot.DecDeg = eq.DecDeg;

            var bodies = snapshot?.Bodies;
            SkyBody moving = null, star = null;
            double movingSep = double.MaxValue, starSep = double.MaxValue;
            string starName = null;
            if (bodies != null)
                for (int i = 0; i < bodies.Count; i++)
                {
                    var b = bodies[i];
                    if (b.Horizontal.AltDeg <= 0.0) continue;
                    double sep = Coords.SeparationDeg(aim, b.Horizontal);
                    if (b.Type == BodyType.Star)
                    {
                        if (sep > NearStarRadiusDeg || sep >= starSep) continue;
                        var n = nameOf(b.Id);
                        if (string.IsNullOrEmpty(n)) continue;
                        star = b; starSep = sep; starName = n;
                    }
                    else if (sep <= BodyNameRadiusDeg + b.AngularDiameterArcsec / 7200.0 && sep < movingSep)
                    {
                        moving = b; movingSep = sep;
                    }
                }

            string date = loc.JdUtToLocal(jdUt).ToString("d MMM", CultureInfo.InvariantCulture);
            if (moving != null)
            {
                spot.BodyIdAtSave = moving.Id;
                var n = nameOf(moving.Id);
                spot.Name = (string.IsNullOrEmpty(n) ? Where(aim) : n) + " (" + date + ")";
            }
            else if (star != null) spot.Name = "Near " + starName;
            else spot.Name = Where(aim);
            return spot;
        }

        /// <summary>Saved below 5° or within 1° above (or under) the roofline.</summary>
        public static bool IsLandmark(Horizontal aim, Location loc) =>
            aim.AltDeg < LandmarkBelowAltDeg || aim.AltDeg <= loc.MaskAltAt(aim.AzDeg) + LandmarkAboveMaskDeg;

        /// <summary>
        /// Where spot points at jdUt from loc (apparent aim). Up: above the horizon and the roofline (always for a
        /// landmark), so the telescope may go. A sky spot below the horizon or the roofline is not up ("Not up now.":
        /// the telescope must not go). One saved on a moving body that has since moved says so ("The Moon has moved
        /// on.") and still goes to the fixed place. A spot saved at another location (LocationId) is not up there
        /// ("Saved at another place."); one without a LocationId counts as saved here.
        /// </summary>
        public static (Horizontal Aim, bool Up, string Message) Resolve(SavedSpot spot, double jdUt, Location loc)
        {
            if (spot == null) throw new ArgumentNullException(nameof(spot));
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            bool here = spot.LocationId == null || spot.LocationId == loc.Id;
            if (spot.Kind == SpotKind.Landmark) return (new Horizontal(spot.AltDeg, spot.AzDeg), here, here ? null : OtherPlaceText);

            double jdTT = AstroTime.TT(jdUt);
            var date = Precession.J2000ToDate(new Equatorial(spot.RaDeg, spot.DecDeg), jdTT);
            var h = Coords.FromHourAngle(AstroTime.LstDeg(jdUt, loc.LonDegEast) - date.RaDeg, date.DecDeg, loc.LatDeg);
            var aim = new Horizontal(h.AltDeg + Coords.RefractionDeg(h.AltDeg), h.AzDeg);
            if (!here) return (aim, false, OtherPlaceText);
            bool up = aim.AltDeg > 0.0 && aim.AltDeg > loc.MaskAltAt(aim.AzDeg);
            if (!up) return (aim, false, NotUpText);
            return (aim, true, MovedOn(spot, jdUt, loc) ? MovedText(spot.BodyIdAtSave) : null);
        }

        /// <summary>The body the spot was saved on has moved among the stars by MovedOnDeg or more since the save.</summary>
        public static bool MovedOn(SavedSpot spot, double jdUt, Location loc)
        {
            if (spot?.BodyIdAtSave == null) return false;
            var then = Find(SkyModel.SolarSystem(spot.SavedJdUt, loc, 1.0), spot.BodyIdAtSave);
            var now = Find(SkyModel.SolarSystem(jdUt, loc, 1.0), spot.BodyIdAtSave);
            return then != null && now != null && Coords.SeparationDeg(then.Position, now.Position) >= MovedOnDeg;
        }

        public static string MovedText(string bodyId) =>
            bodyId == "moon" ? MoonMovedText : bodyId == "sun" ? SunMovedText : BodyMovedText;

        /// <summary>Adds spot (a name already used gets " 2", " 3"...); false when the list is full (Max).</summary>
        public static bool Add(List<SavedSpot> spots, SavedSpot spot)
        {
            if (spots == null) throw new ArgumentNullException(nameof(spots));
            if (spot == null || spots.Count >= Max) return false;
            spot.Name = Unique(spots, Clean(spot.Name) ?? "Spot", null);
            spots.Add(spot);
            return true;
        }

        /// <summary>Renames spot (trimmed, at most MaxNameLength; blank keeps the old name). False when unchanged.</summary>
        public static bool Rename(List<SavedSpot> spots, SavedSpot spot, string name)
        {
            var n = Clean(name);
            if (spot == null || n == null || n == spot.Name) return false;
            spot.Name = spots != null ? Unique(spots, n, spot) : n;
            return true;
        }

        private static string Clean(string name)
        {
            if (name == null) return null;
            var t = name.Trim();
            if (t.Length == 0) return null;
            return t.Length > MaxNameLength ? t.Substring(0, MaxNameLength).TrimEnd() : t;
        }

        private static string Unique(List<SavedSpot> spots, string name, SavedSpot self)
        {
            string n = name;
            for (int k = 2; Taken(spots, n, self); k++) n = name + " " + k;
            return n;
        }

        private static bool Taken(List<SavedSpot> spots, string n, SavedSpot self)
        {
            foreach (var s in spots) if (!ReferenceEquals(s, self) && s != null && s.Name == n) return true;
            return false;
        }

        /// <summary>Names of the Sun, the Moon and the planets from their ids; null for anything else.</summary>
        public static string DefaultName(string bodyId)
        {
            if (bodyId == "sun") return "Sun";
            if (bodyId == "moon") return "Moon";
            if (bodyId != null && bodyId.StartsWith("planet:", StringComparison.Ordinal) && bodyId.Length > 7)
                return char.ToUpperInvariant(bodyId[7]) + bodyId.Substring(8);
            return null;
        }

        /// <summary>"North", "southeast"... for an azimuth (8 points).</summary>
        public static string Direction(double azDeg) => Compass[(int)Math.Floor(Coords.Norm360(azDeg + 22.5) / 45.0) % 8];

        // "Overhead", "High in the south", "In the east", "Low in the west".
        private static string Where(Horizontal aim)
        {
            if (aim.AltDeg >= 80.0) return "Overhead";
            string d = Direction(aim.AzDeg);
            if (aim.AltDeg >= 50.0) return "High in the " + d;
            if (aim.AltDeg >= 20.0) return "In the " + d;
            return "Low in the " + d;
        }

        // Apparent (refracted) altitude to true: refraction is given for the true altitude, so iterate.
        private static double Unrefract(double apparentAltDeg)
        {
            double t = apparentAltDeg;
            for (int i = 0; i < 4; i++) t = apparentAltDeg - Coords.RefractionDeg(t);
            return t;
        }

        private static SkyBody Find(List<SkyBody> bodies, string id)
        {
            foreach (var b in bodies) if (b.Id == id) return b;
            return null;
        }
    }
}
