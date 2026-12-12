# Shapefile Refresh Plan

<!-- cspell:ignore irgq Hostos Ditmas Douglaston HRHP MODZCTA Queensboro Willoughby ZCTA ZCTAs borocd borocode calda damg desda dsny enfh gfnw gkve gpmc gthc hcne landmarkty lpnumb mpzq ncre nybb nycd nynta nypp phvi planimetric pvji qexa qhxs sitede sitest skyk xbvj yuvp -->

Phase 0 (a merge to `master` publishes `files/` to the production bucket) is
done; see the [archive](archive/shapefile-refresh-plan-2026-11.md) (PRs 551,
552, 554, 555 and 556). Phases 1 to 4 bring the shapefiles in `files/`, two to eight
years old, up to date from NYC Open Data. They are paused: only the landmark
shapes have clients today.

Production reads the GCS bucket `files-shapes`, not `files/`; every refresh is a
pull request that changes `files/`, and merging publishes and deploys it. CoreDataStore
uses three shapes (Individual Landmark Sites, Historic Districts, Scenic
Landmarks), looked up by LP number.

## Owner steps

| Item | Owner | Notes |
| --- | --- | --- |
| Projection for the NTA, borough and precinct shapes: (a) City Planning's own releases (same projection and fields; owner supplies the download links) or (b) Open Data exports in WGS 84, switching those shapes to `Datum.Wgs84` and reading codes as numbers | Owner | Blocks phase 1 |
| One decision per shape in phase 3 | Owner | |
| Source of the National Register points (phase 4) | Owner | Found 2026-11-20: NYS SHPO's [National Register of Historic Places](https://data.ny.gov/d/iisn-hnyv) on data.ny.gov (see phase 4) |
| Review this plan | Owner | |

## Inventory

Compared on 2026-11-01 against a fresh Open Data export
(`https://data.cityofnewyork.us/api/geospatial/<id>?method=export&format=Shapefile`).

| Shape (`ShapeProperties`) | Source | Rows (local → source) | Phase |
| --- | --- | --- | --- |
| `IndividualLandmarkHistoricDistricts` | `gpmc-yuvp` | 37,521 → 38,105 | 1 |
| `NeighborhoodTabulationAreas` | `9nt8-h7nd` | 262 → 262 | Done 2026-12-06 (NavigatorMapsAPI map outlines plan; WGS 84 export) |
| `BoroughBoundaries` | `gthc-hcne` | 5 → 5 | Done 2026-11-22 ([map layers plan](archive/map-layers-plan-2026-11.md); WGS 84 export) |
| `NypdPolicePrecincts` | `y76i-bdw7` | 77 → 78 | 1 |
| `IndividualLandmarkSite` | `buis-pvji` (map view `ts56-fkf5`) | 1,520 → 1,545 + 1 kept | Done 2026-12-12 (`scripts/refresh-shapes.py IndividualLandmarkSite`) |
| `HistoricDistricts` | `skyk-mpzq` (map view `xbvj-gfnw`) | 159 → 141 + 18 kept | Done 2026-11-22 ([map layers plan](archive/map-layers-plan-2026-11.md)) |
| `ScenicLandmarks` | `qexa-qpj6` (map view `gi7d-8gt5`) | 11 → 8 + 3 kept | Done 2026-11-22 ([map layers plan](archive/map-layers-plan-2026-11.md)) |
| `CommunityDistricts` | `5crt-au7u` | 71 → 71 | 2 |
| `DSNYDistricts` | `i6mn-amj2` | 59 → 59 | 2 |
| `NypdSectors` | `5rqd-h5ci` | 302 → 303 | 3 |
| `NychaDevelopments` | `phvi-damg` | 302 → 216 | 3 |
| `Parks` | `enfh-gkve` (Parks Properties) or `y6ja-fw4f` (planimetric) | 12,491 → 2,061 / 13,205 | 3 |
| `ZipCodes` | `35j5-n34v` (ZIP Code Tabulation Areas) | 263 → 221 | 3 |
| `Subway` | MTA `i9wp-a4ja` on data.ny.gov (Subway Entrances and Exits: 2024) | 1,928 → 2,120 | Done 2026-11-29 (`scripts/refresh-shapes.py Subway`) |
| `SubwayServiceLines` | MTA `s692-irgq` on data.ny.gov | added 2026-11-20 with 29 | Current |
| `NationalRegisterHistoricPlaces` | NYS SHPO `iisn-hnyv` on data.ny.gov (shapefile export) | 6,417 → 6,560 | 4 |
| `Neighborhoods` (2010 NTAs) | retired; replaced by the 2020 NTAs | 195 | 4 |

`SubwayServiceLines` (the routes `/api/v1/Subway/lines` draws) was added from the
MTA's export on 2026-11-20 in WGS 84, so it starts current. On the same day the
flat file `Subway_Station_Locations/Stations.csv` was replaced with the MTA's
current station list (data.ny.gov `39hk-dx4f`, updated 2026-11-19): the same 496
rows (493 stations), its columns in a new order and with CBD, ADA Northbound, ADA
Southbound and Georeference added. Against the 2020-12-28 file, 20 stations'
daytime routes changed (among them the F and M swap on the 63 St line and 53 St,
Q-only stops on the Brighton line, and the 7 at Queensboro Plaza's station 461), 10
stations were renamed (such as 149 St-Hostos and Christopher St-Stonewall) and 46
ADA values changed. `Subway_Complex/StationComplexes.csv` is not refreshed.

## Next

| Item | Who | Blockers |
| --- | --- | --- |
| Phase 1: `scripts/refresh-shapes.py` (download by dataset id, rename to the configured base name, refuse to write if fields differ, print rows and keys added and removed), record each shape's id, URL, date and rows in `files/README.md`, refresh the four phase 1 shapes, with tests | Agent or Claude | The projection decision |
| Phase 2: Community Districts and DSNY Districts (renamed fields, tests); the three landmark shapes are done | Agent or Claude | None |
| CoreDataStore landmark update plan (a separate document in CoreDataStore) | Claude | Phase 1 merged |

**Phase 1** (four shapes whose fields and features match today's, plus new rows).
Tests: each loads with the expected count; the 2020 NTA at 40.7158766, −73.9852317
is `MN0302`; the buildings data has LP-02692. Open Data writes whole-number codes
as decimals (`borocode` "1.0000…"). The buildings `.dbf` is over 100 MB, so
commit it as `<base>.dbf.zip` (the convention in the archive). The `bbl_int` and
`sc_flag` fields are gone from the buildings data; MicroService doesn't read them.

**Phase 2** (`IndividualLandmarkSite`, `HistoricDistricts`, `ScenicLandmarks`,
`CommunityDistricts`, `DSNYDistricts`; the first three draw every landmark outline
on CoreDataStore's map). Renamed fields, which the mapping profiles read:

| Shape | Old fields | New fields |
| --- | --- | --- |
| Individual Landmark Sites | `date_des_d`, `landmark_t`, `lpc_site_d`, `lpc_site_s` | `desdate`, `landmarkty`, `lpc_sitede`, `lpc_sitest` |
| Historic Districts, Scenic Landmarks | `desdate`, `caldate` | `date_desda`, `time_desda`, `date_calda`, `time_calda` |
| Community Districts | `borocd` | `boro_cd` |
| DSNY Districts | `fid`, `globalid` | `objectid` |

The LP number fields CoreDataStore looks up (`lpc_lpnumb`, `lp_number`) are
unchanged. Individual Landmark Sites were refreshed on 2026-12-12 with the field
names the profile reads: 24 sites designated from May 2023 to April 2026 added
(LP-02657 to LP-02696), and the city's file now has every site the 2023 file had
except LP-00317A, which it calls LP-00317 (kept under both numbers, as CoreDataStore
has both). Local features missing from the city's file: 15 Historic Districts (including Murray Hill LP-02102, Douglaston
Hill LP-02155; some are merges, such as Carnegie Hill into Expanded Carnegie Hill),
and 3 Scenic Landmarks (Ocean Parkway LP-00871, Eastern Parkway LP-00998,
Riverside Park LP-02002), both kept since 2026-11-22. New in the city's file: 5 districts (including Willoughby-Hart, Beverley Square West, Ditmas
Park West). Until this phase refreshes the file, add each new district with
`scripts/add-historic-districts.py`.

## Later

- **Phase 3, shapes the city redefined** (none used by CoreDataStore): NYPD
  Sectors (new `nco_phase`, `sector_ind`; `phase`, `sct_text` and others gone);
  NYCHA Developments (302 → 216); Parks (Parks Properties `enfh-gkve` is the
  better source for "which park is this in"); ZIP codes (only the Census
  tabulation areas remain, a different geography). Subway Entrances was refreshed
  on 2026-11-29 (2,120 MTA entrances and exits, for `/api/v1/Subway/entrances`).
  `Subway_Stations/` is in git, unread by any shape; the MTA's `Stations.csv` replaces it.
- **Phase 4:** National Register points and Neighborhoods.
  - **National Register points:** the source is NYS SHPO's
    [National Register of Historic Places](https://data.ny.gov/d/iisn-hnyv) (`iisn-hnyv`,
    data.ny.gov; the owner found it on 2026-11-20). The current `HRHP` shapefile is an older
    export of it: the same fields (`resource_name`, `county`, `national_register_date`,
    `sphinx_number`, `x`, `y`, cut to 10-character DBF names). The data.ny.gov shapefile
    export works (`api/geospatial/iisn-hnyv?method=export&format=Shapefile`, 485 KB,
    WGS 84 points). It has 6,560 points statewide (1,052 in the five boroughs), all with a
    position, against 6,417 here.
  - Caveats: the dataset was last updated 2024-09-10 (newest listing 2024-08-26), so
    listings since then are missing. It has no NPS reference number: `sphinx_number` is the
    State's own id (e.g. `90NR01060`). Its listing dates are not authoritative: in Navigator's
    2026-11-19 listing-date review, every date where it and the NPS disagreed was settled in
    the NPS's favour. The NPS's own list
    (`national-register-listed_YYYYMMDD.xlsx` on nps.gov) is the source for reference
    numbers and dates; this dataset is the source for the points.
  - The refresh follows phase 4's rules: export, compare with the current shapefile (rows,
    fields), replace `files/National_Register_ Historic_Places/WGS84/HRHP.*`, and check the
    `NationalRegisterHistoricPlaces` model still reads it (the export's DBF field names may
    differ from the truncated `resource_n`, `date_natio`, `time_natio`, `sphinx_num`).
  - **Neighborhoods** (2010 NTAs): keep for existing callers or remove.
- **Vector DB context.** Refreshing all shapes gives nyc-landmarks-vector-db the
  borough, district, NTA, precinct, park, ZIP and subway context for each landmark.
- **Downstream.** CoreDataStore's `LPCReport` (LPC's `landmarks.js`, 13 designations
  from 2025 to 2026 missing), `lpc_designated_sites` (`ncre-qhxs`), `LPCLocation`
  (PLUTO 26v2, 2020 NTAs), photos and PDFs, and the map outline (phase 2) depend
  on phases 1 and 2.

## Validation for every pull request

- `make check`, `make build` and `make test` pass; CI passes on the head commit.
- The refresh summary for each shape is in the pull request: rows before and
  after, keys added and removed.
- The Codex review is complete, and every thread is answered and resolved.
- After a production upload: the new revision serves 100% of traffic, each
  refreshed shape answers a known lookup, and CoreDataStore's landmark pages
  still show their outlines.
