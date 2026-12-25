using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public sealed class PlanetTableRow
    {
        public Planet Planet { get; set; }
        public DateTime DateUtc { get; set; }
        public double RaHours { get; set; }
        public double DecDeg { get; set; }
        public double Magnitude { get; set; }
    }

    /// <summary>Monthly ephemeris rows the player reads by hand: days 1, 8, 15, 22, 29 at 0h UT, five planets.</summary>
    public static class PlanetTables
    {
        static readonly int[] Days = { 1, 8, 15, 22, 29 };

        public static IReadOnlyList<PlanetTableRow> ForMonth(int year, int month)
        {
            if (year < 1 || year > 9999) throw new ArgumentOutOfRangeException(nameof(year));
            if (month < 1 || month > 12) throw new ArgumentOutOfRangeException(nameof(month));

            var rows = new List<PlanetTableRow>();
            int dim = DateTime.DaysInMonth(year, month);
            var planets = (Planet[])Enum.GetValues(typeof(Planet));
            foreach (int day in Days)
            {
                if (day > dim) continue;
                var date = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
                double jdTT = AstroTime.TT(AstroTime.JulianDay(date));
                foreach (var pl in planets)
                {
                    var s = PlanetEphemeris.Compute(pl, jdTT);
                    rows.Add(new PlanetTableRow
                    {
                        Planet = pl, DateUtc = date, RaHours = s.Position.RaDeg / 15.0,
                        DecDeg = s.Position.DecDeg, Magnitude = s.Magnitude,
                    });
                }
            }
            return rows;
        }
    }
}
