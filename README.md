# Microservice API

[![.NET 11](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/11.0) [![Build/Test/Deploy](https://github.com/stuartshay/MicroService/actions/workflows/actions.yml/badge.svg)](https://github.com/stuartshay/MicroService/actions/workflows/actions.yml) [![This image on DockerHub](https://img.shields.io/docker/pulls/stuartshay/microservice-api.svg)](https://hub.docker.com/r/stuartshay/microservice-api/) [![codecov](https://codecov.io/gh/stuartshay/MicroService/branch/master/graph/badge.svg?token=bMKXJXK0Q3)](https://codecov.io/gh/stuartshay/MicroService) [![Renovate](https://img.shields.io/badge/renovate-enabled-brightgreen.svg)](https://developer.mend.io/github/stuartshay/MicroService)

## NYC Open Data GeoSpatial & Data Enrichment API

A production geospatial API for New York City open data. It answers "which
landmark, historic district, precinct or neighborhood is this?" by attribute or
by coordinate, from 16 standardized NYC shapefile datasets, and returns JSON or
GeoJSON in either NAD83 (New York State Plane) or WGS84.
[CoreDataStore](https://coredatastore.com) uses it in production for landmark
boundaries and map outlines.

[API endpoint and Swagger UI](https://microservice-api-w6zlqlyoma-uk.a.run.app/) ·
[OpenAPI document](https://microservice-api-w6zlqlyoma-uk.a.run.app/openapi/v1.json)

## Overview

NYC Open Data is a rich source, but its datasets are hard to combine: field
names and codes differ between datasets and change between versions, and some
are published in NAD83 while others use WGS84. This API:

1. **Standardizes the data dictionary**: every dataset is mapped to a typed,
   documented model with consistent names (for example `lpNumber`, `boroName`,
   `boroCode`).
2. **Centralizes the ESRI shapefiles**: one versioned set of files, served
   through one API.
3. **Removes ETL steps**: consumers query the shapefiles through the API instead
   of loading them into their own databases.

### What it serves

| Endpoint | Purpose |
| --- | --- |
| `GET /api/v1/FeatureService` | The available datasets, with descriptions and map styles |
| `GET /api/v1/FeatureService/{id}` | Dataset metadata: record count, bounds, fields and types |
| `GET /api/v1/FeatureService/featureList` | Every feature in a dataset |
| `GET /api/v1/FeatureService/geospatiallookup` | The feature that contains a point (NAD83 or WGS84) |
| `POST /api/v1/FeatureService/attributelookup` | Features matching attribute values, as JSON |
| `POST /api/v1/FeatureService/attributelookupgeojson` | The same lookup as GeoJSON, for maps |
| `GET /api/v1/FlatFileService` | The available flat files (CSV) |
| `GET /api/v1/FlatFileService/{id}` | Every subway station location or station complex |
| `GET /api/v1/TransformationService/ConvertNad83ToWgs84` and `ConvertWgs84ToNad83` | Coordinate conversion |
| `GET /api/v1/Subway/services` | Every subway service (route) with its MTA color and text color |
| `GET /api/v1/Subway/lines` | Subway service lines as GeoJSON for a map: `services=1,2,3` (default all; `S` is every shuttle), `borough=MN` (clip to MN, BX, BK, QN or SI), `simplify=5` (metres, 0-50); `stations=lat,lon;lat,lon` (up to 300) trims each line to the stretch between those stations, with `radius=150` (metres, 10-500) and `stub=400` (metres, 0-2000) |
| `GET /api/v1/Subway/stations` | The stations within `radius` metres (10-500, default 100) of each `near=lat,lon;lat,lon` point (up to 300), with their routes, and the union of those routes |
| `GET /api/v1/Subway/entrances` | The MTA's subway entrances and exits as GeoJSON points, for `complexes=611,612` (MTA complex ids, up to 300) or within `radius` metres (1-1000, default 150) of `near=lat,lon`, nearest first; properties `type`, `entry`, `exit`, `elevator`, `stationId`, `complexId`, `stopName`, `routes` |
| `GET /api/v1/Subway/outlines` | Station outlines from OpenStreetMap (© OpenStreetMap contributors, ODbL) as GeoJSON: the platform areas and station buildings of `complexes=611,612`, or every outline within `radius` metres (1-1000, default 150) of `near=lat,lon`, nearest first, including closed stations (`closedStation`) and their `track`; properties `kind`, `name`, `level`, `complexId`, `osmId`, `wikidata` (closed only), `source`, `attribution` |
| `GET /api/v1/Streets/lines` | Street centre lines as GeoJSON from the city's Street Centerline (NYC Open Data): `names=5 AVE,MADISON AVE` (1-10), `borough=MN` (required); `places=lat,lon;lat,lon` keeps only the stretch along them |
| `GET /api/v1/Streets/search` | Street names containing `q`, as the Street Centerline spells them, with their borough |
| `POST /api/v1/Streets/fronts` | The sides of a building that face a street. The body is its shape, such as a MapPLUTO tax lot, as a GeoJSON Polygon or MultiPolygon up to 1000 m across. Each front has its street, its line, its length and the point across the street to see it from; each corner where two meet has the point diagonally across. It only reads |

Datasets include Historic Districts, Individual Landmark Sites, the LPC
Individual Landmark and Historic District Building Database, Scenic Landmarks,
the National Register of Historic Places, Borough Boundaries, Community
Districts, Neighborhoods, Neighborhood Tabulation Areas, NYPD Precincts and
Sectors, DSNY Districts, NYCHA Developments, Parks, Subway Entrances, Subway
Service Lines and ZIP Codes.

### Who depends on it

The [CoreDataStore](https://github.com/stuartshay/CoreDataStore) API calls
`attributelookup` to enrich landmark reports with district and site details,
and the CoreDataStore UI calls `attributelookupgeojson` from the browser to
draw landmark and historic district outlines on its map. Those two endpoints are
a fixed contract: every deploy checks them, and changes to them are coordinated
with CoreDataStore.

The NavigatorMaps UI (maps.navigatorglass.com) calls `/api/v1/Subway` to draw the
subway lines that serve a map's stations.

With `stations`, a station is on a service when it lies within `radius` metres of
the service's line (after the borough clip). Each connected part of the line
keeps the line from its first to its last station, carrying on across a junction
to a part with stations of its own (ends within 10 m join, since the source's
pieces can miss each other by a few metres). A part with one station keeps a stub
of `stub` metres each side of it (`stub=0` drops it). A service with no station
on it is left out, and each feature gains `stations`, how many of the stations
are on it. The stations' order doesn't matter: the same set is one cached entry.

## Architecture

```text
GitHub Actions ──(workload identity)──▶ Artifact Registry ──▶ Cloud Run: microservice-api
                                                              │  runs as microservice-api-runtime
CoreDataStore API ──▶ attributelookup ────────────────────────┤
CoreDataStore UI  ──▶ attributelookupgeojson (CORS) ──────────┤
                                                              ▼
                                          Cloud Storage bucket files-shapes
                                          mounted read-only at /mnt/data/shapes
                                          └─ features cached in memory, refreshed on a schedule
```

### Why this design

- **Files, not a database.** The datasets are small, read-only and change only
  when NYC publishes a new version. Serving the published shapefiles directly
  keeps them identical to the source, with nothing to load, migrate or keep in
  sync. The service has no database dependency.
- **Mounted from Cloud Storage, published from git.** The image holds only the
  application, so it stays small and a data update doesn't need a new build.
  `files/` in git is the source of truth: merging a change to it publishes the
  files to the bucket before the deploy (`scripts/publish-shapes.py`).
- **In-memory cache.** Each dataset is read once and kept in memory, so lookups
  don't touch storage. A scheduled job (Cronos) and file watchers refresh the
  cache when the files change.
- **One registry for datasets.** `ShapeRegistry` maps each dataset key to its
  files and its service, and tests check that every dataset is registered once
  and opens the file it names.

### Production

- **Hosting:** Cloud Run (`microservice-api`, us-east4). It scales to zero when
  idle (no minimum instances) and up to 10 instances, and Cloud Run terminates TLS.
  HTTP startup and liveness probes call `/health`; a cold start is ready in about
  4 seconds.
- **Shapefiles:** the `files-shapes` bucket, mounted read-only at
  `/mnt/data/shapes` (Cloud Storage FUSE, second-generation environment). The
  deploy sets the volume and mount on every revision.
- **Deployment:** GitHub Actions signs in with workload identity federation; no
  service account keys. The deploy account can only deploy this service and
  push its images.
- **Runtime identity:** a dedicated account, `microservice-api-runtime`, that
  can only read the `files-shapes` bucket and write logs and metrics.
- **CORS:** only the CoreDataStore origins (and local UI development ports) may
  call the API from a browser.
- **Operational endpoints:** `/health` returns the overall health, and `/status`
  returns only `{ "status": "Healthy" }` (HTTP 503 when unhealthy). Detailed
  health entries and Prometheus `/metrics` are available only outside Cloud Run;
  production diagnostics use Cloud Logging and Cloud Monitoring.

## Quality and security

- **Tests:** about 460 xUnit v3 tests on Microsoft.Testing.Platform, including
  contract tests for the CoreDataStore endpoints and a saved snapshot of every
  dataset that each test run compares against. Coverage is about 97% (Codecov).
- **Static analysis:** .NET analyzers in the build (`make analyze`), CodeQL on
  every push, pull request and weekly schedule, CodeFactor, and SonarQube
  (`make sonar`).
- **Pre-commit:** gitleaks secret scanning, actionlint, shellcheck, hadolint
  and Checkov (Dockerfile, workflows; skipped checks and reasons in
  `.checkov.yaml`), codespell, cspell and markdownlint.
- **Dependencies:** Renovate, with central package management
  (`Directory.Packages.props`). Major .NET image updates wait for approval on
  the Dependency Dashboard.
- **CI hardening:** every GitHub Action is pinned to a commit SHA, and workflows
  run with read-only permissions unless a job needs more.
- **Deploy checks:** after each deploy the workflow routes all traffic to the new
  revision, confirms it, checks `/health`, and runs `scripts/shape-smoke-check.sh`:
  one known lookup for each shape a client uses and one known record from each
  flat file.

## Technology stack

- [.NET 11 / ASP.NET Core](https://learn.microsoft.com/aspnet/core/) - Web API (SDK pinned in `global.json`)
- [NetTopologySuite](https://github.com/NetTopologySuite/NetTopologySuite) and [NetTopologySuite.IO.Esri](https://github.com/NetTopologySuite/NetTopologySuite.IO.Esri) - Geometry, shapefile and GeoJSON support
- [ProjNet](https://github.com/NetTopologySuite/ProjNet4GeoAPI) - NAD83 (New York State Plane) and WGS84 conversions
- [Microsoft.AspNetCore.OpenApi](https://learn.microsoft.com/aspnet/core/fundamentals/openapi/overview), [Swagger UI](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) and [Asp.Versioning](https://github.com/dotnet/aspnet-api-versioning) - OpenAPI documentation (`/openapi/v1.json`, UI at `/swagger`) and API versioning
- [HealthChecks](https://github.com/Xabaril/AspNetCore.Diagnostics.HealthChecks) - `/health` and `/status`
- [Serilog](https://serilog.net/) and [prometheus-net](https://github.com/prometheus-net/prometheus-net) - Console logging (to Cloud Logging in Cloud Run) and local metrics
- [Cronos](https://github.com/HangfireIO/Cronos) - Scheduled refresh of the in-memory shapefile cache
- [xUnit.net v3](https://xunit.net/) on [Microsoft.Testing.Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro), with [Moq](https://github.com/devlooped/moq) - Tests and code coverage
- [Docker](https://www.docker.com/) - Container image, published to Docker Hub and Google Artifact Registry
- [Google Cloud Run](https://cloud.google.com/run) - Hosting, with the shapefiles mounted from Cloud Storage
- [GitHub Actions](https://github.com/features/actions) - CI, CodeQL and deployment
- [Renovate](https://docs.renovatebot.com/), [Codecov](https://about.codecov.io/) and [SonarQube](https://www.sonarsource.com/products/sonarqube/) - Dependency updates, coverage and code quality

## Datasets

The datasets cover NYC monuments, landmarks, points of interest and the
boundaries around them. They are small, so they are versioned with the source
code: a data update goes through the same review, tests and regression
baselines as a code change.

- [Shape files and flat files](files/README.md) - what each folder in `files/`
  holds, its NYC Open Data source, and which endpoint serves it

In production the same files are read from the `files-shapes` Cloud Storage
bucket, which Cloud Run mounts at `/mnt/data/shapes`. Locally and in Docker they
are read from `files/` (see [Local development](#local-development)).

To change a shapefile, change it in `files/` and open a pull request. CI tests
the new files; merging runs the deploy workflow's `publish-shapes` job, which
makes the bucket match `files/`. Every object it replaces or deletes is copied
first to `_previous/<date>-<commit>/` in the bucket (kept 90 days), and it stops
before deleting a file a configured shape reads, or more than 20 objects that
were not deleted in git, unless the workflow is run by hand with
`allow_deletions`. A `.dbf` over GitHub's 100 MB limit is committed as
`<name>.dbf.zip`, holding only `<name>.dbf`; `python3 scripts/publish-shapes.py unzip`
extracts it (`make test` and CI do this).

## Local development

On Debian, Ubuntu, or macOS, install the .NET SDK selected by `global.json` and
the required development tools with:

```bash
./scripts/setup.sh
```

Setup also installs and activates the project's pre-commit hooks. Open a new
terminal after setup, then run:

```bash
make build
make run
```

`make test` extracts the git-ignored building database `.dbf` from its committed
zip the first time it runs. Use `make check` to run every pre-commit check
manually. Use `make help` to list the available targets and configuration
options.

To run the published image instead, mount `files/` at `/files` (the image does
not contain the shapefiles; outside Cloud Run, `ShapeConfiguration:ShapeRootDirectory`
is `../../files`, which resolves to `/files` in the container). From the repository
root:

```bash
make test-data
docker run --rm -p 5000:5000 \
  -e ASPNETCORE_ENVIRONMENT=Docker -e ASPNETCORE_URLS=http://*:5000 \
  -v "$(pwd)/files:/files:ro" \
  stuartshay/microservice-api:latest
```

## Deployment

A push to `master` that changes `src/` (including the image's
`src/MicroService.WebApi/Dockerfile`), `test/`, `files/`, the build files
(`global.json`, `Directory.Build.props`, `Directory.Packages.props`,
`NuGet.config`) or the deploy workflow runs
[Build/Test/Deploy](.github/workflows/actions.yml). When `files/` changed, it first
publishes them to the bucket. It builds one amd64 image, pushes it to Docker Hub
(keeping the 5 newest tags) and Artifact Registry, deploys it to Cloud Run, routes
all traffic to the new revision, and runs the health and smoke checks. Merging to
`master` is a production deploy. Pull requests run [CI](.github/workflows/ci.yml)
(lint, build, analyzers and tests) and CodeQL, and Codex reviews each one.

## Project history

The service was modernized in 2026: workload identity deploys, a dedicated
runtime account, central package management, AutoMapper and the legacy
shapefile reader replaced, PostgreSQL and other unused infrastructure removed,
and the shape registry consolidated. In November 2026 it moved to .NET 11 and
Microsoft's OpenAPI generator, gained HTTP health probes and a deploy-managed
read-only bucket mount, and dropped the unused local Docker stack, Loki logging
and tracing. The archived
[improvement plan](docs/archive/improvement-plan-2026-11.md) and
[cleanup plan](docs/archive/cleanup-plan-2026-11.md) record each step, and
[shapefile-reader-migration.md](docs/archive/shapefile-reader-migration.md) documents how
the reader replacement was validated. Open work is in the
[improvement plan](docs/improvement-plan.md); see [docs](docs/README.md) for the rest.

## References

- [NYC OpenData](https://opendata.cityofnewyork.us/) - NYC Open Data
- [LPC Designation Reports](https://www.nyc.gov/site/lpc/designations/designation-reports.page) - NYC Landmarks Preservation Commission Designation Reports
- [Stuart Shay's Flickr](https://www.flickr.com/photos/stuartshay) - Stuart Shay's Flickr Collection of NYC Monuments, Landmarks, and Points of Interest
