#!/usr/bin/env python
"""Builds DXCCManager/DxccBoundaries.txt: the area of every ham radio entity.

  python build_dxcc_boundaries.py <folder with the Natural Earth 1:10m geojson files> <cty.dat> <output file>

The files (public domain, https://github.com/nvkelso/natural-earth-vector/tree/master/geojson):
  ne_10m_admin_0_map_subunits, ne_10m_admin_1_states_provinces, ne_10m_minor_islands, ne_10m_admin_0_disputed_areas
Only the standard library is used.  The names of the entities are those of cty.dat (QSO.Country).
"""
import json, math, sys

EPS = 0.006            # degrees; about 600 m, far below the 4 by 9 km of a six-sign locator
MARGIN_KM = 10         # what a locator may lie outside, see CountryBoundaryService

# ---------------------------------------------------------------- one Natural Earth subunit -> entities
U = {}
def u(names, *ents):
    for n in names.split(): U[n] = ents
u('DEU DNB', 'Fed. Rep. of Germany'); U['DNB'] = ('Denmark',)
u('AUZ AUA ATC CSI', 'Australia'); u('AUM', 'Macquarie Island'); u('HMD', 'Heard Island')
u('CXR', 'Christmas Island'); u('CCK', 'Cocos (Keeling) Islands')
u('MYS', 'East Malaysia'); u('BRN', 'Brunei Darussalam'); u('TLP TLX', 'Timor - Leste')
u('SOL SOP SOX', 'Somalia'); u('SYU SYX', 'Syria')
u('KNX KOX KXI KOJ KOU KOB KOD', 'Republic of Korea'); u('PRK KNZ', 'DPR of Korea')
u('COD', 'Dem. Rep. of the Congo'); u('COG', 'Republic of the Congo'); u('MAF', 'St. Martin'); u('SXM', 'Sint Maarten')
u('BLM', 'St. Barthelemy'); u('CZE', 'Czech Republic'); u('SVK', 'Slovak Republic'); u('BFR BWR BCR', 'Belgium')
u('KOS', 'Republic of Kosovo', 'Serbia')            # until 2018 Kosovo counted as Serbia, and old QSOs say so
u('SRS SRV', 'Serbia'); u('GEG GEA', 'Georgia'); u('IRR IRK', 'Iraq'); u('CIV', "Cote d'Ivoire")
u('SEC SEM', 'Ceuta & Melilla'); u('SWZ', 'Kingdom of Eswatini'); u('BHF BIS BHB', 'Bosnia-Herzegovina')
u('USG', 'Guantanamo Bay'); u('BRI', 'Brazil', 'Uruguay'); u('GNR GNK', 'Equatorial Guinea'); u('GNA', 'Annobon Island')
u('GMB', 'The Gambia'); u('HKG', 'Hong Kong'); u('MAC', 'Macao'); u('VAT', 'Vatican City')
u('CYP CYN CNM', 'Cyprus'); u('ESB WSB', 'UK Base Areas on Cyprus')
u('KAS', 'India', 'Pakistan'); u('KAB', 'Kazakhstan'); u('SPI', 'Argentina', 'Chile')
u('RUC', 'Ukraine', 'European Russia')              # Crimea: calls of both are on the air there
u('BRT', 'Sudan', 'Egypt'); u('SDS', 'Republic of South Sudan')
u('ISR', 'Israel'); u('WEB GAZ', 'Palestine', 'Israel')   # 4X calls are on the air in the West Bank
u('NZN NZS', 'New Zealand'); u('NZA', 'N.Z. Subantarctic Is.'); u('NZC', 'Chatham Islands'); u('NZK', 'Kermadec Islands')
u('TKL', 'Tokelau Islands'); u('CHX', 'Chile'); u('CHP CHS', 'Easter Island'); u('CUW', 'Curacao')
u('CHI CHH PFA', 'China'); u('BHS', 'Bahamas'); u('TCA', 'Turks & Caicos Islands')
u('JPX JPY JPS JPH JPK JPO JPI', 'Japan'); u('JPV JPB', 'Ogasawara')
u('SPM', 'St. Pierre & Miquelon'); u('PCN', 'Pitcairn Island'); u('JUI EUI BSI', 'Juan de Nova, Europa')
u('GOI', 'Glorioso Islands'); u('INL', 'Lakshadweep Islands'); u('INA INN', 'Andaman & Nicobar Is.'); u('INX', 'India')
u('TTD TTG', 'Trinidad & Tobago'); u('VCT', 'St. Vincent'); u('LCA', 'St. Lucia'); u('KNA', 'St. Kitts & Nevis')
u('ACA ACB', 'Antigua & Barbuda'); u('VIR', 'US Virgin Islands'); u('JQI', 'Johnston Island')
u('ZAX', 'South Africa'); u('ZAI', 'Pr. Edward & Marion Is.'); u('SHT', 'Tristan da Cunha & Gough')
u('REU', 'Reunion Island'); u('SHS', 'St. Helena'); u('BAC', 'Ascension Island'); u('TZA TZZ', 'Tanzania')
u('STS STA', 'Sao Tome & Principe'); u('PRX', 'Portugal'); u('PMD', 'Madeira Islands'); u('PAZ', 'Azores')
u('ITX', 'Italy'); u('ITY', 'Italy', 'Sicily'); u('ITI ITP', 'Italy', 'African Italy'); u('ITD', 'Sardinia')
u('ALD', 'Aland Islands'); u('IOT IOD', 'Chagos Islands'); u('WLF', 'Wallis & Futuna Islands')
u('PNX PNB', 'Papua New Guinea'); u('FSM', 'Micronesia'); u('SGG', 'South Georgia Island'); u('SGX', 'South Sandwich Islands')
u('ATS', 'South Orkney Islands'); u('ATB', 'Antarctica'); u('ATP', 'Peter 1 Island'); u('BVT', 'Bouvet')
u('YEM YES', 'Yemen'); u('MNP', 'Mariana Islands'); u('GUM', 'Guam'); u('FQI HQI', 'Baker & Howland Islands')
u('DQI LQI KQI', 'Palmyra & Jarvis Islands'); u('WQI', 'Wake Island'); u('MQI', 'Midway Island'); u('BQI', 'Navassa Island')
u('GGG GGS GGA GGH', 'Guernsey'); u('BJN SER', 'San Andres & Providencia'); u('ESX', 'Spain'); u('ESC', 'Canary Islands')
u('ESI', 'Balearic Islands'); u('FXX', 'France'); u('FXC', 'Corsica'); u('NLX', 'Netherlands')
u('USB', 'United States'); u('USK', 'Alaska'); u('USH', 'Hawaii'); u('NOW', 'Norway'); u('NSV', 'Svalbard'); u('NJM', 'Jan Mayen')
u('ECD', 'Ecuador'); u('ECG', 'Galapagos Islands'); u('PGA', 'Spratly Islands'); u('SCR', 'Scarborough Reef')
u('TUR', 'Asiatic Turkey'); u('SCT', 'Scotland'); u('RUK', 'Kaliningrad'); u('ALD', 'Aland Islands')
u('SAH', 'Western Sahara'); u('CLP', 'Clipperton Island'); u('TEI', 'Tromelin Island'); u('MUS', 'Mauritius')
SKIP = {'RUA', 'RUE'}                                # Russia is built from its regions

# ---------------------------------------------------------------- islands that are entities of their own:
# every ring whose middle is inside the circle belongs to it; if there is none, a small box is drawn there.
P = [  # entity, lat, lon, radius km
 ('Conway Reef', -21.74, 174.64, 30), ('Rotuma Island', -12.50, 177.07, 60), ('Agalega & St. Brandon', -10.40, 56.62, 40),
 ('Agalega & St. Brandon', -16.60, 59.62, 60), ('Rodriguez Island', -19.71, 63.43, 40), ('Pratas Island', 20.71, 116.72, 40),
 ('San Felix & San Ambrosio', -26.29, -80.09, 20), ('San Felix & San Ambrosio', -26.34, -79.89, 10),
 ('Juan Fernandez Islands', -33.64, -78.86, 50), ('Juan Fernandez Islands', -33.77, -80.78, 30),
 ('Sable Island', 43.93, -59.92, 40), ('St. Paul Island', 47.20, -60.16, 8),
 ('Chesterfield Islands', -19.88, 158.32, 60), ('Chesterfield Islands', -19.20, 158.60, 60), ('Chesterfield Islands', -21.40, 158.85, 60),
 ('San Andres & Providencia', 12.55, -81.71, 60), ('San Andres & Providencia', 13.36, -81.37, 30),
 ('San Andres & Providencia', 13.57, -80.08, 30), ('San Andres & Providencia', 14.29, -80.35, 40),
 ('Malpelo Island', 4.00, -81.61, 20), ('Minami Torishima', 24.29, 153.98, 30), ('Kure Island', 28.40, -178.30, 20),
 ('Swains Island', -11.06, -171.08, 20), ('Desecheo Island', 18.39, -67.48, 5), ('Market Reef', 60.30, 19.13, 3),
 ('Fernando de Noronha', -3.85, -32.42, 30), ('Fernando de Noronha', -3.86, -33.81, 30), ('St. Peter & St. Paul', 0.92, -29.34, 30),
 ('Trindade & Martim Vaz', -20.51, -29.32, 20), ('Trindade & Martim Vaz', -20.50, -28.86, 20),
 ('Lord Howe Island', -31.55, 159.08, 20), ('Lord Howe Island', -31.75, 159.25, 12), ('Mellish Reef', -17.41, 155.86, 30),
 ('Willis Island', -16.29, 149.96, 20), ('Ducie Island', -24.67, -124.79, 30),
 ('Revillagigedo', 18.79, -110.97, 40), ('Revillagigedo', 19.30, -110.81, 20), ('Revillagigedo', 18.35, -114.72, 30),
 ('Revillagigedo', 19.00, -112.06, 20), ('Aves Island', 15.67, -63.62, 15), ('Cocos Island', 5.53, -87.06, 20),
 ('Banaba Island', -0.86, 169.54, 30), ('Franz Josef Land', 80.60, 55.00, 330),
 ('United Nations HQ', 40.749, -73.968, 0), ('ITU HQ', 46.221, 6.137, 0), ('Vienna Intl Ctr', 48.235, 16.417, 0),
 ('Sov Mil Order of Malta', 41.905, 12.480, 0), ('Sov Mil Order of Malta', 41.883, 12.478, 0),
 ('Spratly Islands', 10.38, 114.36, 0), ('Spratly Islands', 7.37, 113.83, 0), ('Spratly Islands', 8.64, 111.92, 0),
 ('N.Z. Subantarctic Is.', -47.75, 179.05, 30), ('Tristan da Cunha & Gough', -40.32, -9.93, 30),
 ('Tristan da Cunha & Gough', -37.35, -12.60, 40), ('Kermadec Islands', -30.24, -178.43, 200),
 ('Austral Islands', -21.80, -154.70, 30), ('Seychelles', -10.10, 51.18, 40), ('Papua New Guinea', -4.60, 159.44, 40),
 ('Glorioso Islands', -11.55, 47.33, 30), ('Tromelin Island', -15.89, 54.52, 20),
 ('Baker & Howland Islands', 0.19, -176.48, 15), ('Baker & Howland Islands', 0.81, -176.62, 15),
 ('Palmyra & Jarvis Islands', -0.37, -160.01, 20), ('Palmyra & Jarvis Islands', 5.88, -162.08, 40), ('Palmyra & Jarvis Islands', 6.39, -162.42, 25),
 ('Pitcairn Island', -25.07, -130.10, 20), ('Pitcairn Island', -24.36, -128.32, 20), ('Pitcairn Island', -23.93, -130.74, 20),
 # small islands that the map does not have, or that lie nearer to the neighbour than to their own country
 ('Dodecanese', 36.14, 29.58, 9), ('Taiwan', 26.16, 119.95, 12), ('Taiwan', 26.37, 120.49, 12), ('Philippines', 6.07, 118.31, 8),
 ('Hawaii', 27.86, -175.85, 25), ('Australia', -17.35, 119.33, 40), ('Australia', -14.05, 121.78, 30), ('Australia', -14.11, 123.55, 10),
 ('Asiatic Russia', 56.40, 143.38, 10), ('Asiatic Russia', 77.50, 82.50, 40), ('Franz Josef Land', 80.15, 36.77, 20),
 ('Marshall Islands', 9.82, 160.90, 20), ('French Polynesia', -20.70, -143.06, 10), ('French Polynesia', -20.40, -143.55, 10),
 ('French Polynesia', -14.82, -138.82, 15), ('French Polynesia', -23.15, -137.12, 10), ('New Caledonia', -18.03, 162.95, 15),
 ('New Caledonia', -18.48, 163.09, 15), ('Venezuela', 12.36, -70.90, 15), ('Venezuela', 12.50, -70.93, 6), ('Brazil', -17.96, -38.70, 10),
 ('Indonesia', -7.00, 118.25, 30), ('Indonesia', -5.65, 106.57, 8), ('Indonesia', -5.74, 106.61, 5), ('Croatia', 42.39, 16.25, 8),
 ('Spain', 39.90, 0.68, 8), ('Scotland', 58.29, -7.59, 10), ('Jersey', 48.97, -2.06, 8), ('Western Kiribati', 3.38, 172.99, 10),
 ('Micronesia', 8.14, 140.39, 15), ('Micronesia', 6.69, 159.76, 10), ('Micronesia', 6.21, 160.70, 10), ('Micronesia', 7.55, 155.25, 25),
 ('Micronesia', 8.56, 151.91, 10), ('Micronesia', 8.69, 152.34, 9), ('Micronesia', 8.60, 152.25, 5), ('Micronesia', 8.43, 151.75, 10),
 ('Micronesia', 6.89, 152.72, 12), ('Micronesia', 6.99, 152.57, 5), ('Micronesia', 5.92, 153.15, 10), ('Micronesia', 6.69, 143.05, 10),
 ('Micronesia', 8.59, 144.51, 10), ('Micronesia', 8.45, 137.49, 20), ('Micronesia', 7.50, 146.24, 15), ('Micronesia', 7.38, 147.03, 8),
 ('Micronesia', 7.25, 144.45, 8), ('Micronesia', 7.60, 149.42, 12), ('Micronesia', 5.55, 153.57, 12), ('Micronesia', 5.45, 153.46, 8),
 ('Micronesia', 8.80, 150.29, 10), ('Micronesia', 5.51, 153.82, 0), ('Micronesia', 5.51, 153.71, 0), ('Micronesia', 1.08, 154.80, 0),
 ('North Cook Islands', -18.07, -163.16, 0), ('South Cook Islands', -18.07, -163.16, 0),      # Palmerston
 ('Dodecanese', 37.46, 26.97, 6), ('Greece', 37.46, 26.97, 0), ('Thailand', 7.74, 98.77, 0), ('French Polynesia', -14.94, -147.70, 0),
 ('Azerbaijan', 40.25, 50.84, 0), ('Marshall Islands', 7.75, 168.98, 0), ('Philippines', 11.06, 123.63, 0),
]

def special(ents, la, lo):
    """The entity of a ring whose middle is (la, lo), where one country of the map is several entities."""
    e = ents[0] if ents else None
    if km(la, lo, 35.94, -3.04) < 8: return ('Spain', 'Ceuta & Melilla')            # Alboran
    if km(la, lo, 25.87, 55.03) < 10: return ('Iran', 'United Arab Emirates')       # Abu Musa
    if km(la, lo, -48.03, 166.60) < 15: return ('N.Z. Subantarctic Is.', 'New Zealand')        # Snares
    if e == 'Kiribati': return ('Western Kiribati',) if lo > 0 else ('Central Kiribati',) if lo < -165 else ('Eastern Kiribati',)
    if e == 'Cook Islands': return ('North Cook Islands',) if la > -14 else ('South Cook Islands',)
    if e == 'French Polynesia':
        if la > -11.5 and lo > -142: return ('Marquesas Islands',)
        if la < -21 and lo < -143: return ('Austral Islands',)
    if e == 'East Malaysia' and lo < 107: return ('West Malaysia',)
    if e == 'FSA': return ('Crozet Island',) if lo < 60 else ('Kerguelen Islands',) if la < -45 else ('Amsterdam & St. Paul Is.',)
    if e == 'NLY': return ('Bonaire',) if la < 14 else ('Saba & St. Eustatius',)
    if e == 'Svalbard' and la < 75.2: return ('Svalbard', 'Bear Island')
    if e == 'Scotland' and la > 59.45 and lo > -2.3: return ('Scotland', 'Shetland Islands')
    if e == 'Solomon Islands' and lo > 165: return ('Temotu Province',)
    if e == 'Greece':
        if la < 35.75 and 23.2 < lo < 26.45: return ('Crete',)
        if la < 37.5 and lo > 26.24: return ('Dodecanese',)
    if e == 'Asiatic Turkey' and lo < 29.2 and la > 40.05 and not (27.3 < lo < 27.9): return ('Asiatic Turkey', 'European Turkey')
    if e == 'Antarctica' and (la > -61.8 or (la > -63.12 and lo < -57)) and -63.5 < lo < -53: return ('South Shetland Islands',)
    return ents

# ---------------------------------------------------------------- the same entity in Club Log, LoTW and older files
ALSO = {}
for line in """
Amsterdam & St. Paul Is.=AMSTERDAM & ST PAUL ISLANDS
Agalega & St. Brandon=AGALEGA & ST BRANDON ISLANDS
Andaman & Nicobar Is.=ANDAMAN & NICOBAR ISLANDS
N.Z. Subantarctic Is.=NEW ZEALAND SUBANTARCTIC ISLANDS|AUCKLAND & CAMPBELL ISLANDS
Baker & Howland Islands=BAKER HOWLAND ISLANDS
Bouvet=BOUVET ISLAND
Chatham Islands=CHATHAM ISLAND
Cocos (Keeling) Islands=COCOS (KEELING) ISLAND
St. Lucia=SAINT LUCIA
St. Vincent=SAINT VINCENT
Glorioso Islands=GLORIOSO ISLAND
Kerguelen Islands=KERGUELEN ISLAND
Kermadec Islands=KERMADEC ISLAND
Mauritius=MAURITIUS ISLAND
Fiji=FIJI ISLANDS
Annobon Island=ANNOBON
Pr. Edward & Marion Is.=PRINCE EDWARD & MARION ISLANDS
St. Martin=SAINT MARTIN
San Andres & Providencia=SAN ANDRES ISLAND
San Felix & San Ambrosio=SAN FELIX ISLANDS
Fed. Rep. of Germany=FEDERAL REPUBLIC OF GERMANY|GERMANY
Sov Mil Order of Malta=SOV MILITARY ORDER OF MALTA
St. Kitts & Nevis=SAINT KITTS & NEVIS
St. Helena=SAINT HELENA
St. Paul Island=SAINT PAUL ISLAND
St. Peter & St. Paul=SAINT PETER AND PAUL ROCKS
Trindade & Martim Vaz=TRINDADE & MARTIM VAZ ISLANDS
Tristan da Cunha & Gough=TRISTAN DA CUNHA & GOUGH ISLANDS
St. Pierre & Miquelon=SAINT PIERRE & MIQUELON
UK Base Areas on Cyprus=UK BASES ON CYPRUS
United States=UNITED STATES OF AMERICA|USA
Vietnam=VIET NAM
DPR of Korea=DPRK (NORTH KOREA)|NORTH KOREA
Republic of Korea=SOUTH KOREA
Brunei Darussalam=BRUNEI
Seychelles=SEYCHELLES ISLANDS
Asiatic Turkey=TURKEY
Cabo Verde=CAPE VERDE
Cote d'Ivoire=IVORY COAST
Rotuma Island=ROTUMA
South Africa=REPUBLIC OF SOUTH AFRICA
Timor - Leste=TIMOR-LESTE|TIMOR LESTE
St. Barthelemy=SAINT BARTHELEMY
Saba & St. Eustatius=SABA & ST EUSTATIUS
Kingdom of Eswatini=SWAZILAND|ESWATINI
North Macedonia=MACEDONIA
Czech Republic=CZECHIA
Slovak Republic=SLOVAKIA
""".strip().splitlines():
    k, v = line.split('='); ALSO[k] = v

# ---------------------------------------------------------------- geometry
def km(la1, lo1, la2, lo2):
    p1, p2 = math.radians(la1), math.radians(la2); d = math.radians((lo2 - lo1 + 540) % 360 - 180)
    a = math.sin((p2 - p1) / 2) ** 2 + math.cos(p1) * math.cos(p2) * math.sin(d / 2) ** 2
    return 12742 * math.asin(min(1, math.sqrt(a)))
def polys(g): return g['coordinates'] if g['type'] == 'MultiPolygon' else [g['coordinates']]
def middle(r):
    xs = [p[0] for p in r]; ys = [p[1] for p in r]
    return (min(ys) + max(ys)) / 2, (min(xs) + max(xs)) / 2
def inside(x, y, r):
    ok = False; j = len(r) - 1
    for i in range(len(r)):
        (xi, yi), (xj, yj) = r[i], r[j]
        if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi) + xi: ok = not ok
        j = i
    return ok
def simplify(r):
    size = max(max(p[0] for p in r) - min(p[0] for p in r), max(p[1] for p in r) - min(p[1] for p in r))
    eps = min(EPS, size / 12)
    if len(r) < 6: return r
    # a ring starts and ends on one point: cut it at the point farthest from there
    m = max(range(len(r)), key=lambda i: (r[i][0] - r[0][0]) ** 2 + (r[i][1] - r[0][1]) ** 2)
    keep = {0, m, len(r) - 1}; st = [(0, m), (m, len(r) - 1)]
    while st:
        a, b = st.pop()
        if b - a < 2: continue
        c = math.cos(math.radians(r[a][1])); x1, y1 = r[a][0] * c, r[a][1]; dx, dy = r[b][0] * c - x1, r[b][1] - y1; L = dx * dx + dy * dy
        best, bi = -1, a
        for i in range(a + 1, b):
            x, y = r[i][0] * c - x1, r[i][1] - y1
            t = 0 if L == 0 else max(0, min(1, (x * dx + y * dy) / L))
            q = (x - t * dx) ** 2 + (y - t * dy) ** 2
            if q > best: best, bi = q, i
        if best > eps * eps: keep.add(bi); st += [(a, bi), (bi, b)]
    out = [r[i] for i in sorted(keep)]
    return out if len(out) >= 4 else r
def clip_north(r, la):
    out = []
    for a, b in zip(r, r[1:]):
        if a[1] >= la: out.append(a)
        if (a[1] >= la) != (b[1] >= la): out.append([a[0] + (b[0] - a[0]) * (la - a[1]) / (b[1] - a[1]), la])
    if out and out[0] != out[-1]: out.append(out[0])
    return out

def main(folder, ctydat, output):
    load = lambda n: json.load(open(f'{folder}/ne_10m_{n}.geojson', encoding='utf-8'))['features']
    ents = {}                                       # name -> prefix, in the order of cty.dat
    for line in open(ctydat, encoding='latin-1'):
        if not line[:1].isspace() and line.count(':') >= 8:
            f = [x.strip() for x in line.split(':')]; ents[f[0]] = f[7]
    area = {n: [] for n in ents}                    # name -> [(outer, [holes])]
    pool, taken = [], set()
    def add(poly, names):
        la, lo = middle(poly[0])
        size = max(max(p[1] for p in poly[0]) - min(p[1] for p in poly[0]), max(p[0] for p in poly[0]) - min(p[0] for p in poly[0]))
        for i, (n, pla, plo, rad) in enumerate(P):
            if rad and size < 5 and km(la, lo, pla, plo) <= rad and (n != 'Franz Josef Land' or la > 79.5): names = (n,); taken.add(i); break
        else: names = special(names, la, lo)
        for n in names: area[n].append((poly[0], poly[1:]))
        pool.append((poly[0], names))
    for f in load('admin_0_map_subunits'):
        s, name = f['properties']['SU_A3'], f['properties']['SUBUNIT']
        if s in SKIP: continue
        names = U.get(s) or ((name,) if name in ents or name in ('Kiribati', 'Cook Islands') else (s,) if s in ('FSA', 'NLY') else None)
        if names is None: sys.exit(f'no entity for {name} {s}')
        for p in polys(f['geometry']):
            if s == 'MAR': p = [clip_north(p[0], 27.667)]
            add(p, names)
    ASIA = set('ALT AMU BA BU CHE ZAB CHU AL IRK KAM KEM KHA KK KHM KYA KGN MAG NVS OMS ORE PRI SA SAK SVE TOM TY TYU YAN YEV X01~'.split())
    for f in load('admin_1_states_provinces'):
        a = f['properties']['adm0_a3']; iso = str(f['properties']['iso_3166_2'])
        # the holes are left out: a region inside a region, and around Maykop land that no region has
        if a == 'RUS' and iso.startswith('RU-') and iso != 'RU-KGD':
            for p in polys(f['geometry']): add(p[:1], ('Asiatic Russia',) if iso[3:] in ASIA else ('European Russia',))
        if f['properties']['name'] == 'Ayion Oros':
            for p in polys(f['geometry']): area['Mount Athos'].append((p[0], p[1:]))
    for f in load('admin_0_disputed_areas'):
        n = f['properties'].get('BRK_NAME'); give = {'Golan Heights': 'Syria', 'Shebaa Farms': 'Lebanon', 'Halayib Triangle': 'Sudan', 'Abyei': 'Republic of South Sudan',
              'Azad Kashmir': 'India', 'Gilgit-Baltistan': 'India', 'Jammu and Kashmir': 'Pakistan', 'Aksai Chin': 'India', 'Arunachal Pradesh': 'China',
              'West of Essequibo River': None, 'East Jerusalem': 'Palestine'}.get(n)
        if give:
            for p in polys(f['geometry']): area[give].append((p[0], p[1:]))
        if n == 'W. Sahara':                        # the part that Morocco holds
            for p in polys(f['geometry']): area['Western Sahara'].append((p[0], p[1:]))
        if n and ('Chafarinas' in n or 'Alhucemas' in n or 'Gomera' in n or 'Perejil' in n):
            for p in polys(f['geometry']): area['Ceuta & Melilla'].append((p[0], p[1:]))
    # the smallest islands carry no name in the map: each belongs to the nearest land
    cells = {}
    for r, names in pool:
        for x, y in r[::3] if len(r) > 60 else r: cells.setdefault((math.floor(x), math.floor(y)), []).append((x, y, names))
    far = 0
    for f in load('minor_islands'):
        for p in polys(f['geometry']):
            la, lo = middle(p[0]); best = None
            for R in (1, 3, 8):
                c = [q for i in range(-R, R + 1) for j in range(-R, R + 1) for q in cells.get((((math.floor(lo) + i + 180) % 360) - 180, math.floor(la) + j), ())]
                if c: best = min(c, key=lambda q: km(la, lo, q[1], q[0])); break
            d = km(la, lo, best[1], best[0]) if best else 9999
            if d > 250: far += 1; print('far islet', round(la, 2), round(lo, 2), best and best[2], round(d)); 
            if best: add(p, best[2])
    for i, (n, la, lo, rad) in enumerate(P):
        if i in taken: continue
        d = 0.01; area[n].append(([[lo - d, la - d], [lo - d, la + d], [lo + d, la + d], [lo + d, la - d], [lo - d, la - d]], [])); print('box', n, la, lo)
    unknown = [n for n in ALSO if n not in ents]
    if unknown: sys.exit(f'not in cty.dat: {unknown}')
    empty = [n for n in area if not area[n]]; print('EMPTY', empty)
    pts = 0
    with open(output, 'w', encoding='utf-8', newline='\n') as o:
        o.write(HEAD)
        for n, prefix in ents.items():
            rings = []
            for outer, holes in area[n]:
                rings.append((1, simplify(outer)))
                rings += [(-1, simplify(h)) for h in holes if max(p[0] for p in h) - min(p[0] for p in h) > 0.02]
            o.write(f'{n}\t{prefix.lstrip("*")}\t{MARGIN_KM}' + ('\t' + ALSO[n] if n in ALSO else '') + f'\n{len(rings)}\n')
            for sign, r in rings:
                small = max(p[0] for p in r) - min(p[0] for p in r) < 0.1     # 3 decimals are 110 m, 4 are 11 m
                fmt = lambda v: (('%.4f' if small else '%.3f') % v).rstrip('0').rstrip('.')
                pts += len(r); o.write(f'{sign * len(r)} ' + ' '.join(fmt(p[0]) + ' ' + fmt(p[1]) for p in r) + '\n')
    print(len(ents), 'entities', pts, 'points')

HEAD = '''# HolyLogger: the area of every ham radio entity, for the check of a locator against the country of a QSO.
# Made by tools/build_dxcc_boundaries.py - do not edit by hand.  Names as in cty.dat (QSO.Country).
# Source: Natural Earth 1:10m Cultural Vectors (public domain, naturalearthdata.com); reefs and buildings that are
# not on that map are small boxes at their known place.
# Format: repeating blocks of
#   name<TAB>prefix<TAB>km that a locator may lie outside[<TAB>other names, with | between]
#   <ring-count>
#   <point-count> lon lat lon lat ...   (one line per ring; a minus before the count = a hole, land of another entity)
'''
if __name__ == '__main__': main(*sys.argv[1:4])
