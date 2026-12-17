# Conveyors

Conveyors carry every resource between buildings, so they need to be cheap to
simulate, predictable for the player and satisfying to watch. This note records
the logic proven in the browser prototype,
[prototypes/conveyors.html](../prototypes/conveyors.html), as the reference for
the C# implementation. The model follows Mindustry's `Conveyor` (item lists
per tile, no per-item entities) with changes described below.

## Principles

- **Items are data on a tile, not entities.** Each belt owns a few items, each
  with a position along the tile. There is no per-item update or allocation.
- **Throughput comes from spacing and speed.** Belt speed 4 tiles/s with a
  minimum item gap of 0.4 tiles gives exactly 10 items/s, matching the
  [concept](game-concept.md#conveyors). Upgrades change speed (and so rate).
- **Everything the player sees is drawn from the simulation state and code.**
  No belt sprites: beds, rails, chevrons and curves are vector paths, and the
  chevron scroll phase is `time * speed`, so animation and items always agree.
- **Buildings never touch belts; only loaders do.** A building never places
  items onto a belt and never takes items from one. Producers (a mine) fill an
  internal stock up to their max stack, then stop. Consumers (the hub, storage)
  only receive what a loader delivers. A belt that ends against a building
  simply backs up.
- **The simulation is deterministic and fixed-step** (60 Hz), independent of
  frame rate and of building update order.

## Constants

| Name | Value | Meaning |
| --- | --- | --- |
| `BELT_SPEED` | 4 tiles/s | Item travel speed |
| `ITEM_GAP` | 0.4 tiles | Minimum spacing between items |
| `BELT_CAP` | 4 | Item slots per belt tile (3 fit at the minimum gap) |
| `SIDE_MIN` / `SIDE_MAX` | 0.5 / 1.0 | Span of a tile in which a side feeder may insert |
| Fixed step | 1/60 s | Simulation tick |

## Directions and handoff

Directions are 0 east, 1 south, 2 west, 3 north (clockwise on a y-down grid).
Conveyor pieces (belt, junction, router) share one small interface:

- `accept(dir, kind)`: can this piece take an item travelling in `dir` right
  now?
- `handle(dir, kind, lateral, carry)`: take the item.
- `canTake(dir)`: structural version of `accept` that ignores momentary
  spacing (used by routers to choose an exit).
- `update(dt)`, and for belts a separate `move(dt)`.

Every other building refuses `accept`, so a belt facing a building just stops.
Buildings expose a separate loader interface instead: `hasInput` and
`hasOutput` (which kinds of loader may attach), `canStore`/`store` and
`peek(filter)`/`take`. A mine has only `hasOutput`; the hub only `hasInput`;
storage both.

## Belt tile

A belt holds up to `BELT_CAP` items in arrays sorted by position: `ys` (0 at
the back edge, 1 at the front edge), `xs` (lateral offset, −1…1 meaning
±half a tile) and `ks` (item kind). Index 0 is the rearmost item.

Per tick, items advance by `BELT_SPEED * dt`, limited so that no item gets
closer than `ITEM_GAP` to the one ahead. `xs` decays to 0, so items entering
from the side slide to the centre line.

### Two-phase tick

1. **`move`**: every belt advances its items.
2. **`update`**: every building hands over items (belt front items, junction
   and router outputs, mine output).

Splitting the tick guarantees an item never moves twice in one tick,
whatever the update order. When an item reaches the end of a tile, the
distance it overshot (`carry`) is applied to its position on the next belt, so
transit time is exact (a 20-tile line takes 4.88 s against 4.875 s ideal).
Without this, items ran about 7% faster than the animation.

### Alignment between belts

The front item of a belt must stop short of the next belt's rearmost item so
the spacing carries across tiles: `nextMax = 1 - max(GAP - (next.minItem +
moved), 0)`. `minItem` is the position of the rearmost item (1 when empty).
Items never move backwards; if `nextMax` drops they simply hold position.

### Accepting items

Relative direction `d = (dir - rot) mod 4`:

- `d == 2` (from the front): rejected.
- `d == 0` (from behind) or the belt is a curve: accepted when
  `minItem >= ITEM_GAP`; the item is placed at the back edge, offset by
  `carry`.
- `d` is 1 or 3 (side feed into a straight belt): see merging.

## Curves

A belt becomes a curve when nothing feeds it from behind and exactly one
neighbour feeds it from a side. Neighbours that feed: a belt facing this tile,
or any building that outputs items (mine, router, junction). A curve is a
quarter circle of radius 0.5 tiles about the tile corner; item position along
it uses the same 0…1 parameter, so speed and spacing logic is shared with
straight belts. Rendering uses one canonical curve and mirrors it for the other
side. Shape is recomputed for all belts whenever the layout changes.

## Merging

Side feeders (and a belt with two side feeders and nothing behind it) merge
into a straight belt. A naive merge point at the exact middle of the tile needs
a hole of 0.8 tiles there, and a chain of merges fragments the free space so
the third or fourth merge starves (measured: 6 items/s from four 3/s belts).

Instead, a side item takes the **earliest slot from the middle onwards** that
keeps `ITEM_GAP` from both neighbours (`sideSlot`). This packs the stream
tightly behind existing items and leaves the free space contiguous for later
merges. Slots are only searched forward of the middle so inserted items never
crowd items still arriving from behind. The item is inserted with a visual-only
offset (`oys`) so it appears to enter at the middle and slides to its real
position in about 0.12 s.

Result: merging four belts reaches the full 10 items/s whenever supply allows.
The main (straight-through) stream has priority; a side feeder only gets in
when a slot exists, as in Mindustry.

## Junction

Four independent queues, one per travel direction, each of capacity 4.
An item entering from one side leaves from the opposite side after crossing
time `1 / BELT_SPEED`, so the visible motion matches belt speed. Queued items
keep `GAP / BELT_SPEED` between them. A junction only accepts if a building
exists on the far side. Full-rate throughput: 10 items/s per direction.

## Router

Holds up to 4 items in flight. Each item travels from its entry edge to the
centre, chooses an exit, then travels to that edge and is handed on.

- **Exit choice:** round-robin starting after the last exit used, never back
  towards where the item came from. Prefer an output that accepts right now;
  otherwise pick any output that structurally can take it (`canTake`).
- **Blocked exits:** if an item waits 0.25 s at an exit, that exit is marked
  jammed for 3 s and the item is rerouted if another is free. A jammed side
  (for example a dead-end belt) costs roughly 20% throughput on the good
  output while it is periodically retested.
- Full-rate throughput with a single exit: 10 items/s.

## Loaders

A loader is the only way goods cross between a building and a belt. The
prototype uses a single loader type with a direction setting (the concept's
separate "loader" and "unloader" become two modes of one building).

### Geometry

- The **strip** is a thin plate (`STRIP` = 0.28 tile thick) along the host's
  edge, inside the adjacent tile. It does not occupy the tile: a conveyor can
  share it, but only one loader fits per tile. It faces away from the host
  (`dir`), perpendicular to the edge it touches. Several loaders may attach to
  one building (a future power cost will limit this).
- The **arm** runs in a straight line from the strip along `dir` and ends on a
  belt `k` tiles beyond the strip's tile, `k` = 0..`LOADER_REACH` (2). `k` = 0 is
  the belt in the strip's own tile. Tiles between are not occupied, so belts or
  anything else can pass underneath: the arm bridges over them.
- The end tile must contain a belt of any orientation. The loader is removed if
  its host is removed; if the belt is removed it idles.
- **Capability rule:** a loading loader needs a host with `hasInput`; an
  unloading loader needs `hasOutput`. A mine refuses inbound loaders, the hub
  refuses outbound ones.

### Placement

Two clicks: the start tile (empty or holding only a conveyor, with no loader,
touching a host that suits the current direction setting; this fixes the host
and `dir`), then the end tile (a belt on the same line, up to 2 tiles further
out, or the start tile itself). Clicking anything else restarts the start; Esc
or right-click cancels. Direction (`LOAD`: belt → building, `UNLOAD`: building
→ belt) and filter (any, iron, coal) are set before placing and can be
re-applied to an existing loader by clicking it with the loader tool. Erase
removes the loader and the tile's building.

### Behaviour and rate limit

One item rides the arm at a time, taking `LOADER_TIME` = 0.2 s from pick-up to
drop-off, so the rate is exactly 1 / 0.2 = **5 items/s**. Leftover time after a
drop is carried into the next pick-up so the rate does not drift with the tick
length. The rate is an animation fact, not a separate counter: upgrades shorten
`LOADER_TIME`.

- **Pick-up** only happens if the destination can take the item right now
  (storage has room, or the belt has a free slot), so a loader never holds an
  item it cannot place. The drop-off is rechecked and the item waits at the end
  of the arm if the destination has since filled.
- **Belt → building** takes the frontmost matching item from the end belt
  (`peekItem`, `takeAt`). The item is animated from its position on the belt.
- **Building → belt** takes from the host (`peek(filter)`, `take(kind)`) and
  drops onto the belt with the side-feeder slot rule from merging
  (`canInsert`, `insert`), so a loader feeds a busy belt without breaking
  spacing, and only into the half-tile ahead of the middle.
- Storing buildings implement the loader interface described above.

### Rendering

The strip is a thin rounded plate on the host's edge with a small flow arrow
(away from the host when unloading, towards it when loading) and a filter dot
(hollow = any). The arm is a pair of rails (omitted when `k` = 0) with a dashed
centre line that runs from source to destination while an item is riding, and a
clamp bracket on the end belt. The carried item is drawn along the arm in a
pass above belts and their items.

### Verified

| Scenario | Result |
| --- | --- |
| Mine and hub beside a belt, no loaders | Nothing moves: mine stock fills to 20, hub receives 0 |
| Mine → unloader → belt → loader → hub | 5.0 items/s |
| Loader on a saturated 10/s belt | Takes 5.0/s; hub still receives 5.0/s |
| Coal filter on a mixed belt | Only coal enters storage |
| End tile 3 away, or no belt at the end | Placement rejected |
| Loading loader on a mine, unloading loader on the hub, second loader on a tile | Rejected |
| Two loaders on one mine | Allowed |
| Host erased | Loader removed |
| Full storage | Loader idles; belt keeps flowing |

## Mines and hub

A mine accumulates output into an internal stock at `mineRate` items/s, up to
`MINE_CAP` (20, a placeholder for the max stack the design tool will define),
then stops. Items leave only through an unloading loader. The hub only accepts
through loading loaders and keeps counts and a five-bucket rolling intake
rate. Because one loader moves 5 items/s, a busy belt needs several loaders (the
demo splits its busiest line at a router to feed two hub loaders).

## Rendering

Belts are drawn in a local frame (+x along travel) after translating and
rotating to the tile.

- Straight: bed rectangle, two rails, highlight lines.
- Curve: arcs of radius 0.04, 0.5 (bed) and 0.96 about the corner; mirrored
  for a right-hand entry.
- Chevrons: a three-point polyline repeated every 0.5 tiles, offset by
  `(time * BELT_SPEED) mod 0.5`. The same `(u, v)` mapping (along, across)
  places chevrons and items on straight and curved tiles.
- Items are drawn from small pre-rendered sprites in a separate pass above all
  belts.

## Verification

The simulation has no DOM dependency, so the prototype was tested headless in
the browser console. Checks that should become unit tests in the C# version:

| Scenario | Expected |
| --- | --- |
| Saturated straight belt, with corners, junction or router | 10.0 items/s at the hub |
| Item transit across a 20-tile belt | 4.875 s |
| Minimum gap over all belts, whole runs | ≥ 0.4 tiles; items stay sorted |
| Three side mines merging onto a main belt, per-mine rate 2.5–12/s | 10.0 items/s |
| Supply below capacity (for example 3 sources at 3/s) | Output equals supply |
| Router with one jammed exit | Good exit continues, about 8 items/s or better |

## Performance notes for the C# port

- Per belt: fixed `BELT_CAP` struct-of-arrays (or a small inline buffer); no
  allocation after placement.
- Only belts with items need `move`; empty belts can sleep until something
  hands them an item.
- `relink` (neighbour and curve detection) should run only for tiles changed by
  a placement and their four neighbours, not for the whole map as in the
  prototype.
- Belt-to-belt handoff reads and writes neighbouring belts, so any parallel
  update must keep the two phases separate and make `move` per-belt independent
  (it only reads `next.minItem` from the previous tick).

## Open questions

- Upgraded belts: scale `BELT_SPEED` only, or also change `ITEM_GAP`?
- Bridges, overflow/underflow gates and sorters.
- Whether side feeders should ever take priority over the main stream (for
  example a dedicated merger block).
- How belts and loaders interact with the hub's and warehouses' slot-based
  storage (the prototype's storage is a single shared pool).
- Should a loader be able to end on junctions or routers as well as belts?
- Loader power cost, and what limits the number of loaders per building.
