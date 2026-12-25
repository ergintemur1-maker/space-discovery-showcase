using System;

namespace StarDiscovery.Core
{
    public static class StartDate
    {
        /// <summary>
        /// UTC time of local 21:00 on the first night (from fromUtc's date, up to maxDays) when the Moon is
        /// clear of the horizon mask and part lit, and Venus and Mars are both observable in dark enough sky. Null if none.
        /// </summary>
        public static DateTime? Find(SkyModel m, Location loc, DateTime fromUtc, int maxDays)
        {
            var first = new DateTime(fromUtc.Year, fromUtc.Month, fromUtc.Day, 0, 0, 0, DateTimeKind.Unspecified);
            for (int d = 0; d < maxDays; d++)
            {
                var day = first.AddDays(d);
                double jd21 = loc.LocalToJdUt(day.AddHours(21));
                var s21 = m.At(jd21, loc);
                double illum = s21.Moon.IlluminatedFraction;
                if (s21.Moon.Horizontal.AltDeg <= Math.Max(15.0, loc.MaskAltAt(s21.Moon.Horizontal.AzDeg)) || illum < 0.3 || illum > 0.9) continue;

                bool venus = false, mars = false;
                for (int h = 17; h <= 30 && !(venus && mars); h++)
                {
                    var snap = m.At(loc.LocalToJdUt(day.AddHours(h)), loc);
                    double sunAlt = snap.Sun.Horizontal.AltDeg;
                    foreach (var b in snap.Bodies)
                    {
                        if (b.Id == "planet:venus" && b.Horizontal.AltDeg > Math.Max(10.0, loc.MaskAltAt(b.Horizontal.AzDeg)) && sunAlt < -6.0) venus = true;
                        else if (b.Id == "planet:mars" && b.Horizontal.AltDeg > Math.Max(10.0, loc.MaskAltAt(b.Horizontal.AzDeg)) && sunAlt < -12.0) mars = true;
                    }
                }
                if (venus && mars)
                    return DateTime.SpecifyKind(AstroTime.ToDateTimeUtc(jd21), DateTimeKind.Utc);
            }
            return null;
        }
    }
}
