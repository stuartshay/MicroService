# Cemetery Sections Plan

The owner asked on 2026-12-03 for Green-Wood Cemetery's burial sections on the Green-Wood map
of maps.navigatorglass.com, as an overlay with each section's number. Green-Wood publishes its
sections and its lots on its own ArcGIS server, so the sections become one more map layer
(`CemeterySections`, like the [map layers](archive/map-layers-plan-2026-11.md)), and a new MCP
tool looks up a lot's position from its section and lot number.

## Status

![Live](https://img.shields.io/badge/Live-brightgreen) deployed ·
![In review](https://img.shields.io/badge/In%20review-yellow) pull request open ·
![Owner step](https://img.shields.io/badge/Owner%20step-orange) waiting on the owner ·
![Proposed](https://img.shields.io/badge/Proposed-lightgrey) not started

| # | Phase | Repository | Status |
| --- | --- | --- | --- |
| 1 | `CemeterySections` shape and layer, with the section as each feature's `label` | MicroService | ![In review](https://img.shields.io/badge/In%20review-yellow) |
| 2 | Maps accept the `CemeterySections` layer | NavigatorMapsAPI | ![Proposed](https://img.shields.io/badge/Proposed-lightgrey) |
| 3 | Write each feature's label on the map, and the layer's credit in the legend | NavigatorMaps.UI | ![Proposed](https://img.shields.io/badge/Proposed-lightgrey) |
| 4 | The layer in `create_map` and `update_map`; a `cemetery_lot` tool (section and lot to position) | Navigator.MCP | ![Proposed](https://img.shields.io/badge/Proposed-lightgrey) |
| 5 | Turn the layer on for the Green-Wood map; check the Green-Wood pins against their lots | Claude, through the MCP | ![Proposed](https://img.shields.io/badge/Proposed-lightgrey) |

Phase 2 needs 1 deployed. Phases 3 and 4 need 2. Navigator.UI's map edit page lists the layers
from `GET /api/v1/Layers`, so it offers the new layer once phase 1 is live.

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
