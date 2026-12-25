# Credits

Third-party assets and data used in Star Discovery are listed here with source and license.

- Jean Meeus, *Astronomical Algorithms*, 2nd ed., Willmann-Bell, 1998 — source of the algorithms (time, coordinates, Sun, Moon, eclipses).
- astronomia (Sonia Keys / commenthol), https://github.com/commenthol/astronomia, MIT — Moon periodic-term tables (Meeus Tables 47.A/47.B), from src/moonposition.js; the ring-of-Saturn algorithm (Meeus ch. 45) and its test values, from src/saturnring.js and test/saturnring.test.js.
- JPL Solar System Dynamics, "Approximate Positions of the Planets", Table 1 (E.M. Standish), https://ssd.jpl.nasa.gov/planets/approx_pos.html — planet Keplerian elements and rates (1800-2050). US-government/NASA JPL publication, public domain; credited as a courtesy.
- d3-celestial constellation lines and names (`constellations.lines.json`, `constellations.json`), https://github.com/ofrohn/d3-celestial, BSD-3-Clause, Copyright (c) 2015, Olaf Frohn — converted by tools/convert_constellations.py to constellations.json for the star chart.
- Yale Bright Star Catalogue, 5th rev. ed. (BSC5; Hoffleit & Warren 1991), CDS VizieR catalogue V/50, https://cdsarc.cds.unistra.fr/ftp/V/50/ (downloaded from the CfA VizieR mirror, https://vizier.cfa.harvard.edu/ftp/cats/V/50/) — star positions, magnitudes and B-V colours (converted by tools/convert_bsc5.py to bsc5.csv). Public-domain data distributed by CDS; please cite Hoffleit & Warren 1991 and CDS.
- The Hipparcos and Tycho Catalogues (Perryman et al. 1997, ESA SP-1200), CDS VizieR catalogue I/239, https://cdsarc.cds.unistra.fr/ftp/I/239/ (downloaded from the CfA VizieR mirror, https://vizier.cfa.harvard.edu/ftp/cats/I/239/) — only the HD-to-HIP link of hip_main.dat, used to match bright stars to their parallaxes (converted by tools/convert_star_facts.py to star_facts.csv). Data distributed by CDS (CDS/VizieR); please cite Perryman et al. 1997 and CDS.
- Hipparcos, the New Reduction (van Leeuwen 2007, A&A 474, 653), CDS VizieR catalogue I/311, https://cdsarc.cds.unistra.fr/ftp/I/311/ (downloaded from the CfA VizieR mirror, https://vizier.cfa.harvard.edu/ftp/cats/I/311/) — star parallaxes and their errors in hip2.dat, for the distances in the look lines (converted by tools/convert_star_facts.py to star_facts.csv). Data distributed by CDS (CDS/VizieR); please cite van Leeuwen 2007 and CDS.
- B-V to colour: B-V to effective temperature from T. Ballesteros, "New insights into black bodies", EPL 97 (2012) 34008, https://doi.org/10.1209/0295-5075/97/34008 (formula only); temperature to RGB from Tanner Helland's blackbody curve fit, "How to Convert Temperature (K) to RGB: Algorithm and Sample Code" (2012), https://tannerhelland.com/2012/09/18/convert-temperature-rgb-algorithm-code.html (formula only, reimplemented in SkyMath.BvToColor).
- Solar System Scope textures (2K maps: 2k_sun, 2k_mercury, 2k_venus_atmosphere, 2k_mars, 2k_jupiter, 2k_saturn), https://www.solarsystemscope.com/textures/, CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/) — Sun and planet maps in game/Assets/Art/Planets/, unmodified.
- NASA's Scientific Visualization Studio, CGI Moon Kit (LRO LROC WAC colour, LOLA elevation), https://svs.gsfc.nasa.gov/4720, public domain — sources in art/sources/nasa/ (lroc_color_poles_8k.tif, ldem_16_uint.tif); baked by tools/moon_maps.py to game/Assets/Art/Planets/moon_lroc_8k.jpg (colour) and moon_normal_4k.png (relief normal map, heights x2). Data: LRO LROC WAC / LOLA — NASA/GSFC/Arizona State University.
- Jean Meeus, *Astronomical Algorithms*, ch. 48 and 53 — bright limb, optical libration and the position angle of the Moon's axis (MoonOrientation).
- Tycho-2 Catalogue (Høg et al. 2000, A&A 355, L27), CDS VizieR I/259, https://vizier.cfa.harvard.edu/ftp/cats/I/259/ — faint field stars (V 6.5-12, BSC5 stars removed), converted by tools/convert_tycho2.py to game/Assets/StreamingAssets/Stars/tycho2.bin (HEALPix sky tiles by brightness layer). Public-domain data distributed by CDS; please cite Høg et al. 2000 and CDS.
- HEALPix tiling scheme: K. M. Górski et al. 2005, ApJ 622, 759 (algorithm only, reimplemented in Healpix.cs and the converter).
- NASA/Goddard Space Flight Center Scientific Visualization Studio, Deep Star Maps 2020, https://svs.gsfc.nasa.gov/4851, public domain — the starless Milky Way map milkyway_2020_8k.exr (art/sources/nasa/, used unmodified as game/Assets/Art/Sky/milkyway_2020_8k.exr). Gaia DR2: ESA/Gaia/DPAC.
- NASA/Aubrey Gemignani, total solar eclipse of 21 August 2017 above Madras, Oregon (NASA image NHQ201708210100), https://images.nasa.gov/details/NHQ201708210100, file https://images-assets.nasa.gov/image/NHQ201708210100/NHQ201708210100~orig.tif (6,774,426 bytes, 3186x2527), public domain (NASA media usage guidelines) — source in art/sources/nasa/corona/NHQ201708210100_orig.tif; baked by tools/corona_map.py (sky subtracted, cropped around the Moon, edge faded, Moon blacked out) to game/Assets/Art/Sky/corona_2017.png, the corona of total solar eclipses.
- NASA Earth Observatory, Blue Marble Next Generation (Reto Stöckli, NASA GSFC), topography and bathymetry, December 2004, https://science.nasa.gov/earth/earth-observatory/blue-marble-next-generation/base-topography-bathymetry/, file https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/bmng-topography-bathymetry/december/world.topo.bathy.200412.3x5400x2700.jpg (2,566,770 bytes, 5400x2700), public domain (NASA media usage guidelines) — source in art/sources/nasa/bluemarble/; resized by tools/bluemarble_map.py to game/Assets/Art/Maps/bluemarble_4096.jpg (4096x2048), the Live sky spot picker map.
- International Meteor Organization (IMO), Meteor Shower Calendar (edited annually by J. Rendtel), https://www.imo.net/resources/calendar/ — the annual showers' peak solar longitudes (J2000), radiants, ZHRs, activity widths, entry speeds and population indices, and the usual sporadic rate, written by us as plain values into our own table (game/Assets/Scripts/Core/Events/MeteorShowers.cs); no text or data files copied. Facts, credited as a courtesy.
- SGP4/SDP4 orbit propagation: D. A. Vallado, P. Crawford, R. Hujsak, T. S. Kelso, "Revisiting Spacetrack Report #3", AIAA 2006-6753 (2006), https://celestrak.org/publications/AIAA/2006-6753/ — the published algorithm (with its corrections), ported to C# by us in game/Assets/Scripts/Core/Events/Sgp4.cs (no third-party source files copied); to be verified against the paper's published test vectors (TODO: SGP4-VER.TLE and tcppver.out from celestrak.org, exact URLs and sizes, once downloaded into core-tests/Data/sgp4/; celestrak.org was unavailable on 2026-11-25).
- Satellite orbit data in Live sky: CelesTrak (T. S. Kelso), GP element sets for the groups stations, visual and starlink, https://celestrak.org/NORAD/elements/gp.php?GROUP=<group>&FORMAT=tle — downloaded at run time only while Live sky is on, cached on the player's PC for up to 3 days; not shipped with the game. Satellite names are shown as published (data, not branding).
- NELM / sky-brightness relation: Unihedron, NELM to mag/arcsec² calculator, http://www.unihedron.com/projects/darksky/NELM2BCalc.html (formula only, SkyBrightness.cs).
- Painted Plaster Wall (Poly Haven) — https://polyhaven.com/a/painted_plaster_wall — CC0 (2K maps in art/textures/polyhaven/painted_plaster_wall/)
- Worn Plaster Wall (Poly Haven) — https://polyhaven.com/a/worn_plaster_wall — CC0 (2K maps in art/textures/polyhaven/worn_plaster_wall/)
- Beige Wall 001 (Poly Haven) — https://polyhaven.com/a/beige_wall_001 — CC0 (2K maps in art/textures/polyhaven/beige_wall_001/)
- White Sandstone Blocks 02 (Poly Haven) — https://polyhaven.com/a/white_sandstone_blocks_02 — CC0 (2K maps in art/textures/polyhaven/white_sandstone_blocks_02/)
- Cobblestone Floor 08 (Poly Haven) — https://polyhaven.com/a/cobblestone_floor_08 — CC0 (2K maps in art/textures/polyhaven/cobblestone_floor_08/)
- Ceramic Roof 01 (Poly Haven) — https://polyhaven.com/a/ceramic_roof_01 — CC0 (2K maps in art/textures/polyhaven/ceramic_roof_01/)
- Castle Wall Slates (Poly Haven) — https://polyhaven.com/a/castle_wall_slates — CC0 (2K maps in art/textures/polyhaven/castle_wall_slates/)
- Painted Metal Shutter (Poly Haven) — https://polyhaven.com/a/painted_metal_shutter — CC0 (2K maps in art/textures/polyhaven/painted_metal_shutter/)
- Distressed Painted Planks (Poly Haven) — https://polyhaven.com/a/distressed_painted_planks — CC0 (2K maps in art/textures/polyhaven/distressed_painted_planks/)
- Concrete Floor Worn 001 (Poly Haven) — https://polyhaven.com/a/concrete_floor_worn_001 — CC0 (2K maps in art/textures/polyhaven/concrete_floor_worn_001/)
- Worn Asphalt (Poly Haven) — https://polyhaven.com/a/worn_asphalt — CC0 (2K maps in art/textures/polyhaven/worn_asphalt/)
- Painted Metal 004 (ambientCG) — https://ambientcg.com/view?id=PaintedMetal004 — CC0 (2K maps in art/textures/ambientcg/PaintedMetal004/); its roughness and normal maps, toned down, are the gloss-white paint micro-detail of the 50 mm and 80 mm telescopes (art/blender/scripts/telescope_50.py and telescope_80.py, packed in art/blender/telescopes.blend, art/blender/telescope_80.blend and game/Assets/Art/Telescopes/scope_50.glb, scope_80.glb)
- Cobblestone Square (Poly Haven) — https://polyhaven.com/a/cobblestone_square — CC0 (2K maps in art/textures/polyhaven/cobblestone_square/)
- Medieval Blocks 03 (Poly Haven) — https://polyhaven.com/a/medieval_blocks_03 — CC0 (2K maps in art/textures/polyhaven/medieval_blocks_03/)
- Red Bricks 04 (Poly Haven) — https://polyhaven.com/a/red_bricks_04 — CC0 (2K maps in art/textures/polyhaven/red_bricks_04/)
- Jacaranda Tree (Poly Haven model) — https://polyhaven.com/a/jacaranda_tree — CC0 (glTF, 1k textures in art/models/polyhaven/jacaranda_tree/; meshes in art/blender/props_lib.blend)
- Outdoor Table Chair Set 01 (Poly Haven model) — https://polyhaven.com/a/outdoor_table_chair_set_01 — CC0 (glTF, 1k textures in art/models/polyhaven/outdoor_table_chair_set_01/; meshes in art/blender/props_lib.blend)
- Plastic Monobloc Chair 01 (Poly Haven model) — https://polyhaven.com/a/plastic_monobloc_chair_01 — CC0 (glTF, 1k textures in art/models/polyhaven/plastic_monobloc_chair_01/; meshes in art/blender/props_lib.blend)
- Metal Trash Can (Poly Haven model) — https://polyhaven.com/a/metal_trash_can — CC0 (glTF, 1k textures in art/models/polyhaven/metal_trash_can/; meshes in art/blender/props_lib.blend)
- Street Lamp 01 (Poly Haven model) — https://polyhaven.com/a/street_lamp_01 — CC0 (glTF, 1k textures in art/models/polyhaven/street_lamp_01/; meshes in art/blender/props_lib.blend)
- General Catalogue of Variable Stars, version GCVS 5.1 (Samus N.N., Kazarovets E.V., Durlevich O.V., Kireeva N.N., Pastukhova E.N. 2017, Astron. Zh. 94, 87; 2017ARep...61...80S), CDS VizieR catalogue B/gcvs, https://cdsarc.cds.unistra.fr/ftp/B/gcvs/ (queried on the CfA VizieR mirror, https://vizier.cfa.harvard.edu/ftp/cats/B/gcvs/) — Algol's epoch, period, range and eclipse length, in VariableStars.cs. Data distributed by CDS (CDS/VizieR); please cite Samus et al. 2017 and CDS.

### astronomia licence

The MIT License (MIT)

Copyright (c) 2013 Sonia Keys
Copyright (c) 2016 Commenthol

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

### d3-celestial licence

BSD 3-Clause License

Copyright (c) 2015, Olaf Frohn
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its contributors
   may be used to endorse or promote products derived from this software without
   specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
