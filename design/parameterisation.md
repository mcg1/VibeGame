# Game parameterisation

## Purpose and status

This note proposes how game definitions and instance state should be organised.
It is a direction for the first playable game, not a finished schema or a
commitment to a particular entity framework.

MonoGame provides the game framework and an asset content pipeline; it does not
prescribe how buildings, monsters or their parameters are represented. Game
rules and data loading remain our responsibility.

## Separate definitions, state and behaviour

- **Definitions** describe a kind of thing and are shared by its instances.
  A smelter definition could specify its footprint, construction cost, storage
  limits and supported processes. A monster definition could specify maximum
  health, movement type and speed.
- **Instance state** describes one thing in a running game. A smelter instance
  might hold its position, current inventory, chosen process and production
  progress. A monster instance might hold its position and current health.
  Player-selected settings and upgrades also belong to the instance or another
  appropriate piece of game state, not the shared definition.
- **Behaviour** is implemented in C#: for example, consuming ingredients,
  producing outputs and selecting targets. Definitions select and tune
  supported behaviour; editable data is not arbitrary executable code.

An instance refers to its definition rather than copying all its parameters.
Effective values may also depend on upgrades or other game state; the rules for
combining these are still to be designed.

## Health and repairs

- Building and monster definitions specify maximum health; each instance
  tracks its current health. Reaching zero health destroys the building or
  kills the monster. Destruction of the hub ends the game.
- A building's repair cost scales proportionally with its missing health and
  its original construction cost. Restoring health equivalent to 100% of
  maximum health would cost 50% of the original construction cost, although a
  building destroyed at zero health cannot actually reach that repair case.
  For example, repairing 20% of maximum health costs 10% of the original
  construction cost, before any material-quantity rounding.
- Calculate the cost for each construction material separately and round each
  up to a whole unit. If all rounded costs are at most one unit, charge only
  one unit of the material with the highest unrounded cost. For example, raw
  costs of 0.7 A, 0.3 B and 0.3 C become 1 A. This minimum applies to a
  repair that restores health, not an undamaged building.
- When a building is marked for repair, calculate and fix the repair order
  from its missing health and original construction cost. The required items
  must be delivered by drones from building supply warehouses, not by
  conveyors. See [construction deliveries](game-concept.md#storage-and-construction).
- Each required item delivered restores an equal share of the health missing
  when the order was created: initial missing health divided by the total
  number of required items across all materials. The repair completes when
  all required items have been delivered.
- If the building takes further damage while under repair, cancel the repair
  order and remove its remaining costs. It is no longer marked for repair;
  the player must select it again to calculate a new order from its current
  health. Drones carrying items for the cancelled order return them to their
  originating warehouses.
- How to break ties between materials with equal highest unrounded costs,
  and represent fractional health remains to be designed.

## Authoring and runtime data

The [design tool](../DesignTool/README.md) already edits JSON for terrain,
buildings, materials, processes and monsters. These files are early authoring
data, not a complete runtime schema. Material icons and building art are stored
inside that data as vector shapes and motions, which the game will need to draw;
the [JSON reference](../DesignTool/README.md#json-reference-for-agents) defines
them. For example, some storage rules are in
notes, and some values can be left undecided. Image paths are absolute
authoring references, not portable runtime asset references.

Extend the existing authoring data and tool as playable features require it.
Replace gameplay rules in free-text notes with structured fields when the game
needs to use them; keep notes for human context. A runtime loader can initially
read JSON directly. A separate compilation step or binary format is optional
and should be justified by measured needs.

Authoring may allow incomplete designs. Before a game uses a definition,
validate all values and references required for the selected content, and
report actionable errors rather than silently inventing missing game rules.
Validation should include value ranges, units and cross-references, such as a
process referring to existing materials and a suitable building. Rules that
are intentionally unresolved during authoring need not prevent editing.

## Identity and saves

Definitions should have stable IDs distinct from display names. References
between definitions and saved instances should use those IDs, so renaming a
display name does not break them. Runtime indexes or generated property UIDs
are not persistent IDs.

The current authoring files use names for identity and references; stable IDs
are a proposed change, not something they already provide. Adding them will
need a migration for existing files and references, including a way to report
ambiguous or missing matches.

Save instance state separately from definitions and record which definition
each instance uses. Save compatibility when definitions change, including
versioning, migrations and missing definitions, remains to be designed. Do
not assume loading an old save against changed data is automatically safe.

## NamedProperties as prior art

The EdgeService2 NamedProperties system demonstrates typed named values,
grouping, range checks, change notifications and serialization. Those ideas,
or suitable parts of the implementation, may help an editor or debugging
inspector expose parameters. It is not necessary to adopt its property-host
model for every game object.

Its serializer updates existing properties rather than supplying a complete
game-definition loader; its documented list and error-handling caveats need
review before reuse. Its property-name UIDs are generated at runtime and must
not be used as persistent game IDs.

Keep frequently updated simulation state independent of editor notifications
and property wrappers unless profiling supports their use. In particular,
conveyor items are tile data rather than individual entities, as described in
[conveyors](conveyors.md). Measure memory, allocations and update costs with
representative buildings and late-game monster counts before choosing a
general runtime representation.

## First practical slice

1. Define the structured fields needed for one smelter, its materials and
   process, and one monster. Specify units and validation for those fields.
2. Load and validate those definitions, then create independent instances whose
   changing state does not modify the definitions.
3. Implement their behaviour in the simulation and test that multiple
   instances share definitions without sharing mutable state.
4. Measure representative workloads before generalising or optimising the
   representation.

## Open questions

- Which capabilities and parameters should each initial building and monster
  expose, and which are shared across types?
- How should upgrades combine with definition values, and where should
  player-selected configuration be stored?
- What ID format, migration and save compatibility policy should we use?
- Should content changes affect existing saves, and if so, how?
- How should authoring assets become portable game assets?
- Does the editor need dynamic property inspection, or are typed forms enough?
