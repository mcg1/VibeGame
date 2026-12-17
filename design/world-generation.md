# World generation ideas

## Goals

- Generate a large, varied, single map from a reproducible seed.
- Give every game enough of the essential resources to begin and progress.
- Create interesting choices about expansion, logistics and defense without
  generating unwinnable terrain.
- Ensure enemies have viable routes to the hub in the initial generated world.

## Initial terrain types

| Terrain | Ground units | Building |
| --- | --- | --- |
| Solid ground | Passable | Buildable |
| Sand | Passable | Not buildable |
| Mountains / rocks | Impassable | Not buildable |
| Water | Impassable | Only specific buildings, such as a water pump |

Flying units can pass over all terrain types. These rules describe terrain;
how units interact with buildings and other obstacles remains to be designed.

## Landscape layout

- Zone types define allowed terrains, a minimum number of irregular connected
  regions, a minimum combined map share and a minimum distance from the hub.
  The design tool can author and preview these rules; zones cover the map.
- At an edge between different zone types, terrain must be marked flat or
  allowed by both adjacent zone types. Each side is checked separately.
- Divide the base terrain into sand and solid-ground zones across the map.
- Generate areas of water, including areas at least 4 × 4 tiles in size, with
  a minimum width of 1 tile.
- Generate hills at least 8 × 8 tiles in size, with a minimum width of 2 tiles.
- The exact shapes of these features and how hills relate to mountain or rock
  terrain remain to be defined.

## Zone layout

The design tool previews the following zone layout:

1. Use the first zone type as the background. For each later zone, generate a
   seeded, smoothed noise field, mask out tiles inside that zone's minimum hub
   distance and tiles occupied by existing non-background zones, and threshold
   the field to form irregular blobs. Percentages are measured against the
   entire map, not just the eligible area. The saved zone-smoothness setting
   controls noise scale: lower values tend to produce more, smaller blobs and
   higher values fewer, larger blobs. Zone minimums remain mandatory.
2. Smooth blob edges with dilation and erosion, remove small fragments, and
   identify the remaining edge-connected blobs. Reapply exclusion masks after
   smoothing. Check minimum combined area, minimum blob count, hub distance,
   and terrain eligibility after all changes.
3. If a later zone cannot meet its minimums, search possible removals of whole
   previously placed blobs, starting with smaller removals, and retry its
   placement. Accept a change only when every affected zone, including the
   background, still meets its rules. Backtracking may retry earlier layouts.
4. Use a fixed search-work budget for each attempt, then retry with
   `hash(original seed) + attempt number`. The same seed, settings and generator
   version must follow the same search and yield the same result. Continue
   searching until successful or cancelled; report provably impossible
   configurations where they can be detected. After five seconds, show that the
   search is still running and offer cancellation without changing the
   deterministic search.
5. Generate terrain within the resulting zones and preserve the flat-or-shared
   boundary rule and other terrain placement restrictions. Never display a map
   that violates the final zone or terrain constraints.

Zone types do not overlap in the final map. A selective overlap filter is not
part of this design; whole-blob removal is the intended way to reclaim space.

## Proposed generation approach

1. Generate broad terrain regions and features, then identify walkable and
   impassable tiles for the relevant enemy movement types.
2. Choose a starting area for the hub with enough buildable space and a nearby
   initial enemy route.
3. Place essential starting resources within practical reach of the start;
   distribute larger and more advanced deposits farther out.
4. Select or identify viable wave and wandering-monster spawn areas, then check
   that the required routes to the hub exist on the generated
   terrain. Wandering monsters must be able to approach from any direction.
5. Validate resource quantity, accessibility and route constraints. Repair
   failures where practical, or retry generation with a bounded number of
   attempts. If no valid map can be produced, report the failure rather than
   silently starting an invalid game.

This is a possible ordering, not a prescribed algorithm. Exact distances,
quantities and terrain rules need playtesting.

## Resource fairness

- Define which resources are essential at each progression stage and reserve a
  minimum usable supply for them. The minimum should cover the relevant
  progression requirements with a playtested safety margin.
- Guarantee accessible early-game deposits near the starting area, including
  enough space to mine and move their output. Avoid placing essentials behind
  terrain or prerequisites the player cannot yet overcome.
- Check that later essential resources are reachable with the tools available
  by the time they are needed. Optional resources can be rarer or riskier.
- Randomize deposit positions, sizes and surrounding terrain within these
  limits; the guarantees should not make every seed feel identical.

## Enemy traversability

- For each applicable enemy movement type, check connectivity from every
  designated wave spawn or entry area to the hub using that type's
  terrain rules. Support later waves spawning from multiple locations.
- Provide viable wandering-monster spawn areas with routes to the hub from all
  directions. If spawn points are chosen dynamically, only
  choose points that satisfy the applicable terrain and connectivity rules.
- Ensure routes are wide enough for the relevant enemies, not just connected
  by a one-tile gap if an enemy cannot fit through it.
- If a route fails validation, adjust terrain or placement and check again.
  Preserve variety instead of forcing every route into the same shape.
- These checks cover generated terrain. Player construction can change routes
  later; how enemies handle blocked paths, destructible structures and new
  spawn locations remains a gameplay decision.

## Scale and validation

- A 4,000 × 4,000 map contains **16 million tiles**. Consider chunked storage,
  rendering and simulation, but prototype and measure before choosing an
  implementation.
- Test many seeds, including edge cases, against the same generation rules.
  Report failed seeds and the specific failed constraint so they can be
  reproduced.
- Measure generation time and memory use alongside fairness and connectivity.
  A valid map still needs to be practical to create and play.

## Open questions

- Are resources finite, renewable, or a mixture?
- How are wave and wandering-monster spawn locations selected, and when do
  multiple wave spawn locations become active?
- Can the player modify terrain, and how should that affect pathing?
- Should distant parts of the map be generated up front or as they are
  explored? Any incremental approach still needs to preserve global guarantees.
- Which terrain types and biomes add meaningful decisions rather than just
  visual variation?

## Implemented in the preview

- Each zone takes water, rock, sand and ground amounts and patch sizes from the
  terrains it allows.
- Routes at least the chosen width (default 2 tiles) are checked from all four
  map edges to the hub. Blocked edges are opened by clearing passable terrain.
- Resources are deposits with their own terrains, site size, density, minimum
  hub distance and optional starting site.
- Map sizes up to 1024 × 1024 can be previewed. 4,000 × 4,000 is still open.
