# Cemetery Sections Plan

The owner asked on 2026-12-03 for Green-Wood Cemetery's burial sections on the Green-Wood map
of maps.navigatorglass.com, as an overlay with each section's number. Green-Wood publishes its
sections and its lots on its own ArcGIS server, so the sections become one more map layer
(`CemeterySections`, like the [map layers](archive/map-layers-plan-2026-11.md)), and a new MCP
tool looks up a lot's position from its section and lot number.

## Status

![Live](https://img.shields.io/badge/Live-brightgreen) deployed ·
![Done](https://img.shields.io/badge/Done-blue) data saved ·
![In review](https://img.shields.io/badge/In%20review-yellow) pull request open ·
![Owner step](https://img.shields.io/badge/Owner%20step-orange) waiting on the owner ·
![Proposed](https://img.shields.io/badge/Proposed-lightgrey) not started

| # | Phase | Repository | Status |
| --- | --- | --- | --- |
| 1 | `CemeterySections` shape and layer, with the section as each feature's `label` | [MicroService #600](https://github.com/stuartshay/MicroService/pull/600) | ![Live](https://img.shields.io/badge/Live-brightgreen) 2026-12-03 |
| 2 | Maps accept the `CemeterySections` layer | [NavigatorMapsAPI #140](https://github.com/stuartshay/NavigatorMapsAPI/pull/140) | ![Live](https://img.shields.io/badge/Live-brightgreen) 2026-12-03 |
| 3 | Write each feature's label on the map, and the layer's credit in the legend | [NavigatorMaps.UI #348](https://github.com/stuartshay/NavigatorMaps.UI/pull/348) | ![Live](https://img.shields.io/badge/Live-brightgreen) 2026-12-03 |
| 4 | The layer in `create_map` and `update_map`; a `cemetery_lot` tool (section and lot to position) | [Navigator.MCP #77](https://github.com/stuartshay/Navigator.MCP/pull/77) | ![Live](https://img.shields.io/badge/Live-brightgreen) 2026-12-03 |
| 5 | Turn the layer on for the Green-Wood map; check the Green-Wood pins against their lots | Claude, through the MCP | ![Done](https://img.shields.io/badge/Done-blue) 2026-12-03 |
| 6 | Find the section and lot of the graves phase 5 could not place, on Find a Grave | Owner, then Claude | ![Owner step](https://img.shields.io/badge/Owner%20step-orange) |

Phases 1–4 deployed on 2026-12-03 (MicroService revision `microservice-api-00204-v6m`,
NavigatorMapsAPI `navigator-maps-api-00094-5hj`). The [Green-Wood map](https://maps.navigatorglass.com/map/558c275cf5094cd685a3723b)
draws the sections from version 4, with their numbers from zoom 16.

## Source

Green-Wood's ArcGIS server (`gardens.green-wood.com/server/rest/services`), credited to
"Alliance for Public Gardens GIS, Green-Wood Cemetery". It needs no sign-in and states no
license.

| Layer | What it has | Used for |
| --- | --- | --- |
| `Hosted/Grave_Lot_Sections` | 227 section outlines with `section` (1–207, 197A, A–S without I, Q; Arbor, Rosewood) | Phase 1 snapshot |
| `Hosted/Memorial_Lots_and_Sections` | About 148,000 lots and graves: `level1` (section), `level2` (lot), `location`, latitude, longitude | Phase 4 lot tool |

On 2026-12-03 the lots put Horace Greeley (Section 35, Lot 2344) and Henry Evelyn Pierrepont
(68/534) within 14 m of the owner's photos, and corrected George C. Tilyou (62/29049, 101 m) and
the Brooklyn Theatre Fire monument (N/22427, 941 m).

**Woodlawn:** no public source. Its only ArcGIS layer (`Woodlawn_Sections`, an AppGeo account)
needs a sign-in, OpenStreetMap has no sections there, and the web has only the 1912, 1920 and
1938 maps. Woodlawn can be added to `CemeterySections` if the Woodlawn Conservancy shares its
sections.

## Pin check (phase 5, 2026-12-03)

Each grave's section and lot came from Green-Wood's own
[burial search](https://www.green-wood.com/burial_search/), by name and year of burial; its
earliest records are incomplete (Horace Greeley's own 1872 burial is missing, his family's later
ones are there). Lot numbers look unique across the cemetery: four lots were filed one section
over from the map server (Charlotte Canda 92 → 106, Gottschalk M → N, Gerard 108 → 109, a Peter
Lawson lot 171 → 172), so `cemetery_lot` is run with the map server's section when a lot is not
found. Of the map's 49 grave pins:

- 4 were placed earlier the same day from their lots: Greeley, Pierrepont, Tilyou and the
  Brooklyn Theatre Fire.
- 27 are within 20 m of their lot's centre (Friedrick Rollwagen checked against Magdalena's lot,
  67/1935, which shares his pin).
- 6 were moved to their lot's centre with the owner's approval: Louis Bonard (N/19935, 937 m) and
  Do-Hum-Me (41/236, 898 m), which shared one placeholder point; George Kerr (2/2413, 93 m, next
  to Henry Fargis's 2/2414); John Correja (72/1417, 81 m); James Wall Finn (13/8947, 74 m, off the
  Arctic Monument's point); and Peter Lawson (33/3872, 37 m, the lot of his granddaughter Jensine
  Gomard).
- 12 are open for phase 6, below, with Joseph Alfred Perry, who is not on the map.

### Phase 6: graves to look up on Find a Grave

Find a Grave refuses automated reads, so these need a person: open the search, find the memorial
at Green-Wood, and note its plot (Find a Grave writes it as "Section 35, Lot 2344"). Claude then
runs `cemetery_lot` with the attraction and previews the move.

| Attraction | Id | Why it is open | Find a Grave |
| --- | --- | --- | --- |
| Monument to the Cassard Family | `557a5c488a3638298ddf2edf` | Two family lots in the records, 35/6961 (326 m) and 187/22715 (1,167 m) from the pin | [search](https://www.findagrave.com/memorial/search?firstname=&lastname=Cassard) |
| The Drummer Boy (Clarence D. Mackenzie, d. 1861) | `55293a15912913b260eb760f` | The records give 115/13536, which the map server does not have | [search](https://www.findagrave.com/memorial/search?firstname=Clarence&lastname=Mackenzie&deathyear=1861&deathyearfilter=exact) |
| George Washington Whistler (1800–1849) | `55864f62f5094cd685a37232` | Not in the burial search | [search](https://www.findagrave.com/memorial/search?firstname=George&lastname=Whistler&deathyear=1849&deathyearfilter=exact) |
| McDonald Clarke (1798–1842) | `55863bcdf5094cd685a37228` | Not in the burial search | [search](https://www.findagrave.com/memorial/search?firstname=McDonald&lastname=Clarke&deathyear=1842&deathyearfilter=exact) |
| De Robigne Mortimer Bennett (1818–1882) | `55a5cfaef5094cd685a37255` | Not in the burial search | [search](https://www.findagrave.com/memorial/search?firstname=De+Robigne&lastname=Bennett&deathyear=1882&deathyearfilter=exact) |
| William Moir Smith | `55a5bef6f5094cd685a37251` | Not in the burial search | [search](https://www.findagrave.com/memorial/search?firstname=William&lastname=Smith) |
| Oscar and Maggie B. Dietzel (d. 1893) | `556d0db2083cd88a44265dad` | Not in the burial search | [search](https://www.findagrave.com/memorial/search?firstname=Oscar&lastname=Dietzel&deathyear=1893&deathyearfilter=exact) |
| Rose Merello Guarino | `556d110e083cd88a44265dae` | Not in the burial search | [search](https://www.findagrave.com/memorial/search?firstname=Rose&lastname=Guarino) |
| John Anderson | `557a49eb8a3638298ddf2edd` | 102 John Andersons; no dates on the attraction | [search](https://www.findagrave.com/memorial/search?firstname=John&lastname=Anderson) |
| John William McKay (1831–1902) | `55863f4bf5094cd685a3722a` | Seven John McKays, none buried in 1902 | [search](https://www.findagrave.com/memorial/search?firstname=John&lastname=McKay&deathyear=1902&deathyearfilter=exact) |
| Colonel Abraham S. Vosburgh (1825–1861) | `55864c3ff5094cd685a37231` | The only Vosburgh found is Abraham P., buried 1856 | [search](https://www.findagrave.com/memorial/search?firstname=Abraham&lastname=Vosburgh&deathyear=1861&deathyearfilter=exact) |
| DeWitt Clinton (1769–1828) | `55370500083cd88a44265c43` | The record gives lot 604 without a section | [search](https://www.findagrave.com/memorial/search?firstname=DeWitt&lastname=Clinton&deathyear=1828&deathyearfilter=exact) |
| Joseph Alfred Perry (not on the map) | `557a7d4c8a3638298ddf2ee6` | Pin still at a placeholder | [search](https://www.findagrave.com/memorial/search?firstname=Joseph&lastname=Perry) |

## Decisions (owner, 2026-12-03)

| # | Question | Answer |
| --- | --- | --- |
| D1 | Live link or copy? | A snapshot in `files/`, credited to Green-Wood, refreshed by hand with `scripts/fetch-cemetery-sections.py` |
| D2 | Layer name | `CemeterySections`, so another cemetery can join it |
| D3 | Lot lookup | An MCP tool. It reads Green-Wood's lots live (too many to copy) and gives a lot's position, for checking and placing pins |

## Design

- **Shape:** `files/Cemetery_Sections/WGS84/Cemetery_Sections`, polygons with `section` (35),
  `name` (Section 35) and `cemetery` (Green-Wood Cemetery). `GET /api/v1/FeatureService` looks
  a section up by point.
- **Layer:** `CemeterySections` in `LayerCatalog`, color `#BE185D`, title `name`, detail
  Cemetery. A layer can now name a label field: `GET /api/v1/Layers/{key}` then gives each
  feature a `label` (the section number), which the maps site writes on the map. Other layers
  are unchanged.
- **Maps site:** a feature with a `label` gets its text at the middle of its outline from zoom
  16, where the sections are large enough to read; the legend shows the layer's source.
- **Lot tool:** `cemetery_lot` with `section` and `lot` (and later `cemetery`) returns the lot's
  position, its section and the distance and bearing from a given attraction's pin, with
  Green-Wood as the source. Reads go to Green-Wood's server at the MCP's usual pace.

## Validation

- Phase 1: script tests (`scripts/test_fetch_cemetery_sections.py`), the shape and layer tests
  (227 sections; Greeley's lot is in Section 35, the Brooklyn Theatre Fire lot in Section N),
  and the post-deploy smoke check (`CemeterySections` at Greeley's lot answers 35).
- Phases 2–4: each repository's tests; after the deploys, the Green-Wood map shows the sections
  with their numbers, and `cemetery_lot` finds 35/2344 at Greeley's pin.
