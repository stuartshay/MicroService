// Subway station outlines for the five boroughs, run by scripts/refresh-outlines.py.
// The script keeps the NYC Subway platform areas that are underground (or subway=yes), the
// station buildings and the closed stations with their track, and writes outlines.geojson.
[out:json][timeout:900];
// The City of New York (OSM relation 175905): the five boroughs
area(id:3600175905)->.nyc;
(
  way["railway"="platform"](area.nyc);
  relation["railway"="platform"](area.nyc);
  way["public_transport"="platform"](area.nyc);
  relation["public_transport"="platform"](area.nyc);
)->.platforms;
(
  way["building"="train_station"](area.nyc);
  relation["building"="train_station"](area.nyc);
)->.buildings;
(
  node["abandoned:railway"="station"](area.nyc);
  node["historic"="railway_station"](area.nyc);
)->.closed;
(
  way["railway"="subway"](around.closed:30);
  way["disused:railway"="subway"](around.closed:30);
  way["abandoned:railway"="subway"](around.closed:30);
)->.tracks;
(.platforms; .buildings;)->.areas;
// The stop areas and routes the areas belong to, and the stop areas' stations
rel(bw.areas)["public_transport"="stop_area"]->.stopAreas;
rel(bw.areas)["type"="route"]->.routes;
(
  node(r.stopAreas)["railway"="station"];
  node(r.stopAreas)["public_transport"="station"];
)->.stations;
.platforms out geom;
.buildings out geom;
.closed out body;
.tracks out geom;
.stopAreas out body;
.routes out body;
.stations out body;
