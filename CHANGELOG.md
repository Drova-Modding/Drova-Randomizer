# Changelog

## [0.6.0] - 2026-12-18
### Added
- New option "Traps among the loot": Off, Few, Some or Many. Some of the loot becomes a trap instead: an ambush of creatures around you, poison, or a thief who takes 30% of your coins and runs off with them. Catch the thief and kill it to get the coins back. Traps never end up in a shop. In co-op the host spawns every ambush and thief, so everyone sees the same ones.
- New option "Random starting kit": the run starts with a random cheap weapon (with arrows for a bow), a cheap piece of armour, three random attribute points and 25 to 225 coins.
- New option "Random shop prices": every shop item costs 50% to 150% of its usual price, the same for a seed on every machine. It always costs more than it sells for.
- Share codes: "Copy share code" puts the seed and all options on the clipboard as one text, such as `4242-1.1.1.0...`. Pasting one into the seed field takes over its seed and options, and `rando_start` accepts one in place of the seed. The spoiler log starts with the run's code.

## [0.5.0] - 2026-12-04
### Added
- New option "Better loot in later areas". Strong gear lies only in areas you reach later, and found items roll rarer the further you get: early areas give at most rare items, legendaries come from the Red Moor onwards, and the Red Tower gives only legendaries. Milestones count as later the more you reach. Shops follow it too: early traders sell early gear, and stock a trader only gets in a later chapter can be strong. Off by default, so runs already started stay as they are.
- New elite traits: Brood (releases a pack when it dies), Plaguebearer (hitting it can poison you), Enraged (hits harder below a third of its health), Undying (survives its first killing blow and heals), Unstoppable (cannot be staggered or rooted), Exhausting (its hits drain stamina), Siphoning (its hits drain flow), Frenzied (attacks faster), Crushing (staggers harder) and Blighting (its hits weaken your healing for a while).
- New item bonuses: Slaying (more damage against elites), Haste (faster attacks), Ruin (harder critical hits) and Sorcery (part of the damage turns magical) on weapons, and the Quiver (a chance not to use ammunition) on bows and slings. Armour, magic resistance, maximum stamina, movement speed, flow regeneration, Greed (more gold from elites) and Fortune (found items can be a rarity higher) on armour, rings and trinkets. Also Staggering, Execution (more damage below 30% health) and Feasting (kills heal) on weapons, Vigour (stamina regeneration), Ease (cheaper stamina), Steadfastness (less stagger) and the Second Wind (survives a killing blow once every 90 seconds) on armour, rings and amulets.
- A weapon variant needs a little more or less power than its base item.
- New option "Cursed items": some epic and legendary items you find or elites drop are cursed, with a power far beyond their rarity and a price. Weapon powers: Carnage (much more damage), Echoes (hits can strike again), Storms (hits arc to two nearby enemies), the Reaper (kills heal and speed you up), Frenzy (much faster attacks), Bloodlust (strong leech), Overload (its spell on every hit) and, on bows and slings, the Volley (three arrows or stones per shot). Armour, ring and amulet powers: the Juggernaut (much armour, cannot be staggered), the Phoenix (survives a killing blow), Mirrors (strong thorns), Avarice (rarer finds), Wrath (all your hits deal more) and the Gale (much faster movement). Prices: more damage taken, less maximum health, weaker healing, slower movement, slower attacks, costlier stamina, hits that cost health or elites hitting harder. Off by default.
- New option "More enemies": Off, More, Many or Crazy (five to ten extra creatures at each monster spawner). The extras are the same on every load and for every co-op player, and the ones you kill stay dead. Off by default.

### Changed
- Hit effects of items trigger more often the rarer the item: 15% when rare, 20% when epic and 25% when legendary, instead of always 20%. Armour, rings and amulets with a hit effect cast it either when you are hit or on your own hits, as their tooltip says.
- Hit effects roll from the run's seed instead of the game's random numbers. In co-op one machine rolls each hit, as before.
- A summoner calls its first pack as soon as the fight starts, also when it strikes first. Epic summoners call three packs 15 seconds apart and legendary ones four packs 12 seconds apart, instead of two 20 seconds apart.
- One elite drop never holds the same unique twice. A unique already in it is replaced by another legendary item.
- Some elites have a different special trait and some items a different bonus than before.

### Fixed
- A summoner that used up its calls no longer starts over when the fight goes on.
- A loose item no longer shows an icon larger than the item art it replaces. Small pickups such as berries or boots showed the placed item's icon far too big.

## [0.4.0] - 2026-11-28
### Added
- Elites can have a special trait: Vampiric (heals from its hits), Thorned (hurts whoever hits it), Volatile (bursts when it dies), Jailer (roots its target), Summoner (calls a pack once or twice per fight) or Regenerating. Every legendary elite has one.
- Weapons and armour can carry a bonus: life leech (weapons), thorns (armour), Strength, Dexterity, Mind, maximum health or critical hit chance. Every rare or better item has one.
- A variant with a hit effect or bonus is named after it, such as "Venomous Short Sword of the Bear".
- Eight unique legendaries with their own names, such as Grimmaw's Fang and the Ring of the Undying. Strong legendary elites can drop them.
- New option "Elite frequency": Low, Normal, High or Hell.
- Killed elites drop gold. Epic elites drop up to two items and legendary elites two or three. A drop suits the strength of the elite that dropped it.
- Three item sets of three pieces each: Vorgath's Wrath, Nerith's Veil and The Hollow Grove. Two pieces worn give a bonus and three a second one. A piece's tooltip shows how many of its set you wear. Every epic or legendary elite you kill drops a piece you don't have yet, from the set you are closest to completing, so every piece can be had.
- Packs: common creatures near an epic or legendary one of their kind are its minions, with half its strength and the same hit effect.

### Changed
- Once you fight an elite, its traits (Tough, Brutal, Hardened, Warded, Swift, Venomous, Toxic, Savage, Arcane) stay above its health bar in its rarity's colour until it dies. Legendary elites also carry a name of their own. Options > Modding can hide these names or change their size.
- Rarity variants are only handed out above their item's own rarity, so the colour and rarity in the tooltip always tell a variant apart. Variants already in a save keep working.
- Elites give 2 to 5 times the experience instead of 2 to 17 times.
- Only poison triggers on every hit now. Procs no longer cast movement, vision or form spells. Items you already have may cast a different spell.

### Fixed
- An elite human with a rarity weapon now also triggers its own rolled hit effect.
- Co-op: a client's rarity weapon now hits as hard on the host as it does on the client, and its poison and bleeding count. Before, a client's weapon power was lost on creatures.
- Co-op: every player who fought an elite gets its drop, whoever dealt the last blow. Before, a client never got one.
- Co-op: summoning, regenerating and vampiric elites act once, on the host, whichever player fights them. Leech, thorns and hit effects apply once.
- Poison and bleeding from hit effects count as the attacker's damage, so a kill by them gives experience.
- Bernold's chest in the Ruins is no longer a location. Passing out after Eugen's shots puts all your belongings into it, and opening it as a location could take some of them away.

## [0.3.0] - 2026-11-22
### Added
- New option "Item rarities and elite enemies". Enemies and NPCs can be elites with more health, damage, armour, magic resistance or speed, or a hit effect (some trigger it on every hit). Elites are larger, give much more experience and can drop an item of their rarity, and elite humans carry gear of their rarity.
- Weapons and armour you find can be uncommon to legendary, with higher stats shown in the tooltip and, from rare upwards, a chance to poison, cause bleeding or cast any of the game's spells on a hit.

## [0.2.0] - 2026-11-03
### Added
- Loose items show the icon of the item placed there.
- New "Chaos" preset: every shuffle on and at its maximum (monsters shuffled across tiers), including quest-property items and Carnage.

### Changed
- "Completionist" also shuffles shops, muggings, cave entrances, rune riddles, Mandragora plants, monsters (same tier), talents as found items and what teachers teach, and adds the random talent at teachers.
- The random talent at a teacher uses the API's learn window, so teachers with many talents show them all.
- Needs Drova Modding API 0.8.0 or newer.

## [0.1.0] - 2026-10-27
First release.
