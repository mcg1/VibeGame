# Design tool

Run on Windows with the .NET 10 SDK:

```powershell
dotnet run --project .\DesignTool\VibeGame.DesignTool.csproj
```

Run the design-data checks from the workspace root with:

```powershell
dotnet run --project .\DesignTool.Tests\DesignTool.Tests.csproj -- .\design\game-data
```

Use **Open folder** to edit `design\game-data`, or **Save to folder** to
create a separate set. Buildings in the Processes tab are chosen from a list,
and inputs/outputs are chosen with **Edit...** from the materials defined on
the Materials tab. Folders without `materials.json` get one derived from
their recipes when opened. New designs start with the current terrain (including
lava and red sand), the Basic and Lava zones, buildings and recipes. Select a row to remove it. On the Terrain tab, tiles are
not imported images: each terrain has a small animated sample drawn in code from
its generator, four colours and a detail level. Pick a preset (grass, dirt,
snow, lava, basalt and more) to add a new terrain, edit the hex colours, or use
**Randomize colours** to shift a terrain to a new hue. The **Terrain preview**
tab shows a generated sample map, plus example tiles and a transition sheet for
every terrain. Preview-only options (seed and map size: 144×90, 512×512 or
1024×1024) are not saved. Zone smoothness and enemy route width are saved with
the design: lower smoothness gives more, smaller zone patches and higher gives
fewer, larger ones. The **Generated map** view zooms with the mouse wheel or the
− / + buttons (**Fit** shows the whole map, **100%** shows actual pixels); drag
or use the scrollbars to pan. Large maps show a still overview when zoomed out
and full animated detail from about 40% zoom. Example tiles and transitions are
on the **Example tiles** view.

On the **Terrain** tab, **Amount %** and **Patch size** control how much of the
map each terrain takes and how large its lakes, ranges or patches are. Each zone
works from the terrains it allows, so raising Lava's amount changes only zones
that allow lava. Water-like and rock terrains take their amount of the map and
sand covers about its amount of the dry, open land; ground (Speckle) terrains
split whatever is left in proportion to their amounts. Water and rock together
are capped at 90%. **Only on** terrains are placed by their rule and ignore
Amount.

The **Materials** tab lists every item in the game. Tick **Raw resource** for
those mined from the map; they then appear on the **Raw resources** tab, where
you set the colour, the terrains they spawn on, the site size in tiles and how
many sites there are per 100×100 tiles. **Starting site** also places one 7-28
tiles from the hub. The preview lists the sites placed against the number
wanted. Renaming a material updates its raw resource and recipes.

The generator checks that enemies can walk (over **Ground passable** terrain,
at the chosen route width) from all four map edges to the hub. A blocked edge
gets the cheapest path cleared using passable ground or sand that the zone
allows. **Show enemy routes** tints reachable tiles yellow, cut-off walkable
tiles red and cleared tiles magenta. An edge that cannot be opened is reported
as BLOCKED; the map is still shown.
The generated map picks a hub site (the roomiest ground), swaps any terrain
that is too close for its **Min hub distance** for allowed terrain, and reports
the nearest distance achieved. The hub is drawn as a 6×6 tile marker.

On the Buildings and Monsters tabs you can also copy a styled image prompt,
paste it into Copilot and choose the resulting file. Image generation may
consume credits. Image imports store an absolute
file path and do not copy, crop or otherwise modify the original; keep the file
available. Image dimensions are configurable prompt targets, not a crop or
validation of the imported image. The default 256 pixels is a placeholder.

On the **Zones** tab, add zone types and select their allowed terrains. Each
type has a minimum number of separate edge-connected regions, a minimum
combined share of the map, and a minimum distance in tiles from the hub centre
to every zone tile. The first zone is the background; later zones use seeded,
smoothed noise to form irregular blobs outside their hub exclusion and
previously placed zones. The search can reclaim whole earlier blobs while
preserving zone minimums, and validates the final layout before generating
terrain. It reports actual zone shares, region counts and the search attempt.
Zone boundaries are hidden by default and can be shown as thin lines.
At edges between different zone types, each tile must be marked **Flat** on the
Terrain tab or its terrain must be allowed in the zone across that edge.
Terrain placement rules still
apply; the hub pad must use an allowed buildable ground terrain. Terrain
amounts are targets and may not exactly match the final mix.
Each attempt has a deterministic work budget; retries use the original seed's
hash plus the attempt number. Searches continue until a valid map is found or
cancelled. A long-running search displays a status message after five seconds;
provably incompatible requirements are reported rather than ignored.
With no zones, the previous preview generation is retained.

The eight JSON files are editable source data, not game-ready compiled data.
There is no game-data compiler yet. Changes are saved one file at a time; if a
save fails, the tool reports any files already replaced and you should save
again to complete the set. Unknown JSON fields are rejected on open rather
than silently discarded.

## Drawing with Claude Code

Icons and building art are drawn by Claude Code in one shared style
(`ArtStyle.Shared`, based on the art direction in `design/game-concept.md`).
Generating sends the name, notes and any change you typed to Anthropic, and
counts against your Claude plan's usage limits. It needs Claude Code's native
Windows install (`claude.exe`), signed in with your Claude account:

```powershell
irm https://claude.ai/install.ps1 | iex
```

```powershell
claude auth login
```

The tool ignores `ANTHROPIC_API_KEY`, so nothing is billed to an API key.

On the **Materials** tab, **Generate icon** draws the selected material, using
its map colour too if it is a raw resource. **Generate missing icons** does
every material without one.

On the **Buildings** tab, **Generate art** draws the selected building as layers
that can spin, slide, rise, pulse, fade, blink and change colour. The preview
plays it; untick **Show working** to see it idle. Type what to change in the box
and generate again: the current art is sent along, so it is revised rather than
redrawn. To redraw from scratch, for example after changing the shared style,
use **Remove art** first. Conveyors and loaders are drawn by game code, not this
art.

## JSON reference for agents

Each file is a JSON array of objects. Property names are case-sensitive; names
must be nonempty and unique within each file, ignoring case. Omitted properties
use the defaults below. Do not add properties without updating the editor and
this reference: unknown properties prevent the folder from opening.

- `terrain.json`: `Name` (string), `GroundPassable` and `Buildable` (boolean,
  default false), `IsFlat` (boolean controlling zone boundaries), `AllowedBuildings` (comma-separated names, default empty),
  and the tile generator fields: `Generator` (`Waves`, `Ripples`, `Speckle` or
  `Blocks`, default `Speckle`), `BaseColor`, `DarkColor`, `LightColor` and
  `AccentColor` (`#RRGGBB` strings), `Detail` (integer 0-100, default 50) and
  `MinHubDistance` (integer tiles 0-500, default 0), `Amount` (integer 0-100;
  default 24 for Waves, 22 Ripples, 12 Blocks, 100 Speckle) and `PatchSize`
  (integer tiles 8-100, default 22). Generated terrain of this
  type is never placed closer than `MinHubDistance` tiles to the hub (the edge of
  the zone may extend up to 30% further so it looks natural); 0 means no limit.
  When `IsFlat` is omitted, Ripples and Speckle default to flat, while Waves
  and Blocks default to non-flat; new presets use the same defaults. The value
  can be changed independently of the generator. Waves and Ripples animate (water and sand); Speckle suits grass, dirt and
  snow; Blocks suits rock. Terrains using the same generator share that role in
  seeded regions on the preview map. A terrain can be absent if its category
  has insufficient suitable space. Flying movement is
  not restricted by terrain.
  `OnlyOn` and `NotNextTo` are comma-separated names of existing terrains
  (default empty). `OnlyOn` places a terrain by replacing one of the named
  terrains, in dependency order; cycles are rejected. `NotNextTo` forbids
  edge-adjacent tiles in either direction. The preview reports generation
  failure if it cannot satisfy rules or place every terrain; it does not display
  an invalid map. On the Terrain tab, scroll right and use the checkable
  drop-downs to choose rule terrains.
  `AllowedBuildings` can name a building that has not been defined yet.
  Terrain no longer has `ImageWidth`, `ImageHeight` or `ImagePath`; files that
  still contain them must have those fields removed before they will open.
- `zones.json`: `Name` (unique string), `Terrains` (comma-separated names of
  existing terrain types), `MinHubDistance` (integer tiles 0-500, default 0),
  `MinPercent` (integer 0-100, default 0), and `MinCount` (integer 1-20,
  default 1). Percentages apply to the combined area of each type, and all
  minimum percentages together cannot exceed 100. A missing file loads as
  an empty list for existing designs. No zones means the unzoned generator.
- `world-generation.json`: an array containing exactly one settings object
  with `ZoneSmoothness` (integer 0-100, default 50) and `RouteWidth` (integer
  tiles 1-5, default 2). Older folders without this
  file use the default. It sets the patch size of the non-background zones on a
  ratio scale: at the default 22-tile feature size the noise scale runs from
  about 4 tiles (0) through 12 (50) to 68 (100). Zone constraints (area, hub
  distance, map size) can limit the final number and size of regions.
- `resources.json` (raw resources): `Material` (an existing material name, one resource per
  material), `Color` (`#RRGGBB`), `Terrains` (comma-separated names of existing
  terrains), `SiteSize` (tiles, 1-500, default 30), `Frequency` (sites per
  10,000 tiles, 0-50, default 3), `MinHubDistance` (tiles 0-500, default 0) and
  `StartingSite` (boolean, default false; adds a site near the hub that ignores
  `MinHubDistance`). A missing file loads as an empty list.
- `buildings.json`: `Name`, `Width` and `Height` (positive integer tile
  counts, default 1), `Notes` (string, default empty), and image fields.
  `Art` (optional) is layered vector art: `Width` and `Height` in units of 64
  per tile, and 1-12 `Layers` drawn first to last, at most 300 shapes in all.
  Each layer has `Name`, `Shapes` (`D` SVG path data, `Fill` and `Stroke` as
  `#RRGGBB` or `none`, `StrokeWidth` 0-64) and up to 4 `Motions`. A motion has
  `Type`, `When` (`always`, `working` or `idle`), `Period` (seconds, 0.05-60),
  `X`, `Y`, `Amount` and, for `colour`, `Colors`. Motions apply in list order,
  each restarting every period:
  - `spin`: turn about `X`,`Y`; `Amount` is degrees per period.
  - `slide`: move by `X`,`Y` and back, eased.
  - `rise`: drift by `X`,`Y` while fading out.
  - `pulse`: scale about `X`,`Y` by up to `1 + Amount` (-0.9 to 2) and back.
  - `fade`: opacity dips to `Amount` (0-1) and returns.
  - `blink`: visible for the first `Amount` (0-1) of the period.
  - `colour`: fills step evenly through `Colors` (1-8); strokes are unchanged.
- `materials.json`: `Name` (unique string), `Notes` (string, default empty)
  and `Icon` (string, default empty). Every material used in a process input or
  output must be listed. `Icon` is an SVG document with
  `viewBox="0 0 64 64"` holding 1-100 `path` elements (nonzero fill); `fill` and
  `stroke` are `#RRGGBB` or `none`, `stroke-width` is 0-64, and the whole text
  is at most 30,000 characters.
- `processes.json`: `Name`, `Building` (an existing building name), `Inputs`
  and `Outputs` (strings such as `Coal:1; Iron Ore:2`), and `Seconds` (positive
  number or null when undecided). Each input and output list must contain at
  least one material with a positive integer quantity; duplicate material names
  within a list are invalid.
- `monsters.json`: `Name`, `Movement` (`Ground` or `Flying`, default `Ground`),
  `Health` and `Speed` (positive numbers or null when undecided; speed is tiles
  per second), `Notes`, and image fields. No monster types are decided yet.

Image fields on buildings and monsters are `ImageWidth` and
`ImageHeight` (positive pixel counts, default 256), and `ImagePath` (string,
default empty). They are authoring references; paths are absolute and are not
portable. Strings other than `Name` default to empty unless stated otherwise.

These are early authoring formats. For example, construction costs, storage
slots and monster targeting are not yet modeled
as structured fields. Terrain tile generators primarily describe how tiles look;
zone and terrain placement rules describe the preview generator. Avoid treating notes or missing values as final game
rules.
