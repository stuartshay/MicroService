# Data Files

<!-- cspell:ignore 4j29 i5ry mzxg pwib mctv Greenstreets rvih nhyn mk9u qu7i feuq bdha 6eqy qeta 4kqg vzj6 pcjy p4pf fyc4 gpxw bq7a yqww f9f3 irgq gpmc yuvp gthc hcne buis pvji fkf5 skyk mpzq xbvj gfnw qexa qpj6 gi7d 8gt5 5crt au7u i6mn amj2 5rqd h5ci phvi damg enfh gkve y6ja fw4f 35j5 n34v i9wp a4ja 9nt8 h7nd y76i bdw7 nybb nycd dsny nynta nypp -->

The datasets the API serves, versioned with the code. `files/` is the source of
truth: merging a change here publishes it to the `files-shapes` bucket before the
deploy, and Cloud Run reads the bucket (mounted read-only at `/mnt/data/shapes`).
See "Datasets" in the [README](../README.md) for how publishing works, and the
[shapefile refresh plan](../docs/shapefile-refresh-plan.md) for bringing them up to
date. A `.dbf` over GitHub's 100 MB limit is committed as `<name>.dbf.zip`.

## Shapes

Served by `/api/v1/FeatureService` under the key in the first column. Sources are
NYC Open Data dataset ids (`https://data.cityofnewyork.us/d/<id>`), as recorded
in the refresh plan's inventory on 2026-11-01.

| Key | Folder and file | Datum | Source |
| --- | --- | --- | --- |
| `BoroughBoundaries` | `Borough_Boundaries/WGS84/nybb` | WGS84 | `gthc-hcne` (map view `yqww-f9f3`), refreshed 2026-11-22 |
| `CommunityDistricts` | `Community_Districts/nycd` | NAD83 | `5crt-au7u` |
| `DSNYDistricts` | `DSNY_Districts/WGS84/dsny` | WGS84 | `i6mn-amj2` |
| `HistoricDistricts` | `Historic_Districts/WGS84/Historic_Districts` | WGS84 | `skyk-mpzq` (map view `xbvj-gfnw`), refreshed 2026-11-22: 141 from the city and 18 kept |
| `IndividualLandmarkSite` | `Individual_Landmark_Sites/Individual_Landmark_Sites` | WGS84 | `buis-pvji` (map view `ts56-fkf5`), refreshed 2026-12-12: 1,545 from the city and 1 kept (LP-00317A) |
| `IndividualLandmarkHistoricDistricts` | `LPC_Individual_Landmark_and_Historic_Building_Database/…_20231209` | WGS84 | `gpmc-yuvp` |
| `NationalRegisterHistoricPlaces` | `National_Register_Historic_Places/NRHP` | WGS84 | NPS National Register geospatial dataset ([IRMA 2319397](https://irma.nps.gov/DataStore/Reference/Profile/2319397), 2026-09-18 edition), refreshed 2026-12-16 with `scripts/refresh-national-register.py`: 6,495 New York State properties, one point each, keyed by NRIS reference number; positions outside their county are corrected in `scripts/national-register-positions.csv` (142) or left out (3) |
| `Neighborhoods` | `Neighborhoods/nynta` | NAD83 | 2010 Neighborhood Tabulation Areas, retired |
| `NeighborhoodTabulationAreas` | `Neighborhood_Tabulation_Areas/WGS84/nynta2020` | WGS84 | `9nt8-h7nd`, 262 areas, refreshed 2026-12-06 (data updated 2026-11-02); replaces DCP's 2021 State Plane release |
| `NypdPolicePrecincts` | `NYPD_Police_Precincts/nypp` | NAD83 | `y76i-bdw7` |
| `NypdSectors` | `NYPD_Sectors/NYPD_Sectors` | NAD83 | `5rqd-h5ci` |
| `NychaDevelopments` | `NYCHA_Developments/NYCHA_Developments` | NAD83 | `phvi-damg` |
| `Parks` | `Park/PARK` | NAD83 | `enfh-gkve` (Parks Properties) or `y6ja-fw4f` (planimetric open space) |
| `ScenicLandmarks` | `Scenic_Landmarks/WGS84/Scenic_Landmarks` | WGS84 | `qexa-qpj6` (map view `gi7d-8gt5`), refreshed 2026-11-22: 8 from the city and 3 kept |
| `Subway` | `Subway_Entrances/Subway_Entrances` | WGS84 | MTA `i9wp-a4ja` on data.ny.gov (Subway Entrances and Exits: 2024), 2,120 entrances and exits, refreshed 2026-11-29; also served by `/api/v1/Subway/entrances` |
| `SubwayServiceLines` | `Subway_Service_Lines/Subway_Service_Lines` | WGS84 | MTA `s692-irgq` on data.ny.gov (Subway Service Lines, exported 2026-11-20) |
| `ZipCodes` | `Zip_Codes/ZIP_CODE_040114` | NAD83 | 2014 ZIP boundaries; Open Data now has only ZIP Code Tabulation Areas (`35j5-n34v`) |
| `PrivatelyOwnedPublicSpaces` | `Privately_Owned_Public_Spaces/WGS84/POPS` | WGS84 | `rvih-nhyn` (map view `qeta-4kqg`), 392 building points, added 2026-11-22 |
| `Greenstreets` | `Greenstreets/WGS84/Greenstreets` | WGS84 | `mk9u-qu7i` (map view `vzj6-pcjy`), 2,755, added 2026-11-22 |
| `Libraries` | `Libraries/WGS84/Libraries` | WGS84 | `feuq-due4` (map view `p4pf-fyc4`), 216, data last updated 2016, added 2026-11-22 |
| `PostOffices` | `Post_Offices/WGS84/Post_Offices` | WGS84 | `bdha-6eqy` (map view `gpxw-bq7a`), 230, data last updated 2014, added 2026-11-22 |
| `CemeterySections` | `Cemetery_Sections/WGS84/Cemetery_Sections` | WGS84 | Green-Wood Cemetery's own section outlines (Alliance for Public Gardens GIS, Green-Wood Cemetery), 227 sections, snapshot 2026-12-03 by `scripts/fetch-cemetery-sections.py` |
| `BikeRoutes` | `Bike_Routes/WGS84/Bike_Routes` | WGS84 | NYC DOT bike routes `mzxg-pwib` (map view `9e2b-mctv`), 4,532 routes joining 24,451 current segments (data updated 2026-07-24), added 2026-12-08 |
| `ParkZones` | `Park_Zones/WGS84/Park_Zones` | WGS84 | NYC Parks zones `4j29-i5ry`, 933 zones and sitting areas of the larger parks (data updated 2026-12-02), added 2026-12-21 |

`scripts/refresh-shapes.py` refreshes the borough, Individual Landmark Sites, Historic Districts, Scenic Landmarks,
the 2020 NTAs (`NeighborhoodTabulationAreas`, with the field names of DCP's release:
`NTA2020`, `NTAName`, `CDTA2020`, ...), the four map layer shapes and the subway entrances
(`Subway`, from data.ny.gov) from their Open Data exports (`--check` compares without writing),
for the [map layers plan](../docs/archive/map-layers-plan-2026-11.md). Historic Districts and Scenic
Landmarks export in NY State Plane feet although their `.prj` says WGS 84, so the script
reprojects them; it keeps the features the city's file no longer has (owner decision,
2026-11-22), marked `kept` = `Yes`, so CoreDataStore's LP number lookups still find them.
Individual Landmark Sites keep the field names the mapping profile reads (`date_des_d`, `landmark_t`, `lpc_site_d`, `lpc_site_s`; the export calls them `date_desda`, `landmarkty`, `lpc_sitede`, `lpc_sitest`), number `objectid` in the export's order (the export has none) and write the 2026 sites' landmark type `Individual` as `Individual Landmark`, like the rest. Text is UTF-8 (each written file has a `.cpg`). The subway entrances' fields are renamed
from the export's 10-character cuts (`station_id`, `complex_id`, `gtfs_stop`, `stop_name`,
`line`, `division`, `borough`, `routes`, `type`, `entry`, `exit`, `latitude`, `longitude`)
and the rows sorted by station and position, as the export's order changes between downloads.
Each entrance's station and complex ids are checked against `Stations.csv` (by station id and
name, else by GTFS stop id): the 2024 export has 12 strays, such as five 61 St-Woodside
entrances in complexes 457-461, and the script prints each one it corrects.

It also writes `BikeRoutes`, NYC DOT's bike routes as lines, from the export's current routes
only: it leaves out the retired ones and the few segments without a line, and prints how many.
The export has a row per block-long street segment, and a route's segments repeat its details,
so the segments with the same details become one route, a line of several parts. Each route
has `street`, `fromstreet`, `tostreet`, its DOT `class` (I, II, III or L) and `kind` (the class
in words: Path or protected lane, Bike lane, Shared route, Link), `lanes` (the lane types on
its sides, each once: `Protected`, `Conventional / Shared`), `direction` (One-way or Two-way),
`installed` (the year), `greenway` (the greenway system, such as Manhattan Waterfront), `boro`
and `segments` (how many it joins); the rows are sorted by borough and street.

It also writes `ParkZones`, the zones NYC Parks inspects its larger parks (generally over 20
acres) in, and a few sitting areas, leaving out any retired zone. Each zone has `zone` (its
id, `M010-ZN34`), `name` (its description, the park first: `Central Park-Reservoir
(Northwest)`), `park`, `gispropnum` (the park's property number, `M010`; eight zones have
none), `location` (its bounds in words), `acres` (2 decimals), `borough` (B, M, Q, R or X)
and `district` (the Parks district, `M-13`); the rows are sorted by park and zone.

`scripts/fetch-cemetery-sections.py` writes `CemeterySections` from Green-Wood's ArcGIS
server (`Hosted/Grave_Lot_Sections`), sorted by section, with `section` (35, 197A, N, ARBOR),
`name` (Section 35) and `cemetery`. It is a credited snapshot (owner decision 2026-12-03, the
[cemetery sections plan](../docs/cemetery-sections-plan.md)); `--check` compares a fresh
download with the file.

The 2014 ZIP file isn't refreshed, so codes the Postal Service has since retired are
replaced in its `.dbf` by `scripts/fix-zip-codes.py` (the outline stays): 10048, the
World Trade Center's own code, is 10007. `python3 scripts/fix-zip-codes.py --check`
fails if one is left. `00083` (Central Park) is the city's code for the park, not a
postal one; clients that need a city use the borough's.

The `IndividualLandmarkHistoricDistricts` `.dbf` is committed as a zip; see
[its folder](LPC_Individual_Landmark_and_Historic_Building_Database/README.md).
`Projections/` holds the NAD83 State Plane (Long Island) projection the
conversions use.

## Flat files

Served by `/api/v1/FlatFileService/{id}`; `/api/v1/Subway/stations` also reads
`Stations.csv`.

| Id | Folder and file | Source |
| --- | --- | --- |
| `SubwayStationLocations` | `Subway_Station_Locations/Stations.csv` | MTA Subway Stations, data.ny.gov `39hk-dx4f` (updated 2026-11-19, downloaded 2026-11-20, rows sorted by Station ID) |
| `SubwayStationComplex` | `Subway_Complex/StationComplexes.csv` | MTA station complexes; source not recorded |

## OpenStreetMap data

`Subway_Station_Outlines/` is served by `/api/v1/Subway/outlines`. It is OpenStreetMap
data (© OpenStreetMap contributors) under the ODbL 1.0, a derived database published
under the ODbL too ([`LICENSE-ODbL`](Subway_Station_Outlines/LICENSE-ODbL)), and is
kept apart from the MTA's files above; the complex ids it carries point to `Stations.csv`.

| File | Contents |
| --- | --- |
| `outlines.geojson` | NYC Subway platform areas (underground, or `subway=yes`) and station buildings, each tied to an MTA complex; closed stations (`closedStation`) and the subway track within 30 m of them (`track`). Written by `scripts/refresh-outlines.py` (OSM data of 2026-11-29) |
| `outlines.overpassql` | The one Overpass query the script runs for the five boroughs |
| `LICENSE-ODbL` | The license note |

A platform or building takes the complex of its stop area's station (OSM `railway:ref` is
the MTA Station ID, `gtfs_stop_code` the GTFS stop id), else of its own `gtfs:stop_id`,
else of the nearest MTA station within 150 m; one with none is dropped. PATH, LIRR,
Metro-North, Amtrak, NJ Transit and bus platforms and buildings are skipped, and so are
closed station nodes that don't say they are the NYC Subway's (the demolished BMT
elevated stations).

## Not served

Nothing in the code reads these folders, but the publish job copies them to the
bucket with the rest. Whether to keep them as reference data or remove them is an
open owner decision in the [improvement plan](../docs/improvement-plan.md).

| Folder | Contents |
| --- | --- |
| `Borough_Boundaries/NAD83/` | The NAD83 borough release `BoroughBoundaries` read until 2026-11-22 |
| `Fire Companies/` | Fire company boundaries (`nyfc_20c.zip`, a zipped shapefile) |
| `Historical_Signs/` | NYC Parks historical sign text (JSON) |
| `Monuments/` | `Monuments.xlsx` |
| `NYC_Parks_Monuments/` | NYC Parks monuments (`NYC_Parks_Monuments.csv`) |
| `Parking Meters/` | Parking meter locations (`dot_MUNIMETER_20201130.csv` and the zipped export) |
| `Points Of Interest/` | Points of interest (`Point_Of_Interest.zip`, a zipped shapefile) |
| `Subway_Stations/` | Subway station points; goes with `Subway` in the refresh plan's phase 3 |
| `reference/` | `community_districts.json` |
