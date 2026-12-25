using System;

namespace StarDiscovery.Core
{
    /// <summary>One two-line element set (TLE), as published by CelesTrak (GP data in TLE format).</summary>
    public sealed class Tle
    {
        /// <summary>Line 0 (the object's name), trimmed; the catalog number when there was none.</summary>
        public string Name;
        /// <summary>NORAD catalog number (Alpha-5 letters decoded: A0000 = 100000).</summary>
        public int CatalogNumber;
        public string Line1, Line2;
        /// <summary>Epoch, Julian day (UTC).</summary>
        public double EpochJd;
        /// <summary>Epoch as given: four-digit year and day of the year (1.0 = 1 January 0h UTC).</summary>
        public int EpochYear;
        public double EpochDay;
        /// <summary>B* drag term, 1 / earth radii.</summary>
        public double BStar;
        /// <summary>First and second derivatives of the mean motion (rev/day^2, rev/day^3); SGP4 does not use them.</summary>
        public double NDot, NDDot;
        public double InclinationDeg, RaanDeg, Eccentricity, ArgPerigeeDeg, MeanAnomalyDeg;
        /// <summary>Mean motion, revolutions per day (Kozai).</summary>
        public double MeanMotionRevPerDay;
    }

    /// <summary>
    /// Reads TLEs: the fixed-column two-line format (with the checksum digit), an optional name line before each pair.
    /// Anything else is rejected line by line: wrong length or line number, a bad checksum, numbers that do not parse,
    /// the two lines naming different objects, or elements out of range (eccentricity outside [0, 1), mean motion not
    /// positive, angles out of range). A page that is not TLE text (an error page, HTML) gives nothing.
    /// </summary>
    public static class TleParser
    {
        /// <summary>Parses one pair. False with a reason for a bad pair.</summary>
        public static bool TryParse(string name, string line1, string line2, out Tle tle, out string error, bool checkChecksum = true)
        {
            tle = null;
            error = null;
            if (line1 == null || line2 == null) { error = "missing line"; return false; }
            line1 = line1.TrimEnd('\r', '\n', ' ');
            line2 = line2.TrimEnd('\r', '\n', ' ');
            if (line1.Length < 69) { error = "line 1 too short"; return false; }
            if (line2.Length < 69) { error = "line 2 too short"; return false; }
            // Line 2 may carry extra columns after 69 (the verification file's start/stop/step); line 1 may not.
            if (line1.Length > 69) { error = "line 1 too long"; return false; }
            if (line1[0] != '1' || line1[1] != ' ') { error = "not line 1"; return false; }
            if (line2[0] != '2' || line2[1] != ' ') { error = "not line 2"; return false; }
            if (checkChecksum)
            {
                if (!ChecksumOk(line1)) { error = "line 1 checksum"; return false; }
                if (!ChecksumOk(line2)) { error = "line 2 checksum"; return false; }
            }
            if (!CatalogNumber(line1.Substring(2, 5), out int cat1) || !CatalogNumber(line2.Substring(2, 5), out int cat2))
            { error = "catalog number"; return false; }
            if (cat1 != cat2) { error = "lines are for different objects"; return false; }

            var t = new Tle { CatalogNumber = cat1, Line1 = line1, Line2 = line2 };
            // line 1
            if (!Int(line1.Substring(18, 2), out int yy)) { error = "epoch year"; return false; }
            if (!Real(line1.Substring(20, 12), out double days) || days < 1.0 || days >= 367.0) { error = "epoch day"; return false; }
            int year = yy < 57 ? 2000 + yy : 1900 + yy;
            t.EpochYear = year;
            t.EpochDay = days;
            t.EpochJd = AstroTime.JulianDay(year, 1, 0.0) + days; // day 1.0 = 1 Jan 0h
            if (!Real(line1.Substring(33, 10), out t.NDot)) { error = "ndot"; return false; }
            if (!Exp(line1.Substring(44, 8), out t.NDDot)) { error = "nddot"; return false; }
            if (!Exp(line1.Substring(53, 8), out t.BStar)) { error = "bstar"; return false; }
            // line 2
            if (!Real(line2.Substring(8, 8), out t.InclinationDeg) || t.InclinationDeg < 0.0 || t.InclinationDeg > 180.0) { error = "inclination"; return false; }
            if (!Real(line2.Substring(17, 8), out t.RaanDeg) || t.RaanDeg < 0.0 || t.RaanDeg > 360.0) { error = "node"; return false; }
            string ecc = line2.Substring(26, 7);
            if (ecc.Trim().Length == 0 || !Real("0." + ecc.Replace(' ', '0'), out t.Eccentricity) || ecc.Contains("-") || ecc.Contains("+"))
            { error = "eccentricity"; return false; }
            if (t.Eccentricity >= 1.0) { error = "eccentricity"; return false; }
            if (!Real(line2.Substring(34, 8), out t.ArgPerigeeDeg) || t.ArgPerigeeDeg < 0.0 || t.ArgPerigeeDeg > 360.0) { error = "argument of perigee"; return false; }
            if (!Real(line2.Substring(43, 8), out t.MeanAnomalyDeg) || t.MeanAnomalyDeg < 0.0 || t.MeanAnomalyDeg > 360.0) { error = "mean anomaly"; return false; }
            if (!Real(line2.Substring(52, 11), out t.MeanMotionRevPerDay) || t.MeanMotionRevPerDay <= 0.0 || t.MeanMotionRevPerDay > 20.0) { error = "mean motion"; return false; }
            name = name?.Trim();
            if (name != null && name.StartsWith("0 ")) name = name.Substring(2).Trim(); // 3LE style "0 NAME"
            t.Name = string.IsNullOrEmpty(name) ? cat1.ToString() : name;
            if (t.Name.Length > 40) t.Name = t.Name.Substring(0, 40);
            tle = t;
            return true;
        }

        /// <summary>
        /// Reads every good pair in text (name lines optional), skipping bad ones. maxCount caps the result (a sanity bound
        /// against a runaway download). Never throws.
        /// </summary>
        public static System.Collections.Generic.List<Tle> ParseMany(string text, int maxCount = 50000, bool checkChecksum = true)
        {
            var list = new System.Collections.Generic.List<Tle>();
            if (string.IsNullOrEmpty(text)) return list;
            var lines = text.Replace("\r", "").Split('\n');
            string name = null;
            for (int i = 0; i < lines.Length && list.Count < maxCount; i++)
            {
                string l = lines[i];
                if (l.Length >= 2 && l[0] == '1' && l[1] == ' ' && i + 1 < lines.Length && lines[i + 1].StartsWith("2 "))
                {
                    if (TryParse(name, l, lines[i + 1], out var t, out _, checkChecksum)) list.Add(t);
                    name = null;
                    i++;
                }
                else if (l.Trim().Length == 0 || l.StartsWith("#")) name = null;
                else name = l;
            }
            return list;
        }

        /// <summary>The modulo-10 checksum: digits count their value, '-' counts 1, everything else 0 (column 69).</summary>
        public static bool ChecksumOk(string line)
        {
            if (line.Length < 69 || line[68] < '0' || line[68] > '9') return false;
            int sum = 0;
            for (int i = 0; i < 68; i++)
            {
                char c = line[i];
                if (c >= '0' && c <= '9') sum += c - '0';
                else if (c == '-') sum += 1;
            }
            return sum % 10 == line[68] - '0';
        }

        /// <summary>Five columns: digits, or Alpha-5 (a letter A-Z without I and O, then four digits).</summary>
        private static bool CatalogNumber(string s, out int n)
        {
            n = 0;
            if (s.Length != 5) return false;
            char c = s[0];
            if (c >= 'A' && c <= 'Z')
            {
                if (c == 'I' || c == 'O') return false;
                int v = c - 'A' + 10;
                if (c > 'I') v--;
                if (c > 'O') v--;
                if (!Int(s.Substring(1), out int rest) || s.Substring(1).Trim().Length != 4) return false;
                n = v * 10000 + rest;
                return true;
            }
            return Int(s, out n) && n > 0;
        }

        private static bool Int(string s, out int v)
        {
            s = s.Trim();
            return int.TryParse(s, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out v)
                   && s.Length > 0;
        }

        private static bool Real(string s, out double v)
        {
            s = s.Trim();
            v = 0.0;
            if (s.Length == 0) return false;
            foreach (char c in s)
                if (!(c >= '0' && c <= '9') && c != '.' && c != '-' && c != '+') return false;
            if (s.StartsWith(".")) s = "0" + s;
            else if (s.StartsWith("-.")) s = "-0" + s.Substring(1);
            else if (s.StartsWith("+.")) s = "0" + s.Substring(1);
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)
                   && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        /// <summary>The TLE's assumed-decimal exponent field: " 12345-3" = 0.12345e-3, "-11606-4" = -0.11606e-4, " 00000+0" = 0.</summary>
        private static bool Exp(string s, out double v)
        {
            v = 0.0;
            if (s.Length != 8) return false;
            char sign = s[0];
            if (sign != ' ' && sign != '-' && sign != '+') return false;
            string mant = s.Substring(1, 5).Replace(' ', '0');
            char esign = s[6];
            if (esign == ' ') esign = '+';
            if (esign != '-' && esign != '+') return false;
            char ed = s[7] == ' ' ? '0' : s[7];
            if (ed < '0' || ed > '9') return false;
            foreach (char c in mant) if (c < '0' || c > '9') return false;
            double m = double.Parse("0." + mant, System.Globalization.CultureInfo.InvariantCulture);
            int e = ed - '0';
            v = (sign == '-' ? -m : m) * Math.Pow(10.0, esign == '-' ? -e : e);
            return true;
        }
    }

    /// <summary>
    /// SGP4/SDP4 orbit propagation of one TLE: position and velocity in the TEME frame (km, km/s). A C# port written
    /// from the published algorithm of Vallado, Crawford, Hujsak and Kelso, "Revisiting Spacetrack Report #3"
    /// (AIAA 2006-6753), with its corrections ("sgp4fix" items): WGS-72 constants, near-Earth drag terms, deep-space
    /// lunar-solar periodics and the 12 h / 24 h resonance integrator. Checked against the paper's published test
    /// vectors (core-tests/Data/sgp4). Not thread-safe: deep-space propagation keeps its integrator state.
    /// </summary>
    public sealed class Sgp4
    {
        // WGS-72 (the constants TLEs are made with).
        public const double Mu = 398600.8;
        public const double RadiusEarthKm = 6378.135;
        public static readonly double Xke = 60.0 / Math.Sqrt(RadiusEarthKm * RadiusEarthKm * RadiusEarthKm / Mu);
        public const double J2 = 0.001082616;
        public const double J3 = -0.00000253881;
        public const double J4 = -0.00000165597;
        private const double J3oJ2 = J3 / J2;
        private const double TwoPi = 2.0 * Math.PI;
        private const double Deg2Rad = Math.PI / 180.0;
        private const double X2o3 = 2.0 / 3.0;
        private const double Temp4 = 1.5e-12;
        /// <summary>Minutes per radian of a 1 rev/day mean motion: 1440 / 2 pi.</summary>
        private const double XpdotP = 1440.0 / TwoPi;

        /// <summary>'a' = the AFSPC operations mode (old sidereal time, intrinsic-function fixes), 'i' = improved.</summary>
        public readonly char OpsMode;
        public readonly Tle Tle;
        /// <summary>0 = fine; 1 eccentricity out of range, 2 mean motion below 0, 3 perturbed eccentricity out of range, 4 semi-latus rectum below 0, 6 decayed.</summary>
        public int Error { get; private set; }
        public bool IsDeepSpace => _method == 'd';
        /// <summary>The TLE's epoch, Julian day (UTC).</summary>
        public double EpochJd { get; }

        // elements
        private readonly double _bstar, _ecco, _argpo, _inclo, _mo, _noKozai, _nodeo;
        private double _noUnkozai;
        // near-Earth
        private int _isimp;
        private char _method;
        private double _aycof, _con41, _cc1, _cc4, _cc5, _d2, _d3, _d4, _delmo, _eta, _argpdot, _omgcof, _sinmao,
            _t2cof, _t3cof, _t4cof, _t5cof, _x1mth2, _x7thm1, _mdot, _nodedot, _xlcof, _xmcof, _nodecf;
        // deep space
        private int _irez;
        private double _d2201, _d2211, _d3210, _d3222, _d4410, _d4422, _d5220, _d5232, _d5421, _d5433, _dedt, _del1,
            _del2, _del3, _didt, _dmdt, _dnodt, _domdt, _e3, _ee2, _peo, _pgho, _pho, _pinco, _plo, _se2, _se3, _sgh2,
            _sgh3, _sgh4, _sh2, _sh3, _si2, _si3, _sl2, _sl3, _sl4, _gsto, _xfact, _xgh2, _xgh3, _xgh4, _xh2, _xh3,
            _xi2, _xi3, _xl2, _xl3, _xl4, _xlamo, _zmol, _zmos, _atime, _xli, _xni;

        public Sgp4(Tle tle, char opsMode = 'i')
        {
            Tle = tle ?? throw new ArgumentNullException(nameof(tle));
            OpsMode = opsMode;
            EpochJd = tle.EpochJd;
            _bstar = tle.BStar;
            _ecco = tle.Eccentricity;
            _argpo = tle.ArgPerigeeDeg * Deg2Rad;
            _inclo = tle.InclinationDeg * Deg2Rad;
            _mo = tle.MeanAnomalyDeg * Deg2Rad;
            _nodeo = tle.RaanDeg * Deg2Rad;
            _noKozai = tle.MeanMotionRevPerDay / XpdotP;
            // days from 1950 January 0.0 (whole days first, for precision)
            Init(tle.EpochYear > 0 ? AstroTime.JulianDay(tle.EpochYear, 1, 0.0) - 2433281.5 + tle.EpochDay : tle.EpochJd - 2433281.5);
        }

        /// <summary>Position (km) and velocity (km/s), TEME, at jdUtc. False (Error set) when the orbit fails.</summary>
        public bool PropagateJd(double jdUtc, out Vec3d r, out Vec3d v) => Propagate((jdUtc - EpochJd) * 1440.0, out r, out v);

        /// <summary>Position (km) and velocity (km/s), TEME, tsince minutes from the epoch. False (Error set) when the orbit fails.</summary>
        public bool Propagate(double tsince, out Vec3d r, out Vec3d v)
        {
            r = default;
            v = default;
            double vkmpersec = RadiusEarthKm * Xke / 60.0;
            double t = tsince;
            Error = 0;

            // secular gravity and drag
            double xmdf = _mo + _mdot * t;
            double argpdf = _argpo + _argpdot * t;
            double nodedf = _nodeo + _nodedot * t;
            double argpm = argpdf;
            double mm = xmdf;
            double t2 = t * t;
            double nodem = nodedf + _nodecf * t2;
            double tempa = 1.0 - _cc1 * t;
            double tempe = _bstar * _cc4 * t;
            double templ = _t2cof * t2;

            if (_isimp != 1)
            {
                double delomg = _omgcof * t;
                double delmtemp = 1.0 + _eta * Math.Cos(xmdf);
                double delm = _xmcof * (delmtemp * delmtemp * delmtemp - _delmo);
                double temp0 = delomg + delm;
                mm = xmdf + temp0;
                argpm = argpdf - temp0;
                double t3 = t2 * t;
                double t4 = t3 * t;
                tempa = tempa - _d2 * t2 - _d3 * t3 - _d4 * t4;
                tempe = tempe + _bstar * _cc5 * (Math.Sin(mm) - _sinmao);
                templ = templ + _t3cof * t3 + t4 * (_t4cof + t * _t5cof);
            }

            double nm = _noUnkozai;
            double em = _ecco;
            double inclm = _inclo;
            if (_method == 'd')
            {
                DSpace(t, t, ref em, ref argpm, ref inclm, ref mm, ref nodem, ref nm);
            }

            if (nm <= 0.0) { Error = 2; return false; }
            double am = Math.Pow(Xke / nm, X2o3) * tempa * tempa;
            nm = Xke / Math.Pow(am, 1.5);
            em = em - tempe;
            if (em >= 1.0 || em < -0.001) { Error = 1; return false; }
            if (em < 1.0e-6) em = 1.0e-6;
            mm = mm + _noUnkozai * templ;
            double xlm = mm + argpm + nodem;

            nodem = nodem % TwoPi;
            argpm = argpm % TwoPi;
            xlm = xlm % TwoPi;
            mm = (xlm - argpm - nodem) % TwoPi;

            double sinim = Math.Sin(inclm);
            double cosim = Math.Cos(inclm);

            // lunar-solar periodics
            double ep = em;
            double xincp = inclm;
            double argpp = argpm;
            double nodep = nodem;
            double mp = mm;
            double sinip = sinim;
            double cosip = cosim;
            if (_method == 'd')
            {
                DPper(t, false, ref ep, ref xincp, ref nodep, ref argpp, ref mp);
                if (xincp < 0.0)
                {
                    xincp = -xincp;
                    nodep = nodep + Math.PI;
                    argpp = argpp - Math.PI;
                }
                if (ep < 0.0 || ep > 1.0) { Error = 3; return false; }
            }

            // long-period periodics
            if (_method == 'd')
            {
                sinip = Math.Sin(xincp);
                cosip = Math.Cos(xincp);
                _aycof = -0.5 * J3oJ2 * sinip;
                if (Math.Abs(cosip + 1.0) > 1.5e-12)
                    _xlcof = -0.25 * J3oJ2 * sinip * (3.0 + 5.0 * cosip) / (1.0 + cosip);
                else
                    _xlcof = -0.25 * J3oJ2 * sinip * (3.0 + 5.0 * cosip) / Temp4;
            }
            double axnl = ep * Math.Cos(argpp);
            double temp = 1.0 / (am * (1.0 - ep * ep));
            double aynl = ep * Math.Sin(argpp) + temp * _aycof;
            double xl = mp + argpp + nodep + temp * _xlcof * axnl;

            // Kepler's equation
            double u = (xl - nodep) % TwoPi;
            double eo1 = u;
            double tem5 = 9999.9;
            int ktr = 1;
            double sineo1 = 0.0, coseo1 = 0.0;
            while (Math.Abs(tem5) >= 1.0e-12 && ktr <= 10)
            {
                sineo1 = Math.Sin(eo1);
                coseo1 = Math.Cos(eo1);
                tem5 = 1.0 - coseo1 * axnl - sineo1 * aynl;
                tem5 = (u - aynl * coseo1 + axnl * sineo1 - eo1) / tem5;
                if (Math.Abs(tem5) >= 0.95) tem5 = tem5 > 0.0 ? 0.95 : -0.95;
                eo1 = eo1 + tem5;
                ktr++;
            }

            // short-period preliminaries
            double ecose = axnl * coseo1 + aynl * sineo1;
            double esine = axnl * sineo1 - aynl * coseo1;
            double el2 = axnl * axnl + aynl * aynl;
            double pl = am * (1.0 - el2);
            if (pl < 0.0) { Error = 4; return false; }

            double rl = am * (1.0 - ecose);
            double rdotl = Math.Sqrt(am) * esine / rl;
            double rvdotl = Math.Sqrt(pl) / rl;
            double betal = Math.Sqrt(1.0 - el2);
            temp = esine / (1.0 + betal);
            double sinu = am / rl * (sineo1 - aynl - axnl * temp);
            double cosu = am / rl * (coseo1 - axnl + aynl * temp);
            double su = Math.Atan2(sinu, cosu);
            double sin2u = (cosu + cosu) * sinu;
            double cos2u = 1.0 - 2.0 * sinu * sinu;
            temp = 1.0 / pl;
            double temp1 = 0.5 * J2 * temp;
            double temp2 = temp1 * temp;

            // short-period periodics
            if (_method == 'd')
            {
                double cosisq = cosip * cosip;
                _con41 = 3.0 * cosisq - 1.0;
                _x1mth2 = 1.0 - cosisq;
                _x7thm1 = 7.0 * cosisq - 1.0;
            }
            double mrt = rl * (1.0 - 1.5 * temp2 * betal * _con41) + 0.5 * temp1 * _x1mth2 * cos2u;
            su = su - 0.25 * temp2 * _x7thm1 * sin2u;
            double xnode = nodep + 1.5 * temp2 * cosip * sin2u;
            double xinc = xincp + 1.5 * temp2 * cosip * sinip * cos2u;
            double mvt = rdotl - nm * temp1 * _x1mth2 * sin2u / Xke;
            double rvdot = rvdotl + nm * temp1 * (_x1mth2 * cos2u + 1.5 * _con41) / Xke;

            // orientation
            double sinsu = Math.Sin(su), cossu = Math.Cos(su);
            double snod = Math.Sin(xnode), cnod = Math.Cos(xnode);
            double sini = Math.Sin(xinc), cosi = Math.Cos(xinc);
            double xmx = -snod * cosi;
            double xmy = cnod * cosi;
            double ux = xmx * sinsu + cnod * cossu;
            double uy = xmy * sinsu + snod * cossu;
            double uz = sini * sinsu;
            double vx = xmx * cossu - cnod * sinsu;
            double vy = xmy * cossu - snod * sinsu;
            double vz = sini * cossu;

            r = new Vec3d(mrt * ux * RadiusEarthKm, mrt * uy * RadiusEarthKm, mrt * uz * RadiusEarthKm);
            v = new Vec3d((mvt * ux + rvdot * vx) * vkmpersec, (mvt * uy + rvdot * vy) * vkmpersec, (mvt * uz + rvdot * vz) * vkmpersec);

            if (mrt < 1.0) { Error = 6; return false; } // decayed
            return true;
        }

        // ------------------------------------------------------------------ initialisation

        private void Init(double epoch)
        {
            double ss = 78.0 / RadiusEarthKm + 1.0;
            double qzms2ttemp = (120.0 - 78.0) / RadiusEarthKm;
            double qzms2t = qzms2ttemp * qzms2ttemp * qzms2ttemp * qzms2ttemp;

            // initl: un-Kozai the mean motion, the sidereal time at epoch
            double eccsq = _ecco * _ecco;
            double omeosq = 1.0 - eccsq;
            double rteosq = Math.Sqrt(omeosq);
            double cosio = Math.Cos(_inclo);
            double cosio2 = cosio * cosio;
            double ak = Math.Pow(Xke / _noKozai, X2o3);
            double d1 = 0.75 * J2 * (3.0 * cosio2 - 1.0) / (rteosq * omeosq);
            double del = d1 / (ak * ak);
            double adel = ak * (1.0 - del * del - del * (1.0 / 3.0 + 134.0 * del * del / 81.0));
            del = d1 / (adel * adel);
            _noUnkozai = _noKozai / (1.0 + del);
            double ao = Math.Pow(Xke / _noUnkozai, X2o3);
            double sinio = Math.Sin(_inclo);
            double po = ao * omeosq;
            double con42 = 1.0 - 5.0 * cosio2;
            _con41 = -con42 - cosio2 - cosio2;
            double posq = po * po;
            double rp = ao * (1.0 - _ecco);
            _method = 'n';
            if (OpsMode == 'a')
            {
                double ts70 = epoch - 7305.0;
                double ds70 = Math.Floor(ts70 + 1.0e-8);
                double tfrac = ts70 - ds70;
                const double c1 = 1.72027916940703639e-2;
                const double thgr70 = 1.7321343856509374;
                const double fk5r = 5.07551419432269442e-15;
                double c1p2p = c1 + TwoPi;
                double g = (thgr70 + c1 * ds70 + c1p2p * tfrac + ts70 * ts70 * fk5r) % TwoPi;
                if (g < 0.0) g += TwoPi;
                _gsto = g;
            }
            else _gsto = GsTime(epoch + 2433281.5);

            Error = 0;
            if (omeosq >= 0.0 || _noUnkozai >= 0.0)
            {
                _isimp = 0;
                if (rp < 220.0 / RadiusEarthKm + 1.0) _isimp = 1;
                double sfour = ss;
                double qzms24 = qzms2t;
                double perige = (rp - 1.0) * RadiusEarthKm;
                if (perige < 156.0)
                {
                    sfour = perige - 78.0;
                    if (perige < 98.0) sfour = 20.0;
                    double qzms24temp = (120.0 - sfour) / RadiusEarthKm;
                    qzms24 = qzms24temp * qzms24temp * qzms24temp * qzms24temp;
                    sfour = sfour / RadiusEarthKm + 1.0;
                }
                double pinvsq = 1.0 / posq;
                double tsi = 1.0 / (ao - sfour);
                _eta = ao * _ecco * tsi;
                double etasq = _eta * _eta;
                double eeta = _ecco * _eta;
                double psisq = Math.Abs(1.0 - etasq);
                double coef = qzms24 * Math.Pow(tsi, 4.0);
                double coef1 = coef / Math.Pow(psisq, 3.5);
                double cc2 = coef1 * _noUnkozai * (ao * (1.0 + 1.5 * etasq + eeta * (4.0 + etasq)) +
                             0.375 * J2 * tsi / psisq * _con41 * (8.0 + 3.0 * etasq * (8.0 + etasq)));
                _cc1 = _bstar * cc2;
                double cc3 = 0.0;
                if (_ecco > 1.0e-4) cc3 = -2.0 * coef * tsi * J3oJ2 * _noUnkozai * sinio / _ecco;
                _x1mth2 = 1.0 - cosio2;
                _cc4 = 2.0 * _noUnkozai * coef1 * ao * omeosq *
                       (_eta * (2.0 + 0.5 * etasq) + _ecco * (0.5 + 2.0 * etasq) -
                        J2 * tsi / (ao * psisq) * (-3.0 * _con41 * (1.0 - 2.0 * eeta + etasq * (1.5 - 0.5 * eeta)) +
                        0.75 * _x1mth2 * (2.0 * etasq - eeta * (1.0 + etasq)) * Math.Cos(2.0 * _argpo)));
                _cc5 = 2.0 * coef1 * ao * omeosq * (1.0 + 2.75 * (etasq + eeta) + eeta * etasq);
                double cosio4 = cosio2 * cosio2;
                double temp1 = 1.5 * J2 * pinvsq * _noUnkozai;
                double temp2 = 0.5 * temp1 * J2 * pinvsq;
                double temp3 = -0.46875 * J4 * pinvsq * pinvsq * _noUnkozai;
                _mdot = _noUnkozai + 0.5 * temp1 * rteosq * _con41 + 0.0625 * temp2 * rteosq * (13.0 - 78.0 * cosio2 + 137.0 * cosio4);
                _argpdot = -0.5 * temp1 * con42 + 0.0625 * temp2 * (7.0 - 114.0 * cosio2 + 395.0 * cosio4) +
                           temp3 * (3.0 - 36.0 * cosio2 + 49.0 * cosio4);
                double xhdot1 = -temp1 * cosio;
                _nodedot = xhdot1 + (0.5 * temp2 * (4.0 - 19.0 * cosio2) + 2.0 * temp3 * (3.0 - 7.0 * cosio2)) * cosio;
                double xpidot = _argpdot + _nodedot;
                _omgcof = _bstar * cc3 * Math.Cos(_argpo);
                _xmcof = 0.0;
                if (_ecco > 1.0e-4) _xmcof = -X2o3 * coef * _bstar / eeta;
                _nodecf = 3.5 * omeosq * xhdot1 * _cc1;
                _t2cof = 1.5 * _cc1;
                if (Math.Abs(cosio + 1.0) > 1.5e-12)
                    _xlcof = -0.25 * J3oJ2 * sinio * (3.0 + 5.0 * cosio) / (1.0 + cosio);
                else
                    _xlcof = -0.25 * J3oJ2 * sinio * (3.0 + 5.0 * cosio) / Temp4;
                _aycof = -0.5 * J3oJ2 * sinio;
                double delmotemp = 1.0 + _eta * Math.Cos(_mo);
                _delmo = delmotemp * delmotemp * delmotemp;
                _sinmao = Math.Sin(_mo);
                _x7thm1 = 7.0 * cosio2 - 1.0;

                // deep space (period of 225 minutes or more)
                if (2.0 * Math.PI / _noUnkozai >= 225.0)
                {
                    _method = 'd';
                    _isimp = 1;
                    double tc = 0.0;
                    double inclm = _inclo;
                    DsCom(epoch, _ecco, _argpo, tc, _inclo, _nodeo, _noUnkozai, out var c);
                    // (dpper at initialisation changes nothing: the periodics are taken relative to epoch)
                    double argpm = 0.0, nodem = 0.0, mm = 0.0;
                    double em = c.em, nm = c.nm;
                    DsInit(c, 0.0, tc, xpidot, eccsq, ref em, ref argpm, ref inclm, ref mm, ref nm, ref nodem);
                }

                if (_isimp != 1)
                {
                    double cc1sq = _cc1 * _cc1;
                    _d2 = 4.0 * ao * tsi * cc1sq;
                    double temp = _d2 * tsi * _cc1 / 3.0;
                    _d3 = (17.0 * ao + sfour) * temp;
                    _d4 = 0.5 * temp * ao * tsi * (221.0 * ao + 31.0 * sfour) * _cc1;
                    _t3cof = _d2 + 2.0 * cc1sq;
                    _t4cof = 0.25 * (3.0 * _d3 + _cc1 * (12.0 * _d2 + 10.0 * cc1sq));
                    _t5cof = 0.2 * (3.0 * _d4 + 12.0 * _cc1 * _d3 + 6.0 * _d2 * _d2 + 15.0 * cc1sq * (2.0 * _d2 + cc1sq));
                }
            }
            // The reference propagates to t = 0 at the end of initialisation (sets the error flag for bad elements).
            Propagate(0.0, out _, out _);
        }

        /// <summary>Greenwich mean sidereal time (IAU-82), radians, at UT1 Julian day jdut1.</summary>
        public static double GsTime(double jdut1)
        {
            double tut1 = (jdut1 - 2451545.0) / 36525.0;
            double temp = -6.2e-6 * tut1 * tut1 * tut1 + 0.093104 * tut1 * tut1 +
                          (876600.0 * 3600.0 + 8640184.812866) * tut1 + 67310.54841; // seconds
            temp = (temp * Deg2Rad / 240.0) % TwoPi;
            if (temp < 0.0) temp += TwoPi;
            return temp;
        }

        // ------------------------------------------------------------------ deep space

        /// <summary>The deep-space common quantities (dscom's outputs the later steps need).</summary>
        private struct DsCommon
        {
            public double snodm, cnodm, sinim, cosim, sinomm, cosomm, day, em, emsq, gam, rtemsq, nm;
            public double s1, s2, s3, s4, s5, s6, s7, ss1, ss2, ss3, ss4, ss5, ss6, ss7;
            public double sz1, sz2, sz3, sz11, sz12, sz13, sz21, sz22, sz23, sz31, sz32, sz33;
            public double z1, z2, z3, z11, z12, z13, z21, z22, z23, z31, z32, z33;
        }

        private void DsCom(double epoch, double ep, double argpp, double tc, double inclp, double nodep, double np, out DsCommon o)
        {
            const double zes = 0.01675, zel = 0.05490, c1ss = 2.9864797e-6, c1l = 4.7968065e-7,
                zsinis = 0.39785416, zcosis = 0.91744867, zcosgs = 0.1945905, zsings = -0.98088458;
            o = default;
            o.nm = np;
            o.em = ep;
            o.snodm = Math.Sin(nodep);
            o.cnodm = Math.Cos(nodep);
            o.sinomm = Math.Sin(argpp);
            o.cosomm = Math.Cos(argpp);
            o.sinim = Math.Sin(inclp);
            o.cosim = Math.Cos(inclp);
            o.emsq = o.em * o.em;
            double betasq = 1.0 - o.emsq;
            o.rtemsq = Math.Sqrt(betasq);

            _peo = 0.0; _pinco = 0.0; _plo = 0.0; _pgho = 0.0; _pho = 0.0;
            o.day = epoch + 18261.5 + tc / 1440.0;
            double xnodce = (4.5236020 - 9.2422029e-4 * o.day) % TwoPi;
            double stem = Math.Sin(xnodce), ctem = Math.Cos(xnodce);
            double zcosil = 0.91375164 - 0.03568096 * ctem;
            double zsinil = Math.Sqrt(1.0 - zcosil * zcosil);
            double zsinhl = 0.089683511 * stem / zsinil;
            double zcoshl = Math.Sqrt(1.0 - zsinhl * zsinhl);
            o.gam = 5.8351514 + 0.0019443680 * o.day;
            double zx = 0.39785416 * stem / zsinil;
            double zy = zcoshl * ctem + 0.91744867 * zsinhl * stem;
            zx = Math.Atan2(zx, zy);
            zx = o.gam + zx - xnodce;
            double zcosgl = Math.Cos(zx), zsingl = Math.Sin(zx);

            double zcosg = zcosgs, zsing = zsings, zcosi = zcosis, zsini = zsinis, zcosh = o.cnodm, zsinh = o.snodm;
            double cc = c1ss;
            double xnoi = 1.0 / o.nm;

            for (int lsflg = 1; lsflg <= 2; lsflg++)
            {
                double a1 = zcosg * zcosh + zsing * zcosi * zsinh;
                double a3 = -zsing * zcosh + zcosg * zcosi * zsinh;
                double a7 = -zcosg * zsinh + zsing * zcosi * zcosh;
                double a8 = zsing * zsini;
                double a9 = zsing * zsinh + zcosg * zcosi * zcosh;
                double a10 = zcosg * zsini;
                double a2 = o.cosim * a7 + o.sinim * a8;
                double a4 = o.cosim * a9 + o.sinim * a10;
                double a5 = -o.sinim * a7 + o.cosim * a8;
                double a6 = -o.sinim * a9 + o.cosim * a10;

                double x1 = a1 * o.cosomm + a2 * o.sinomm;
                double x2 = a3 * o.cosomm + a4 * o.sinomm;
                double x3 = -a1 * o.sinomm + a2 * o.cosomm;
                double x4 = -a3 * o.sinomm + a4 * o.cosomm;
                double x5 = a5 * o.sinomm;
                double x6 = a6 * o.sinomm;
                double x7 = a5 * o.cosomm;
                double x8 = a6 * o.cosomm;

                double z31 = 12.0 * x1 * x1 - 3.0 * x3 * x3;
                double z32 = 24.0 * x1 * x2 - 6.0 * x3 * x4;
                double z33 = 12.0 * x2 * x2 - 3.0 * x4 * x4;
                double z1 = 3.0 * (a1 * a1 + a2 * a2) + z31 * o.emsq;
                double z2 = 6.0 * (a1 * a3 + a2 * a4) + z32 * o.emsq;
                double z3 = 3.0 * (a3 * a3 + a4 * a4) + z33 * o.emsq;
                double z11 = -6.0 * a1 * a5 + o.emsq * (-24.0 * x1 * x7 - 6.0 * x3 * x5);
                double z12 = -6.0 * (a1 * a6 + a3 * a5) + o.emsq * (-24.0 * (x2 * x7 + x1 * x8) - 6.0 * (x3 * x6 + x4 * x5));
                double z13 = -6.0 * a3 * a6 + o.emsq * (-24.0 * x2 * x8 - 6.0 * x4 * x6);
                double z21 = 6.0 * a2 * a5 + o.emsq * (24.0 * x1 * x5 - 6.0 * x3 * x7);
                double z22 = 6.0 * (a4 * a5 + a2 * a6) + o.emsq * (24.0 * (x2 * x5 + x1 * x6) - 6.0 * (x4 * x7 + x3 * x8));
                double z23 = 6.0 * a4 * a6 + o.emsq * (24.0 * x2 * x6 - 6.0 * x4 * x8);
                z1 = z1 + z1 + betasq * z31;
                z2 = z2 + z2 + betasq * z32;
                z3 = z3 + z3 + betasq * z33;
                double s3 = cc * xnoi;
                double s2 = -0.5 * s3 / o.rtemsq;
                double s4 = s3 * o.rtemsq;
                double s1 = -15.0 * o.em * s4;
                double s5 = x1 * x3 + x2 * x4;
                double s6 = x2 * x3 + x1 * x4;
                double s7 = x2 * x4 - x1 * x3;

                if (lsflg == 1)
                {
                    o.ss1 = s1; o.ss2 = s2; o.ss3 = s3; o.ss4 = s4; o.ss5 = s5; o.ss6 = s6; o.ss7 = s7;
                    o.sz1 = z1; o.sz2 = z2; o.sz3 = z3;
                    o.sz11 = z11; o.sz12 = z12; o.sz13 = z13;
                    o.sz21 = z21; o.sz22 = z22; o.sz23 = z23;
                    o.sz31 = z31; o.sz32 = z32; o.sz33 = z33;
                    zcosg = zcosgl;
                    zsing = zsingl;
                    zcosi = zcosil;
                    zsini = zsinil;
                    zcosh = zcoshl * o.cnodm + zsinhl * o.snodm;
                    zsinh = o.snodm * zcoshl - o.cnodm * zsinhl;
                    cc = c1l;
                }
                else
                {
                    o.s1 = s1; o.s2 = s2; o.s3 = s3; o.s4 = s4; o.s5 = s5; o.s6 = s6; o.s7 = s7;
                    o.z1 = z1; o.z2 = z2; o.z3 = z3;
                    o.z11 = z11; o.z12 = z12; o.z13 = z13;
                    o.z21 = z21; o.z22 = z22; o.z23 = z23;
                    o.z31 = z31; o.z32 = z32; o.z33 = z33;
                }
            }

            _zmol = (4.7199672 + 0.22997150 * o.day - o.gam) % TwoPi;
            _zmos = (6.2565837 + 0.017201977 * o.day) % TwoPi;

            // solar terms
            _se2 = 2.0 * o.ss1 * o.ss6;
            _se3 = 2.0 * o.ss1 * o.ss7;
            _si2 = 2.0 * o.ss2 * o.sz12;
            _si3 = 2.0 * o.ss2 * (o.sz13 - o.sz11);
            _sl2 = -2.0 * o.ss3 * o.sz2;
            _sl3 = -2.0 * o.ss3 * (o.sz3 - o.sz1);
            _sl4 = -2.0 * o.ss3 * (-21.0 - 9.0 * o.emsq) * zes;
            _sgh2 = 2.0 * o.ss4 * o.sz32;
            _sgh3 = 2.0 * o.ss4 * (o.sz33 - o.sz31);
            _sgh4 = -18.0 * o.ss4 * zes;
            _sh2 = -2.0 * o.ss2 * o.sz22;
            _sh3 = -2.0 * o.ss2 * (o.sz23 - o.sz21);

            // lunar terms
            _ee2 = 2.0 * o.s1 * o.s6;
            _e3 = 2.0 * o.s1 * o.s7;
            _xi2 = 2.0 * o.s2 * o.z12;
            _xi3 = 2.0 * o.s2 * (o.z13 - o.z11);
            _xl2 = -2.0 * o.s3 * o.z2;
            _xl3 = -2.0 * o.s3 * (o.z3 - o.z1);
            _xl4 = -2.0 * o.s3 * (-21.0 - 9.0 * o.emsq) * zel;
            _xgh2 = 2.0 * o.s4 * o.z32;
            _xgh3 = 2.0 * o.s4 * (o.z33 - o.z31);
            _xgh4 = -18.0 * o.s4 * zel;
            _xh2 = -2.0 * o.s2 * o.z22;
            _xh3 = -2.0 * o.s2 * (o.z23 - o.z21);
        }

        /// <summary>Lunar-solar periodics applied at t (init: only the reference values, nothing applied).</summary>
        private void DPper(double t, bool init, ref double ep, ref double inclp, ref double nodep, ref double argpp, ref double mp)
        {
            const double zns = 1.19459e-5, zes = 0.01675, znl = 1.5835218e-4, zel = 0.05490;
            double zm = init ? _zmos : _zmos + zns * t;
            double zf = zm + 2.0 * zes * Math.Sin(zm);
            double sinzf = Math.Sin(zf);
            double f2 = 0.5 * sinzf * sinzf - 0.25;
            double f3 = -0.5 * sinzf * Math.Cos(zf);
            double ses = _se2 * f2 + _se3 * f3;
            double sis = _si2 * f2 + _si3 * f3;
            double sls = _sl2 * f2 + _sl3 * f3 + _sl4 * sinzf;
            double sghs = _sgh2 * f2 + _sgh3 * f3 + _sgh4 * sinzf;
            double shs = _sh2 * f2 + _sh3 * f3;
            zm = init ? _zmol : _zmol + znl * t;
            zf = zm + 2.0 * zel * Math.Sin(zm);
            sinzf = Math.Sin(zf);
            f2 = 0.5 * sinzf * sinzf - 0.25;
            f3 = -0.5 * sinzf * Math.Cos(zf);
            double sel = _ee2 * f2 + _e3 * f3;
            double sil = _xi2 * f2 + _xi3 * f3;
            double sll = _xl2 * f2 + _xl3 * f3 + _xl4 * sinzf;
            double sghl = _xgh2 * f2 + _xgh3 * f3 + _xgh4 * sinzf;
            double shll = _xh2 * f2 + _xh3 * f3;
            double pe = ses + sel;
            double pinc = sis + sil;
            double pl = sls + sll;
            double pgh = sghs + sghl;
            double ph = shs + shll;

            if (init) return;

            pe -= _peo;
            pinc -= _pinco;
            pl -= _plo;
            pgh -= _pgho;
            ph -= _pho;
            inclp += pinc;
            ep += pe;
            double sinip = Math.Sin(inclp);
            double cosip = Math.Cos(inclp);

            // Lyddane choice on the perturbed inclination (0.2 rad), as the reference.
            if (inclp >= 0.2)
            {
                ph = ph / sinip;
                pgh = pgh - cosip * ph;
                argpp += pgh;
                nodep += ph;
                mp += pl;
            }
            else
            {
                double sinop = Math.Sin(nodep);
                double cosop = Math.Cos(nodep);
                double alfdp = sinip * sinop;
                double betdp = sinip * cosop;
                double dalf = ph * cosop + pinc * cosip * sinop;
                double dbet = -ph * sinop + pinc * cosip * cosop;
                alfdp += dalf;
                betdp += dbet;
                nodep = nodep % TwoPi;
                if (nodep < 0.0 && OpsMode == 'a') nodep += TwoPi;
                double xls = mp + argpp + cosip * nodep;
                double dls = pl + pgh - pinc * nodep * sinip;
                xls += dls;
                double xnoh = nodep;
                nodep = Math.Atan2(alfdp, betdp);
                if (nodep < 0.0 && OpsMode == 'a') nodep += TwoPi;
                if (Math.Abs(xnoh - nodep) > Math.PI)
                {
                    if (nodep < xnoh) nodep += TwoPi;
                    else nodep -= TwoPi;
                }
                mp += pl;
                argpp = xls - mp - cosip * nodep;
            }
        }

        private void DsInit(in DsCommon c, double t, double tc, double xpidot, double eccsq,
            ref double em, ref double argpm, ref double inclm, ref double mm, ref double nm, ref double nodem)
        {
            const double q22 = 1.7891679e-6, q31 = 2.1460748e-6, q33 = 2.2123015e-7, root22 = 1.7891679e-6,
                root44 = 7.3636953e-9, root54 = 2.1765803e-9, rptim = 4.37526908801129966e-3, root32 = 3.7393792e-7,
                root52 = 1.1428639e-7, znl = 1.5835218e-4, zns = 1.19459e-5;
            double cosim = c.cosim, sinim = c.sinim, emsq = c.emsq;

            _irez = 0;
            if (nm < 0.0052359877 && nm > 0.0034906585) _irez = 1;
            if (nm >= 8.26e-3 && nm <= 9.24e-3 && em >= 0.5) _irez = 2;

            // solar terms
            double ses = c.ss1 * zns * c.ss5;
            double sis = c.ss2 * zns * (c.sz11 + c.sz13);
            double sls = -zns * c.ss3 * (c.sz1 + c.sz3 - 14.0 - 6.0 * emsq);
            double sghs = c.ss4 * zns * (c.sz31 + c.sz33 - 6.0);
            double shs = -zns * c.ss2 * (c.sz21 + c.sz23);
            if (inclm < 5.2359877e-2 || inclm > Math.PI - 5.2359877e-2) shs = 0.0;
            if (sinim != 0.0) shs = shs / sinim;
            double sgs = sghs - cosim * shs;

            // lunar terms
            _dedt = ses + c.s1 * znl * c.s5;
            _didt = sis + c.s2 * znl * (c.z11 + c.z13);
            _dmdt = sls - znl * c.s3 * (c.z1 + c.z3 - 14.0 - 6.0 * emsq);
            double sghl = c.s4 * znl * (c.z31 + c.z33 - 6.0);
            double shll = -znl * c.s2 * (c.z21 + c.z23);
            if (inclm < 5.2359877e-2 || inclm > Math.PI - 5.2359877e-2) shll = 0.0;
            _domdt = sgs + sghl;
            _dnodt = shs;
            if (sinim != 0.0)
            {
                _domdt = _domdt - cosim / sinim * shll;
                _dnodt = _dnodt + shll / sinim;
            }

            // resonance
            double dndt = 0.0;
            double theta = (_gsto + tc * rptim) % TwoPi;
            em += _dedt * t;
            inclm += _didt * t;
            argpm += _domdt * t;
            nodem += _dnodt * t;
            mm += _dmdt * t;

            if (_irez != 0)
            {
                double aonv = Math.Pow(nm / Xke, X2o3);

                // 12-hour (half-day) resonance
                if (_irez == 2)
                {
                    double cosisq = cosim * cosim;
                    double emo = em;
                    em = _ecco;
                    double emsqo = emsq;
                    emsq = eccsq;
                    double eoc = em * emsq;
                    double g201 = -0.306 - (em - 0.64) * 0.440;
                    double g211, g310, g322, g410, g422, g520, g521, g532, g533;
                    if (em <= 0.65)
                    {
                        g211 = 3.616 - 13.2470 * em + 16.2900 * emsq;
                        g310 = -19.302 + 117.3900 * em - 228.4190 * emsq + 156.5910 * eoc;
                        g322 = -18.9068 + 109.7927 * em - 214.6334 * emsq + 146.5816 * eoc;
                        g410 = -41.122 + 242.6940 * em - 471.0940 * emsq + 313.9530 * eoc;
                        g422 = -146.407 + 841.8800 * em - 1629.014 * emsq + 1083.4350 * eoc;
                        g520 = -532.114 + 3017.977 * em - 5740.032 * emsq + 3708.2760 * eoc;
                    }
                    else
                    {
                        g211 = -72.099 + 331.819 * em - 508.738 * emsq + 266.724 * eoc;
                        g310 = -346.844 + 1582.851 * em - 2415.925 * emsq + 1246.113 * eoc;
                        g322 = -342.585 + 1554.908 * em - 2366.899 * emsq + 1215.972 * eoc;
                        g410 = -1052.797 + 4758.686 * em - 7193.992 * emsq + 3651.957 * eoc;
                        g422 = -3581.690 + 16178.110 * em - 24462.770 * emsq + 12422.520 * eoc;
                        if (em > 0.715) g520 = -5149.66 + 29936.92 * em - 54087.36 * emsq + 31324.56 * eoc;
                        else g520 = 1464.74 - 4664.75 * em + 3763.64 * emsq;
                    }
                    if (em < 0.7)
                    {
                        g533 = -919.22770 + 4988.6100 * em - 9064.7700 * emsq + 5542.21 * eoc;
                        g521 = -822.71072 + 4568.6173 * em - 8491.4146 * emsq + 5337.524 * eoc;
                        g532 = -853.66600 + 4690.2500 * em - 8624.7700 * emsq + 5341.4 * eoc;
                    }
                    else
                    {
                        g533 = -37995.780 + 161616.52 * em - 229838.20 * emsq + 109377.94 * eoc;
                        g521 = -51752.104 + 218913.95 * em - 309468.16 * emsq + 146349.42 * eoc;
                        g532 = -40023.880 + 170470.89 * em - 242699.48 * emsq + 115605.82 * eoc;
                    }

                    double sini2 = sinim * sinim;
                    double f220 = 0.75 * (1.0 + 2.0 * cosim + cosisq);
                    double f221 = 1.5 * sini2;
                    double f321 = 1.875 * sinim * (1.0 - 2.0 * cosim - 3.0 * cosisq);
                    double f322 = -1.875 * sinim * (1.0 + 2.0 * cosim - 3.0 * cosisq);
                    double f441 = 35.0 * sini2 * f220;
                    double f442 = 39.3750 * sini2 * sini2;
                    double f522 = 9.84375 * sinim * (sini2 * (1.0 - 2.0 * cosim - 5.0 * cosisq) +
                                  0.33333333 * (-2.0 + 4.0 * cosim + 6.0 * cosisq));
                    double f523 = sinim * (4.92187512 * sini2 * (-2.0 - 4.0 * cosim + 10.0 * cosisq) +
                                  6.56250012 * (1.0 + 2.0 * cosim - 3.0 * cosisq));
                    double f542 = 29.53125 * sinim * (2.0 - 8.0 * cosim + cosisq * (-12.0 + 8.0 * cosim + 10.0 * cosisq));
                    double f543 = 29.53125 * sinim * (-2.0 - 8.0 * cosim + cosisq * (12.0 + 8.0 * cosim - 10.0 * cosisq));
                    double xno2 = nm * nm;
                    double ainv2 = aonv * aonv;
                    double temp1 = 3.0 * xno2 * ainv2;
                    double temp = temp1 * root22;
                    _d2201 = temp * f220 * g201;
                    _d2211 = temp * f221 * g211;
                    temp1 = temp1 * aonv;
                    temp = temp1 * root32;
                    _d3210 = temp * f321 * g310;
                    _d3222 = temp * f322 * g322;
                    temp1 = temp1 * aonv;
                    temp = 2.0 * temp1 * root44;
                    _d4410 = temp * f441 * g410;
                    _d4422 = temp * f442 * g422;
                    temp1 = temp1 * aonv;
                    temp = temp1 * root52;
                    _d5220 = temp * f522 * g520;
                    _d5232 = temp * f523 * g532;
                    temp = 2.0 * temp1 * root54;
                    _d5421 = temp * f542 * g521;
                    _d5433 = temp * f543 * g533;
                    _xlamo = (_mo + _nodeo + _nodeo - theta - theta) % TwoPi;
                    _xfact = _mdot + _dmdt + 2.0 * (_nodedot + _dnodt - rptim) - _noUnkozai;
                    em = emo;
                    emsq = emsqo;
                }

                // 24-hour (synchronous) resonance
                if (_irez == 1)
                {
                    double g200 = 1.0 + emsq * (-2.5 + 0.8125 * emsq);
                    double g310 = 1.0 + 2.0 * emsq;
                    double g300 = 1.0 + emsq * (-6.0 + 6.60937 * emsq);
                    double f220 = 0.75 * (1.0 + cosim) * (1.0 + cosim);
                    double f311 = 0.9375 * sinim * sinim * (1.0 + 3.0 * cosim) - 0.75 * (1.0 + cosim);
                    double f330 = 1.0 + cosim;
                    f330 = 1.875 * f330 * f330 * f330;
                    _del1 = 3.0 * nm * nm * aonv * aonv;
                    _del2 = 2.0 * _del1 * f220 * g200 * q22;
                    _del3 = 3.0 * _del1 * f330 * g300 * q33 * aonv;
                    _del1 = _del1 * f311 * g310 * q31 * aonv;
                    _xlamo = (_mo + _nodeo + _argpo - theta) % TwoPi;
                    _xfact = _mdot + xpidot - rptim + _dmdt + _domdt + _dnodt - _noUnkozai;
                }

                // the integrator starts at epoch
                _xli = _xlamo;
                _xni = _noUnkozai;
                _atime = 0.0;
                nm = _noUnkozai + dndt;
            }
        }

        private void DSpace(double t, double tc, ref double em, ref double argpm, ref double inclm, ref double mm, ref double nodem, ref double nm)
        {
            const double fasx2 = 0.13130908, fasx4 = 2.8843198, fasx6 = 0.37448087, g22 = 5.7686396, g32 = 0.95240898,
                g44 = 1.8014998, g52 = 1.0508330, g54 = 4.4108898, rptim = 4.37526908801129966e-3, stepp = 720.0,
                stepn = -720.0, step2 = 259200.0;

            double dndt = 0.0;
            double theta = (_gsto + tc * rptim) % TwoPi;
            em += _dedt * t;
            inclm += _didt * t;
            argpm += _domdt * t;
            nodem += _dnodt * t;
            mm += _dmdt * t;

            double ft = 0.0;
            if (_irez == 0) return;

            // restart the integrator from epoch when going the other way or back in time
            if (_atime == 0.0 || t * _atime <= 0.0 || Math.Abs(t) < Math.Abs(_atime))
            {
                _atime = 0.0;
                _xni = _noUnkozai;
                _xli = _xlamo;
            }
            double delt = t > 0.0 ? stepp : stepn;

            double xndt = 0.0, xldot = 0.0, xnddt = 0.0;
            bool stepping = true;
            while (stepping)
            {
                if (_irez != 2)
                {
                    // near-synchronous
                    xndt = _del1 * Math.Sin(_xli - fasx2) + _del2 * Math.Sin(2.0 * (_xli - fasx4)) + _del3 * Math.Sin(3.0 * (_xli - fasx6));
                    xldot = _xni + _xfact;
                    xnddt = _del1 * Math.Cos(_xli - fasx2) + 2.0 * _del2 * Math.Cos(2.0 * (_xli - fasx4)) +
                            3.0 * _del3 * Math.Cos(3.0 * (_xli - fasx6));
                    xnddt *= xldot;
                }
                else
                {
                    // near half-day
                    double xomi = _argpo + _argpdot * _atime;
                    double x2omi = xomi + xomi;
                    double x2li = _xli + _xli;
                    xndt = _d2201 * Math.Sin(x2omi + _xli - g22) + _d2211 * Math.Sin(_xli - g22) +
                           _d3210 * Math.Sin(xomi + _xli - g32) + _d3222 * Math.Sin(-xomi + _xli - g32) +
                           _d4410 * Math.Sin(x2omi + x2li - g44) + _d4422 * Math.Sin(x2li - g44) +
                           _d5220 * Math.Sin(xomi + _xli - g52) + _d5232 * Math.Sin(-xomi + _xli - g52) +
                           _d5421 * Math.Sin(xomi + x2li - g54) + _d5433 * Math.Sin(-xomi + x2li - g54);
                    xldot = _xni + _xfact;
                    xnddt = _d2201 * Math.Cos(x2omi + _xli - g22) + _d2211 * Math.Cos(_xli - g22) +
                            _d3210 * Math.Cos(xomi + _xli - g32) + _d3222 * Math.Cos(-xomi + _xli - g32) +
                            _d5220 * Math.Cos(xomi + _xli - g52) + _d5232 * Math.Cos(-xomi + _xli - g52) +
                            2.0 * (_d4410 * Math.Cos(x2omi + x2li - g44) + _d4422 * Math.Cos(x2li - g44) +
                                   _d5421 * Math.Cos(xomi + x2li - g54) + _d5433 * Math.Cos(-xomi + x2li - g54));
                    xnddt *= xldot;
                }

                if (Math.Abs(t - _atime) >= stepp)
                {
                    _xli = _xli + xldot * delt + xndt * step2;
                    _xni = _xni + xndt * delt + xnddt * step2;
                    _atime += delt;
                }
                else
                {
                    ft = t - _atime;
                    stepping = false;
                }
            }

            nm = _xni + xndt * ft + xnddt * ft * ft * 0.5;
            double xl = _xli + xldot * ft + xndt * ft * ft * 0.5;
            if (_irez != 1) mm = xl - 2.0 * nodem + 2.0 * theta;
            else mm = xl - nodem - argpm + theta;
            dndt = nm - _noUnkozai;
            nm = _noUnkozai + dndt;
        }
    }
}
