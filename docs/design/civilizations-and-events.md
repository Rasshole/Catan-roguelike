# Civilizations and events (v131)

These two roguelike layers sit on top of the run setup (map, leader, unique draft) and the day/night loop.
They are data-driven:

- **Civilizations:** `Assets/_Project/Scripts/Core/Civilizations/`
  - `CivilizationLibrary` holds the text and art keys.
  - `CivilizationRules` holds every rule hook.
- **Events:** `Assets/_Project/Scripts/Core/Events/EventEngine.cs`
  - `EventLibrary.Pool` is an ordered list of `EventDefinition` entries. Each entry has a name, a description, a category, per-act weights, an effect delegate, and an optional availability predicate.
  - `EventEffects` holds the effect code.

Painted art lives in `Assets/_Project/Resources/Art/{Civilizations,Events,Cards}`. It is built by
`tools/art/make_emblems.py` from `tools/art/emblems-src` and `tools/art/card-frames-src`.

## Civilizations

### How the pick works

1. After the unique draft, `ConfirmRunSetup` deals an offer of **3 distinct civilizations**. The offer comes from `CivilizationOffer.Generate(runSeed)`, a seeded Fisher-Yates shuffle, so the same run seed always gets the same offer.
2. The game enters `GamePhase.RunSelectCivilization`.
3. The HUD shows three painted cards. Each card has an emblem, a name, a tagline, the passive (green) and the drawback (red).
4. `GameController.ChooseCivilization(id)` does the rest:
   - It applies any start bonus.
   - It logs "You lead X: passive".
   - It starts board setup.

The chosen civilization appears in the "You" player panel as its emblem plus a short name.

### Scope and saves

- Civilizations only affect the human player. The AI never has one.
- The pick is enabled through `GameController.CivilizationPickEnabled`. `GameManager` turns it on. Headless tests and old flows keep the legacy setup path (no civilization).
- The `Civilization` and `CivilizationOffer` fields are saved.

### The civilizations

v152: each civilization leader has exactly one small ability, in single-player (`GameController`) and in
pass-and-play / online (`Core/Match`). There are no stacked second passives and no drawbacks.
The text lives in `Assets/_Project/Scripts/Core/Civilizations/LeaderAbilities.cs`. Separate party traits and secret
quests are unchanged.

| Civilization | Single-player | Pass-and-play / online |
|---|---|---|
| **The Sea Folk** | Only with Fishermen of Catan: every drawn fish token is 25% one fish, 40% two, 35% three (no extra token). | Same. |
| **The Forest Folk** | Every 3rd road after setup costs no Lumber (roads only). At 9 roads (incl. setup), first Lumber bank trade each day is 2:1. | Same (each turn; cannot combine with Road Crew). |
| **Merchant Republic** | Days 1–7: first bank trade is 3:1. From day 8: first trade is 2:1, further trades 3:1. | Same (rounds 1–7 / from round 8). |
| **Steppe Nomads** | The first two settlements after setup cost 1 less Brick. | Same. |
| **Highland Clans** | The first 2 cities cost 1 less Ore. | Same. |
| **Shepherd Kingdom** | First Wool bank trade each day is 2:1; further Wool trades are 3:1. | Same, each turn. |
| **The Academy** | Every third night, draw 1 extra card. | The 2nd and 4th development cards bought cost 1 less Grain. |
| **Northern Raiders** | Up to 5 times per game, when a 7 is rolled, steal 1 random resource from the opponent. | Up to 5 times per game, when anyone rolls a 7, steal from the opponent with the most resource cards. |
| **Sun Kingdom** | If the robber blocks your city on a matching roll, gain 1 of that resource, once per morning at most. Nobody can steal from this player when a 7 is rolled. | The same, once per roll at most (cannot combine with Tough Hide; robber immunity combo removed). Knights, pirate and fish steals still work. |

Legacy single-player runs without a civilization use the matching ability: Merchant → Merchant Republic,
Pioneer → Forest Folk, Warlord → Northern Raiders, Architect → Highland Clans.
Limited-use progress is `LeaderProgress`, which is saved in single-player and hashed and sent in online views.
### v155 balance

- **Sea Folk:** no free token at the start of a turn or in the morning. Every draw (setup, production, replacement at
  the 7-token cap, recycled supply) takes one token from the shared supply as usual. If it is the old boot, it stays the
  old boot. If it is a fish token, its value is re-rolled: 25% / 40% / 35% for 1 / 2 / 3 fish. Matches use the saved
  `FishRng`; single-player uses the run seed and a saved draw counter. The token keeps its rolled value when spent or
  discarded and recycled, so the total token count stays the same, but later draws by other players may see the changed
  value.
- **Merchant Republic:** only the first successful bank trade of the turn (single-player: day) gets 3:1. A 2:1 harbour
  remains 2:1. Failed attempts and trades with other players do not use it. In a batch, each additional card uses the
  normal rate.
- Default victory target: **12 VP** in all modes; the old boot raises it to 13 for its holder. Selectable targets remain.

### v160 balance

- **Excluded trait combos:** Sun Kingdom is never offered Tough Hide (robber immunity + >6 discard combo removed completely); Forest Folk is never offered Road Crew.
- **Forest Folk:** roads and settlements built after setup share one counter; every 3rd costs no Lumber.
- **Academy:** 2nd and 4th development cards cost 1 less Grain (SP unchanged).
- **Northern Raiders:** triggers on any player's 7 (still max 3 per game).
- **Sea Folk:** 50% two fish, 50% three fish.
- **Merchant Republic:** owning 2+ harbours of any type (2:1 or 3:1) makes all bank trades 2:1.

### v159 balance

- **Brickwrights removed:** 9 leaders remain (8 when Fishermen of Catan is off).
- **Sun Kingdom + Tough Hide combo:** keeps full robber immunity (blocking and stealing), but discards half (rounded down) above **6 cards** on a 7 (Granary does not raise this).
- **Northern Raiders:** up to 3 raids per game (was 2).
- **The Academy:** 1st and 3rd development cards cost 1 less Grain (single-player extra card unchanged).
- **The Sea Folk:** fish rerolls are 20% one fish, 40% two, 40% three.
- **Shepherd Kingdom:** first Wool bank trade each turn/day is 2:1, further Wool trades are 3:1.
- **Merchant Republic:** keeps first bank trade each turn/day at 3:1; owning 2+ generic 3:1 harbours makes all bank trades 2:1.
- **Settlement piece limit:** 6 settlements per player (was 5).

### v158: Sun Kingdom and Tough Hide

Sun Kingdom alone produces 1 resource from its first blocked city, once per roll (single-player: once per morning).
Sun Kingdom alone can be stolen from normally.
In party matches, Tough Hide lets each city on a robbed tile produce 1 resource when its number is rolled.
A player with both is fully immune to the robber: all of that player's settlements and cities produce normally, and
that player can't be stolen from. Single-player runs do not have these party traits.

### Where the hooks are wired

- **Build costs:** `ModifierService.ApplyLeaderCostModifiers` ends in `CivilizationRules.ApplyCostModifiers`; matches use `MatchCivRules`.
- **Bank rate:** `BankTradeCalculator.GetGiveRateForResource` uses `CivilizationRules.BankRate` when you have no port.
- **Production and the robber:** every civilization is blocked by the robber; `ProductionCalculator` adds the Sun Kingdom's limited city yield.
- **Morning, night and sevens:** `GameController` calls `LeaderTraits.OnMorning`, `CivilizationRules.ExtraNightDraws` and `CivilizationRules.OnSevenRolled`.

## Events

### Timing

Events are on a **fixed cadence** instead of a random chance per night:

- Act 1 and Act 2: every **3rd** day.
- Act 3: every **2nd** day.

The rules are in `EventEngine.IsEventDay` and `DaysUntilNextEvent`. On an event night, `RollNightEvent` makes a weighted pick by act. `PickWeightedEvent` skips events whose availability predicate fails. For example, Squall needs the Fishermen variant, and Earthquake needs at least two numbered tiles.

The pick uses the `EventEngine` RNG, which is seeded from the run seed, so it is deterministic. The legacy `MaybeRollEvent` (chance, then pick) is kept for tests and tools.

### Lifetime

- **Daily effects** last for the following production day. `ClearDailyEventEffects` clears them at the end of the player day.
- **Permanent effects** stay for the rest of the run. These are token swaps and shifts, robber moves, cards and resources.

### Announcement

The HUD shows a wide painted event card during the night (and before the morning roll). The card has:

- the category emblem;
- a kicker line ("EVENT · DAY n · CATEGORY");
- the event name and description;
- a concrete detail line, for example "The 6 on Hills swapped with the 8 on Pasture.";
- a "Next event in N days" hint.

Clicking the card dismisses it. The tiles the event touched are tinted on the board through `EventBoardVisual`.

### The events

The weights column gives the weight in Act 1 / Act 2 / Act 3. A weight of 0 means the event cannot appear in that act.

| Event | Category | Weights (A1/A2/A3) | Effect | Lasts |
|---|---|---|---|---|
| Storm | Hardship | 1/2/3 | One random tile produces nothing today. | day |
| Famine | Hardship | 1/2/3 | Wheat rolls are capped at 1 tomorrow. | day |
| Gold Rush | Bounty | 1/1/2 | Ore production is doubled today. | day |
| Market Day | Trade | 1/1/1 | All shop trades are 3:1 today. | day |
| Good Harvest | Bounty | 1/1/1 | All resource rolls +1 tomorrow (respects the cap). | day |
| Bandit Raid | Robber | 1/2/3 | The robber moves to the tile where you produce the most. | permanent |
| Port Blockade | Sea | 0/0/2 | One port gives no discount today. | day |
| Resource Levy | Hardship | 0/0/2 | The crown takes 1 of your most abundant resource. | permanent |
| **Earthquake** | Board | 1/1/2 | Two number tokens (preferably different numbers) swap places. | permanent |
| **Shifting Fortunes** | Board | 1/1/1 | One number token shifts by ±1. It never lands on 7: it hops over 7, 2 only goes up and 12 only goes down. | permanent |
| **Double Harvest** | Bounty | 1/1/1 | All production is doubled today (`EventProductionPercent = 200`). | day |
| **Lean Times** | Hardship | 1/1/2 | All production is halved today, rounded down. | day |
| **Royal Patronage** | Gift | 1/1/1 | Every player draws a card. | permanent |
| **Harvest Festival** | Gift | 2/1/1 | Every player gets 1 of the same random resource. | permanent |
| **Blight** | Hardship | 1/1/2 | One random resource produces nothing today. | day |
| **Squall** | Sea | 1/1/1 | No fish are caught today. Only appears when Fishermen is enabled. | day |
| **Bountiful Land** | Bounty | 1/1/1 | One random terrain gives +1 per hit today. | day |
| **Restless Robber** | Robber | 1/1/1 | The robber moves to a random land tile. | permanent |

Events in **bold** are new in v131.

### Production order

Production for the human player is calculated in this order:

1. Base yield per hit.
2. The civilization delta per hit, floored at 0.
3. +1 per hit for Bountiful Land on its terrain.
4. Storm, Gold Rush and the robber (Sun Kingdom ignores the robber).
5. The civilization dice bonus (Forest Folk).
6. `ApplyEventModifiers`: the Blight resource is zeroed, then the production percent is applied.

### Adding an event

1. Append a value to `EventId`. Saves store enums as ints, so never reorder existing values.
2. Add an `EventDefinition` to `EventLibrary.Pool`. Appending keeps the existing seeded picks stable.
3. Put any non-trivial effect in `EventEffects`. Write the human-readable `EventDetail` there.
4. If the effect needs a new daily flag, add it to `GameState`, reset it in `ClearDailyEventEffects` and in `ResetForNewMap`, and save it as nullable so old saves still load.
5. Add tests in `Assets/Tests/EditMode/CivilizationAndEventV131Tests.cs`.

## Saves

New fields: `Civilization`, `CivilizationOffer`, `EventProductionPercent`, `EventBlockedResource`, `EventBonusResource`, `EventFishStorm`, `EventDetail`, `EventDay`.

Old saves without these fields load with these defaults:

- `Civilization`: none.
- `EventProductionPercent`: 100.
- `EventDay`: -1.
