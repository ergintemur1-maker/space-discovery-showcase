using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public sealed class SkyModel
    {
        private static readonly double[] PlanetBv = { 0.93, 0.82, 1.36, 0.83, 1.04 }; // Mercury, Venus, Mars, Jupiter, Saturn
        private readonly StarCatalog _catalog;

        /// <summary>Sun, Moon and the five planets come first in a snapshot's Bodies; the catalogue stars follow.</summary>
        public const int SolarSystemCount = 7;

        private readonly Dictionary<int, VariableStar> _variableAt = new Dictionary<int, VariableStar>(); // catalogue index -> variable star

        public SkyModel(StarCatalog catalog)
        {
            _catalog = catalog;
            var stars = catalog.Stars;
            for (int i = 0; i < stars.Count; i++)
            {
                var v = VariableStars.Find(stars[i].Hr);
                if (v != null) _variableAt[i] = v;
            }
        }

        public SkySnapshot At(double jdUt, Location loc)
        {
            double jdTT = AstroTime.TT(jdUt);
            double lst = AstroTime.LstDeg(jdUt, loc.LonDegEast);
            var prec = new Precession.Matrix(jdTT);
            var list = new List<SkyBody>(_catalog.Stars.Count + 8);
            // Eclipses: the eclipsed Moon's light (worked out once for the snapshot) and the Sun's covered share (Sun up only).
            double moonLight = Eclipses.LunarLight(jdUt);
            list.AddRange(SolarSystem(jdUt, loc, moonLight));
            var sun = list[0];
            var moon = list[1];
            double obsc = sun.Horizontal.AltDeg > -1.0 ? Eclipses.SolarObscuration(jdUt, loc) : 0.0;

            var stars = _catalog.Stars;
            for (int i = 0; i < stars.Count; i++)
            {
                var s = stars[i];
                var eq = new Equatorial(s.RaDeg, s.DecDeg);
                double mag = _variableAt.TryGetValue(i, out var v) ? VariableStars.Magnitude(v, s.VMag, jdUt) : s.VMag;
                list.Add(Make("hr:" + s.Hr, BodyType.Star, eq, Apparent(prec.ToDate(eq), lst, loc), mag, s.Bv, 0.0, 1.0));
            }

            return new SkySnapshot
            {
                JdUt = jdUt,
                Location = loc,
                Bodies = list,
                Sun = sun,
                Moon = moon,
                EffectiveNelm = Optics.EffectiveNelm(loc.BaseNelm, sun.Horizontal.AltDeg, moon.Horizontal.AltDeg, moon.IlluminatedFraction,
                    obsc, moonLight),
                SunObscuration = obsc,
                MoonLight = moonLight,
            };
        }

        /// <summary>
        /// Sun, Moon and the five planets at jdUt (in that order: sun, moon, then Planet enum order), exactly as At()
        /// puts them in a snapshot. Cheap (7 bodies, no star list), so renderers can place them from the live clock
        /// every frame.
        /// </summary>
        public static List<SkyBody> SolarSystem(double jdUt, Location loc) => SolarSystem(jdUt, loc, Eclipses.LunarLight(jdUt));

        /// <summary>As above, with the Moon's eclipse light at jdUt (Eclipses.LunarLight) already known.</summary>
        public static List<SkyBody> SolarSystem(double jdUt, Location loc, double moonLight)
        {
            double jdTT = AstroTime.TT(jdUt);
            double lst = AstroTime.LstDeg(jdUt, loc.LonDegEast);
            var prec = new Precession.Matrix(jdTT);
            var list = new List<SkyBody>(7);

            // Sun and Moon: the one topocentric geometry the eclipses use (Topocentric.SunMoon: full vector parallax,
            // true equator and equinox, apparent sidereal time), then refraction. Equinox-of-date positions go to J2000
            // for storage (geocentric, as before).
            var view = Topocentric.SunMoon(jdUt, loc);
            double sunKm = view.Sun.Length, moonKm = view.Moon.Length;
            var sunDate = SunEphemeris.Position(jdTT);
            list.Add(Make("sun", BodyType.Sun, prec.ToJ2000(sunDate), Refracted(Topocentric.ToHorizontal(view.Sun, view)),
                -26.74, 0.65, SunEphemeris.AngularDiameterArcsec(sunKm / Topocentric.AuKm), 1.0));

            // The Moon's size from the observer (up to ~1.8 % larger high in the sky); dimmed in a lunar eclipse.
            var moonDate = MoonEphemeris.Position(jdTT);
            double illum = MoonEphemeris.IlluminatedFraction(jdTT);
            double moonMag = Math.Min(-2.5, -12.7 + 2.5 * Math.Log10(1.0 / Math.Max(illum, 0.01)))
                + EclipseLight.MoonDimMag(moonLight);
            list.Add(Make("moon", BodyType.Moon, prec.ToJ2000(moonDate), Refracted(Topocentric.ToHorizontal(view.Moon, view)),
                moonMag, 0.92, MoonEphemeris.AngularDiameterArcsec(moonKm), illum));

            var planets = (Planet[])Enum.GetValues(typeof(Planet));
            for (int i = 0; i < planets.Length; i++)
            {
                var st = PlanetEphemeris.Compute(planets[i], jdTT);
                list.Add(Make("planet:" + planets[i].ToString().ToLowerInvariant(), BodyType.Planet, st.Position,
                    Apparent(prec.ToDate(st.Position), lst, loc), st.Magnitude, PlanetBv[i], st.AngularDiameterArcsec, st.IlluminatedFraction));
            }
            return list;
        }

        /// <summary>
        /// A fixed J2000 direction (a star) seen from loc at jdUt, by the rule At() uses for the catalogue stars:
        /// precessed to the equinox of date, then refracted.
        /// </summary>
        public static Horizontal ApparentOf(Equatorial j2000, double jdUt, Location loc) =>
            Apparent(new Precession.Matrix(AstroTime.TT(jdUt)).ToDate(j2000), AstroTime.LstDeg(jdUt, loc.LonDegEast), loc);

        // Equinox-of-date position to apparent (refracted) horizontal.
        private static Horizontal Apparent(Equatorial eqDate, double lstDeg, Location loc)
        {
            var h = Coords.FromHourAngle(lstDeg - eqDate.RaDeg, eqDate.DecDeg, loc.LatDeg);
            return Refracted(h);
        }

        private static Horizontal Refracted(Horizontal h) => new Horizontal(h.AltDeg + Coords.RefractionDeg(h.AltDeg), h.AzDeg);

        private static SkyBody Make(string id, BodyType type, Equatorial pos, Horizontal hor, double mag, double bv, double diam, double illum) =>
            new SkyBody { Id = id, Type = type, Position = pos, Horizontal = hor, Magnitude = mag, ColorBV = bv, AngularDiameterArcsec = diam, IlluminatedFraction = illum };
    }
}
