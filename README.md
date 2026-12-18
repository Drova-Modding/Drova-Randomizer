# Drova Randomizer

A randomizer for *Drova - Forsaken Kin*. It shuffles what chests, containers, quest rewards and shops hand out,
and optionally critters, ore veins, caches, loose items, muggings and kill/learning milestones. Cave entrances,
rune riddles, Mandragora plants, monsters and teachers can be shuffled too. No server needed.

## Install

1. Install MelonLoader and the [Drova Modding API](https://github.com/Drova-Modding/Drova-Modding-API) 0.10.0 or newer.
2. Extract `DrovaRandomizer.zip` into the game folder.

Don't play a randomizer run and an ArchipelagoDrova seed on the same save.

## Play

- **New game:** the randomizer window opens in character creation. Pick a seed, a preset and options, switch
  **Randomize** on and finish your character. The intro is skipped.
- **Existing save:** press **F3**, set up the run and press **Start run**.

The run is saved with your game. The spoiler log is in `UserData/DrovaRandomizer/`. Same seed and options give
the same run. **Copy share code** puts both on the clipboard as one text (`seed-options`). Paste one into the seed field to
play the same run.

- Keys, quest items and energy crystals stay where they are (except in Carnage mode), so a seed can't lock itself.
- With shops on, traders sell the randomized items at their normal price. Keys, quest items, experience and
  talents never end up in a shop.
- Pick the faction you will join. Quests of the other faction never hold progression.
- With **Item rarities and elite enemies** on, enemies and NPCs can come up as elites with more health, damage,
  armour, magic resistance or speed, or an effect on their hits (some poison on every hit). They are a bit larger,
  give two to five times the experience, and once you fight them show their traits above them in their rarity's colour
  (Tough, Swift, Venomous, ...); legendary elites carry a name of their own. Some elites have a special trait: Vampiric,
  Thorned, Volatile (bursts when it dies), Jailer (roots you), Summoner, Regenerating, Brood (releases a pack when it
  dies), Plaguebearer (hitting it can poison you), Enraged (hits harder when nearly dead), Undying (survives one killing
  blow), Unstoppable (cannot be staggered or rooted), Exhausting (its hits drain stamina), Siphoning (its hits drain
  flow), Frenzied (attacks faster), Crushing (staggers harder) or Blighting (its hits weaken your healing). **Elite frequency** sets how
  many there are, from Low to Hell. Options > Modding hides these names or changes their size. Elite humans wear and
  wield gear of their rarity. Weapons and armour you find can be a rarity above their own, up to legendary: stronger,
  as their tooltip shows, and from rare upwards with a chance (higher the rarer the item) to poison, cause bleeding or
  cast one of the game's attack, summoning or battle cry spells on a hit. Armour does so when you are hit or on your
  own hits. A variant needs a little more or less power than its base item. Most also carry a bonus (life leech, thorns, an attribute, maximum
  health, critical hit chance, damage against elites, attack speed, critical damage, magic damage, ammunition saving,
  armour, magic resistance, stamina, movement speed, flow regeneration, more elite gold, a chance at rarer finds,
  stagger damage, damage against weakened enemies, healing on kills, stamina regeneration and costs, stagger
  resistance or surviving a killing blow) and are named after what they do. Killed elites drop gold and sometimes items that
  suit their strength. Strong legendary elites can drop one of eight unique items. Every epic or legendary elite also
  drops a missing piece of one of three item sets, whose tooltips show how many pieces you wear. Epic and legendary
  creatures lead the common ones of their kind around them as minions. The variants are custom items in
  `Mods/Modding_API/Items/DrovaRandomizer_rarities.json`. Delete that file after removing the mod and saves fall back
  to the normal items.
- **Better loot in later areas** keeps strong gear out of the early areas and makes found items rarer the further
  you get. The Red Tower gives only legendaries. Shops follow it too, and stock a trader only gets in a later chapter
  can be strong.
- **Cursed items**: some epic and legendary items you find or elites drop are cursed. A cursed item has a power far
  beyond its rarity, such as double damage, hits that strike twice or arc to nearby enemies, three arrows per shot,
  healing and speed on kills, a spell on every hit, immunity to staggering or surviving a killing blow, and a price in
  red, such as taking more damage, less health, weaker healing, slower movement or attacks, costlier stamina, hits
  that cost health or elites hitting harder. Take it off to lose both.
- **More enemies** adds creatures beside the ordinary monster spawners: More (one at every other spawner), Many (one
  to three at each) or Crazy (five to ten at each). They are the same on every load and for every co-op player, and
  the ones you kill stay dead.

- **Traps among the loot** turns some loot into a trap: an ambush of creatures, poison or a thief who runs off with some
  of your coins. Catch the thief and kill it to get them back. Traps are never sold in shops.
- **Random starting kit** starts you with a random cheap weapon, a piece of armour, three attribute points and some coins.
- **Random shop prices** makes every shop item cost 50% to 150% of its usual price, always more than it sells for.

**Co-op** (with the co-op mod): everyone plays the host's run. Your own run comes back when you leave. All players
need the same randomizer version. With shared loot on, a location one player loots or buys from is done for
everyone.

**Console:** `rando_start [seed|share code] [default|minimal|completionist|chaos] [option=value ...]`, for example
`rando_start 4242 default traders=1`. The option keys are in `Systems/Generation/RandoOptions.cs`.

## Develop

- `dotnet build DrovaRandomizer` builds and copies the DLL to the game (`GamePath` in `Directory.Build.props`).
  A Release build also writes `dist/DrovaRandomizer.zip`.
- `dotnet test DrovaRandomizer.Tests` checks the generator over many seeds and options.
- In-game tests need Debug builds of the mod and the API:
  `dotnet run --project "../Drova Modding API/tools/Drova.TestRunner" -c Debug -- tests/scenarios/smoke.scn`.
- `python tools/gen_data.py` regenerates the item and location tables after a game update. The scripts in
  `tools/extract_locations` produce the other tables.

## License

Code: MIT (`LICENSE`). The rune art in `assets/` may only be used in connection with Drova (`assets/LICENSE`).
