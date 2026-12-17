# Game concept

## Pitch

A top-down 2D tower-defense game about building an industrial network on one
large, procedurally generated map. Mine and process resources, transport
materials and manufacture ammunition to keep turrets supplied as enemy attacks
grow. The aim is to defend the hub for as long as possible; its destruction
ends the game.

The inspiration is the defensive pressure and industrial logistics of games
such as Mindustry, with a single persistent map rather than a series of maps.
The exact theme and visual identity are still open.

## Art direction

Units should look slightly cartoony and chunky, with Metal Slug as a broad
stylistic reference. Aim for expressive, readable silhouettes while creating
original designs and assets.

Material icons and building art are currently layered vector drawings, not pixel
art. They share one viewpoint (from above and slightly in front), lighting,
outline and palette, defined in
[ArtStyle.cs](../DesignTool/ArtStyle.cs). Buildings animate through a small set
of data-driven motions; conveyors and loaders are drawn by code from the
simulation (see [conveyors](conveyors.md)). The wider visual treatment is still
open.

## Core loop

1. Explore nearby terrain and locate useful resource deposits.
2. Mine raw materials and build production chains.
3. Transport materials to construction sites and defenses.
4. Build and supply defenses against enemy attacks.
5. Repair, expand and improve the network as threats increase.

## Initial system ideas

- **Mining:** Deposits have finite or otherwise constrained output, encouraging
  expansion without making the starting area immediately unviable.
- **Industry:** Machines turn raw materials into construction materials,
  ammunition and more advanced components.
- **Logistics:** Belts or other transport systems connect mines, factories,
  storage and towers. Long supply lines create interesting vulnerabilities.
- **Construction:** Buildings require resources held in building supply
  warehouses. Placing a building creates an outline that draws the required
  resources from those warehouses to construct it.
- **Defense:** Towers consume ammunition or other supplies; walls and terrain
  help shape defensive positions. Building a tower is only part of keeping it
  operational.
- **Hub:** The hub is the first building spawned on a new map. Monsters aim to
  reach it, and the game ends if it is destroyed.
- **Enemies:** Waves and, later, wandering monsters put pressure on the player's
  defenses. Enemy types, attack timing and progression need further design.
- **Exploration:** Valuable resources and potential defensive positions
  encourage expansion beyond the starting area.

## Storage and construction

Storage in any building is divided into slots. Each material type has its own
maximum stack quantity per slot.

There are two distinct kinds of storage building:

- **Storage container:** A many-slot container used as part of the factory
  process. Goods can be loaded into it and unloaded for use elsewhere.
- **Building supply warehouse:** A few-slot building that supplies construction.
  Each warehouse accepts one resource type, either selected by the player or
  determined by the first resource loaded into it.

Constructing a building requires its materials to be in building supply
warehouses. On placement, the building first appears as an outline with a
material requirement; those materials do not need to be available yet.
Ordinary storage containers are for factory storage, not a direct source for
construction or repair.

Building supply warehouses dispatch drones to deliver construction and repair
materials. For each required material type, the nearest warehouse with
available stock of that material is selected as the provider. If warehouses
are equally near, select the one with the most available stock of that
material; if still tied, select the one with the lowest ID. Each drone carries
one unit of one material and must make the full round trip to the destination
and back to its warehouse.

Distance is the straight-line distance in tile units ("as the crow flies").
Drones approximately follow that direct route, with a little non-linear motion
for visual style. Each warehouse initially has 10 drones. Their initial maximum
speed is 3 tiles per second, reached from rest in 0.5 seconds; these are
configurable game parameters. Deceleration matches acceleration, so stopping
from full speed also takes 0.5 seconds. The turn rate is limited to 180 degrees
per second: after delivery, a drone accelerates away in the same direction it
was travelling and turns around to return to its warehouse, rather than
reversing instantly.

The [drone delivery prototype](../prototypes/drone-delivery.html) demonstrates
construction deliveries and cancellation. Its site costs, stock limits and
return curves are placeholders, not final game parameters.

The warehouse keeps the carried material's storage slot reserved until
delivery is complete. If delivery cannot be completed, the drone returns the
material to its originating warehouse instead. The reservation preserves
space for that return.

The details of factory loading and unloading, construction timing, and
warehouse ID format remain to be worked out. See
[parameterisation](parameterisation.md#health-and-repairs)
for repair costs and cancellation.

### Loaders and unloaders

Buildings never place items onto conveyors or take items from them. A building
that produces materials stores them internally up to its max stack quantity
(defined in the design tool). Every transfer between a building and a conveyor,
in either direction, goes through a loader.

A loader is a thin strip attached to the edge of a building, inside the
adjacent tile; a conveyor may share that tile, but only one loader fits per
tile and a building may have several. It reaches up to two tiles beyond that
tile (or acts on the conveyor in its own tile). Its far endpoint must be a
conveyor, and it bridges over any nearer conveyors rather than connecting to
them. Each loader works in one direction, chosen by the player: conveyor to
building (loading) or building to conveyor (unloading), and can be filtered to
particular materials. A building with no input goods (for example a mine)
does not allow inbound loaders. Loaders are expected to cost power; that
mechanic is not yet defined. See [conveyors](conveyors.md#loaders) for the
prototype behaviour.

Loaders keep working while suitable resources are available, limited to 5
items per second. That rate can be improved through later upgrades.

### Conveyors

The initial conveyor throughput is 10 items per second. Later upgrades can
increase throughput. See [conveyors](conveyors.md) for the proven logic and
implementation notes.

## Initial building footprints

| Building | Size in tiles |
| --- | --- |
| Hub | 6 × 6 |
| Storage container | 3 × 3 |
| Building supply warehouse | 3 × 3 |
| Forge | 4 × 3 |
| Basic factory | 4 × 4 |
| Mine | 2 × 2 |
| Smelter | 2 × 2 |
| Conveyor | 1 × 1 |

## Initial resources and recipes

The initial raw resources are coal and iron ore.

| Building | Inputs | Output |
| --- | --- | --- |
| Smelter | 1 coal + 2 iron ore | 2 iron ingots |
| Forge | 1 iron ingot | 1 gear |
| Forge | 2 iron ingots | 1 iron bar |

The smelter's input storage holds up to 10 coal and 10 iron ore. Its output
storage holds up to 10 units awaiting unloading.

## Attack progression

- Start with a preparation phase to establish production and build basic
  defenses before wave 1 begins.
- Waves initially spawn from one location. Later waves spawn from multiple
  locations.
- There are no random wandering monsters between the first four waves. After
  wave 5, wandering monsters begin appearing randomly between waves.
- The wandering-monster spawn rate increases with each wave. Far into a run,
  this should build into a virtually continuous horde.
- Wandering monsters can come from any direction, so the player cannot rely
  solely on defenses facing the wave spawn locations.
- Exact preparation time, wave intervals, spawn locations and the point at
  which waves gain multiple spawn locations remain open, as does the rate at
  which wandering spawns increase.

## Monster behavior

Monsters generally try to reach the hub, but do not ignore everything else.
They can be distracted by things firing at them or by objects in their path,
potentially turning their attention to those threats or obstacles instead.
Exactly how they choose targets, respond to obstacles and return to pursuing
the hub remains to be designed.

## World

- One continuous map per game, potentially around **4,000 × 4,000 tiles** or
  larger. This is a target to explore, not a committed size.
- Terrain and resources are generated from a seed, with fairness and
  traversability constraints. See [world generation](world-generation.md).
- The size should create room for expansion without requiring the whole world
  to be simulated or visible at full detail all the time. Performance needs
  prototyping before committing to a map size.

## Technology direction

- **Language:** C#.
- **Rendering/framework:** MonoGame for a code-driven 2D game.
- **Game data:** See [parameterisation](parameterisation.md) for the proposed
  separation of shared definitions, instance state and behaviour.
- Prototype visible-tile rendering, zooming and large numbers of entities before
  committing to performance targets. The world simulation and pathfinding
  also need separate performance testing; a rendering framework alone will not
  solve their scaling.

### Performance principles

- Treat allocation and performance as major considerations throughout the
  codebase. Prefer pooled resources over repeated allocations, particularly in
  frequently executed paths, and define clear ownership and reset rules.
- Design batch processing to use SIMD where practical, including both vector
  APIs and raw hardware intrinsics where appropriate. Guard hardware-specific
  instructions and provide a correct fallback for unsupported hardware.
- Measure allocations and performance with representative workloads, including
  large maps and late-game hordes. Use profiling and benchmarks to guide
  pooling and SIMD choices and check that optimizations preserve behavior.

## Questions to explore

- How is survival performance measured?
- How readily should monsters switch targets or attack blocking objects?
- Can enemies destroy terrain or player-built walls? Can the player completely
  block a route?
- How much direct control does the player have over construction and combat?
- What should make the world and its industrial progression distinctive?
