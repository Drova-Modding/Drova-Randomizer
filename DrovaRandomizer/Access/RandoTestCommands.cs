using System.Globalization;
using DrovaRandomizer.Data;
using DrovaRandomizer.Systems;
using DrovaRandomizer.Systems.Checks;
using DrovaRandomizer.Systems.Generation;
using DrovaRandomizer.Systems.Run;
using DrovaRandomizer.Systems.Talents;
using DrovaRandomizer.Systems.World;
using DrovaRandomizer.UI;
using Drova_Modding_API;
using Drova_Modding_API.Access;
using Drova_Modding_API.Systems.Talents;
using Drova_Modding_API.Systems.Testing;
using Il2Cpp;
using Il2CppDrova;
using Il2CppDrova.ActorActions;
using Il2CppDrova.Brawl.Modules;
using Il2CppDrova.FlowSystem;
using Il2CppDrova.GlobalVarSystem;
using Il2CppDrova.GUI;
using Il2CppDrova.GUI.LearnGUI;
using Il2CppDrova.InteractionSystem;
using Il2CppDrova.Items;
using Il2CppDrova.Items.Stats;
using Il2CppDrova.Talent;
using Il2CppDrova.Utilities.LazyLoading;
using Il2CppInterop.Runtime;
using Il2CppOpenWorldSystem;
using Il2CppPathfinding;
using Il2CppTradingSystem.ItemContainers;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Il2CppCollections = Il2CppSystem.Collections.Generic;
using Object = UnityEngine.Object;

namespace DrovaRandomizer.Access
{
    /// <summary>The randomizer's TestAgent commands and state. Inert without --agent-port.</summary>
    internal sealed class RandoTestCommands : IRandoSystem
    {
        private const float ReachTolerance = 40f;

        private static Actor Player => Core.Player ?? throw new InvalidOperationException("no player yet");

        void IRandoSystem.Initialize(HarmonyLib.Harmony harmony)
        {
            TestAgent.RegisterState(() => "rando=" + (Randomizer.Active ? Randomizer.Seed.Number.ToString() : "none")
                + " checked=" + Randomizer.CheckedCount + " pending=" + Randomizer.State.PendingGrants.Count
                + " options=" + (Randomizer.Active ? Randomizer.Seed.Options.Hash() : "-") + " monsters=" + (Randomizer.Seed?.Monsters.Count ?? 0)
                + " factionwarned=" + (Randomizer.State.FactionWarned ? 1 : 0) + " cc=" + (Core.Ui.InCharacterCreation ? 1 : 0));
            TestAgent.RegisterCommand("rando_ambushers", _ => Traps.Ambushers.ToString(CultureInfo.InvariantCulture));
            TestAgent.RegisterCommand("rando_gate", GateCommand);
            TestAgent.RegisterCommand("rando_f3", tab => Core.Ui.Open(tab));
            TestAgent.RegisterCommand("rando_hooks", HooksCommand);
            TestAgent.RegisterCommand("rando_actoritems", ActorItemsCommand);
            TestAgent.RegisterCommand("rando_brawl", BrawlCommand);
            TestAgent.RegisterCommand("rando_mug", MugCommand);

            TestAgent.RegisterCommand("rando_teach", TeachCommand);
            TestAgent.RegisterCommand("rando_learned", _ => string.Join(",", TalentTable.Teachable.Where(name =>
                TalentContainerDatabase.TryGetTalent(name, out TalentContainer? talent) && Player.TalentActorModule.HasTalentLearned(talent.GUID))));
            TestAgent.RegisterCommand("rando_learn", name =>
            {
                TalentContainerDatabase.TryGetTalent(name.Trim(), out TalentContainer? talent);
                PlayerAttributeStats stats = Player.GetStats().TryCast<PlayerAttributeStats>()!;
                stats.GiveLearningPoint((talent ?? throw new InvalidOperationException("no talent " + name)).TalentCostLearnPoints);
                Player.TalentActorModule.LearnTalent(talent);
                return "learned, " + stats.GetAvailableTalentPoints() + " LP left";
            });
            TestAgent.RegisterCommand("rando_taughtby", name =>
            {
                TalentContainerDatabase.TryGetTalent(name.Trim(), out TalentContainer? talent);
                List<string> teachers = [];
                foreach (EntityInfo teacher in (talent ?? throw new InvalidOperationException("no talent " + name))._teachers)
                {
                    teachers.Add(teacher.name);
                }
                return string.Join(",", teachers.OrderBy(t => t, StringComparer.Ordinal));
            });

            TestAgent.RegisterCommand("rando_window", WindowCommand);
            TestAgent.RegisterCommand("rando_teachers", _ => string.Join(",", LoadedTeachers().Select(teacher =>
                teacher.name + "=" + teacher.GetLearnableTalents(Player).Count)));
            TestAgent.RegisterCommand("rando_openlearn", OpenLearnCommand);
            TestAgent.RegisterCommand("rando_clicklearn", ClickLearnCommand);
            TestAgent.RegisterCommand("rando_ui", _ =>
            {
                List<string> parts = [];
                for (Transform node = GUIGameHandler.TryGet().GetLearnGUI(false, true)._talentButtons[0].transform; node; node = node.parent)
                {
                    RectTransform? rect = node.TryCast<RectTransform>();
                    parts.Add(node.name + ":" + (rect != null && rect ? rect.rect.width.ToString("F0") + "/" + rect.sizeDelta.x.ToString("F0") : "-")
                        + (node.GetComponent<LayoutGroup>() ? "[layout]" : "") + (node.GetComponent<ContentSizeFitter>() ? "[fitter]" : ""));
                }
                return string.Join(" < ", parts);
            });
            TestAgent.RegisterCommand("rando_hoverlearn", index =>
            {
                GUI_Talent_LearnButton button = VisibleButtons(GUIGameHandler.TryGet().GetLearnGUI(false, true))[int.Parse(index)];
                button._perkButton.OnPointerEnter(new PointerEventData(EventSystem.current));
                return button._perkButton.GetTalentContainer().GetTalentName();
            });
            TestAgent.RegisterCommand("rando_known", _ => string.Join(",", TalentTable.Teachable.Where(name =>
                TalentContainerDatabase.TryGetTalent(name, out TalentContainer? talent) && Player.TalentActorModule.IsTalentKnown(talent.GUID))));

            TestAgent.RegisterCommand("rando_prefab", guid => FindLoaded(guid)._actorReference.AssetGUID);
            TestAgent.RegisterCommand("rando_alraunes", _ => string.Join(";", AlrauneShuffler.Plants.Select(plant =>
                plant.Key + "@" + Format(plant.Value.position))));
            // "rando_pickup x,y": the started pickup within 40 units, as "icon <sprite>", "vanilla" or "none".
            TestAgent.RegisterCommand("rando_pickup", at =>
            {
                string[] xy = at.Trim().Split(',');
                Vector2 spot = new(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture));
                PickupSprites.Pickup? near = PickupSprites.Pickups.Values.FirstOrDefault(p => p.Visual
                    && Vector2.Distance(p.Visual.transform.position, spot) < 40f);
                return near == null ? "none" : near.Visual.sprite == near.Vanilla ? "vanilla" : "icon " + near.Visual.sprite.name
                    + " size=" + (near.Visual.sprite.bounds.size.x * Math.Abs(near.Visual.transform.lossyScale.x)).ToString("F0", CultureInfo.InvariantCulture)
                    + " vanilla=" + (near.Vanilla.bounds.size.x * Math.Abs(near.Visual.transform.lossyScale.x / (near.Visual.transform.localScale.x / near.Scale.x))).ToString("F0", CultureInfo.InvariantCulture);
            });
            // "rando_iconsize <item id> ...": each item icon's pixel size, pixels per unit and world size.
            TestAgent.RegisterCommand("rando_iconsize", ids => string.Join(",", ids.Trim().Split(' ').Select(id =>
            {
                Sprite icon = ProviderAccess.ItemDatabase!.GetItemByReadableId(id).Icon;
                return id + ":" + icon.rect.width + "x" + icon.rect.height + "@" + icon.pixelsPerUnit + "=" + icon.bounds.size.x.ToString("F1", CultureInfo.InvariantCulture)
                    + "x" + icon.bounds.size.y.ToString("F1", CultureInfo.InvariantCulture);
            })));
            // "rando_pickups [shrunk|oversized]": the started pickups counted by vanilla sprite world size x shown size, as width:count, or
            // where the icons stand that were shrunk to a smaller vanilla sprite, nearest first, or with "oversized" how many
            // icons show larger than the vanilla sprite they replace, by their longer side.
            TestAgent.RegisterCommand("rando_pickups", mode => mode.Trim() == "oversized"
                ? PickupSprites.Pickups.Values.Count(pickup => pickup.Visual && PickupSprites.Size(pickup.Visual.sprite) * pickup.Visual.transform.localScale.x / pickup.Scale.x
                    > PickupSprites.Size(pickup.Vanilla) + 0.5f).ToString(CultureInfo.InvariantCulture)
                : mode.Trim() == "shrunk"
                ? string.Join(";", PickupSprites.Pickups.Values.Where(pickup => pickup.Visual && pickup.Visual.transform.localScale.x != pickup.Scale.x)
                    .Select(pickup => (Vector2)pickup.Visual.transform.position).OrderBy(at => Vector2.Distance(at, Player.GetCenterPosition())).Take(3)
                    .Select(at => at.x.ToString("F0", CultureInfo.InvariantCulture) + "," + at.y.ToString("F0", CultureInfo.InvariantCulture)))
                : string.Join(",", PickupSprites.Pickups.Values.Where(pickup => pickup.Visual)
                .GroupBy(pickup => (pickup.Vanilla.bounds.size.x * Math.Abs(pickup.Visual.transform.lossyScale.x)).ToString("F0", CultureInfo.InvariantCulture) + "->"
                    + (pickup.Visual.sprite.bounds.size.x * Math.Abs(pickup.Visual.transform.lossyScale.x)).ToString("F0", CultureInfo.InvariantCulture))
                .OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => group.Key + ":" + group.Count() + "(" + group.First().Vanilla.name + ")")));
            TestAgent.RegisterCommand("rando_reach", ReachCommand);
            // "rando_proc <spawner guid> <poison|bleed|spell item id>": the player's proc on that spawner's body.
            TestAgent.RegisterCommand("rando_proc", args =>
            {
                string[] parts = args.Trim().Split(' ');
                EliteCombat.RunProc(Player, FindLoaded(parts[0]).Actor, parts[1]);
                return parts[1];
            });
            // "rando_spell <spell item id>": what a proc of that spell does.
            TestAgent.RegisterCommand("rando_spell", id =>
            {
                (Il2CppDrova.ABI.ABI_Ability? ability, Il2CppDrova.StatusEffects.StatusEffect? effect) = EliteCombat.GetSpellEffect(id.Trim());
                return ability != null ? "ability " + ability.name : effect != null ? "effect " + effect.name : "none";
            });
            // "rando_maxhealth <n>": n more maximum health at once, without a reward toast per point.
            TestAgent.RegisterCommand("rando_maxhealth", amount =>
            {
                Player.GetHealth().AddRuntimeMaxHealth(int.Parse(amount.Trim(), CultureInfo.InvariantCulture));
                return Player.GetHealth().MaxHealth.ToString(CultureInfo.InvariantCulture);
            });
            // "rando_grant <reward id> <n>": queues a reward n times, as a check would.
            TestAgent.RegisterCommand("rando_grant", args =>
            {
                string[] parts = args.Trim().Split(' ');
                Randomizer.State.PendingGrants.AddRange(Enumerable.Repeat(parts[0], int.Parse(parts[1])));
                return parts[1];
            });
            // "rando_tooltip <item id>": opens the item's tooltip and answers its name and description.
            TestAgent.RegisterCommand("rando_tooltip", id =>
            {
                Item item = ProviderAccess.ItemDatabase!.GetItemByReadableId(id.Trim());
                // The controller reuses an open tooltip window, which only fits an item of the same kind.
                if (GUIGameHandler.TryGet(out GUIGameHandler? gui) && gui != null)
                {
                    gui.GetToolTipController().HideToolTip();
                }
                Il2CppDrova.GUI.ToolTip.GUITooltipBuilder.BuildItemTooltip(item, true);
                return item.GetLocalizedItemName() + " | " + item.GetLocalizedItemDescription();
            });
            // "rando_power <item id>": the power the item needs, as its tooltip shows it.
            TestAgent.RegisterCommand("rando_power", id =>
                "power=" + ItemStatsFactory.CreateItemStats(ProviderAccess.ItemDatabase!.GetItemByReadableId(id.Trim())).GetFightingStrengthRequirements());
            // "rando_eliteseed <guid> <rarity> [<guid> <least rarity> [always]]": the first seed that rolls those spawners so,
            // with "always" the second one poisoning its target on every hit.
            TestAgent.RegisterCommand("rando_eliteseed", args =>
            {
                string[] parts = args.Trim().Split(' ');
                EnemyAffix Roll(ulong seed, string guid) => Affixes.RollEnemy(seed, guid, Affixes.NormalFrequency);
                for (ulong seed = 1; seed < 1000000; seed++)
                {
                    if (Roll(seed, parts[0]).Rarity == int.Parse(parts[1])
                        && (parts.Length < 4 || Roll(seed, parts[2]).Rarity >= int.Parse(parts[3]))
                        && (parts.Length < 5 || Roll(seed, parts[2]) is { Proc: Affixes.Poison, ProcChance: 1f }))
                    {
                        return seed + " " + Roll(seed, parts[0]) + (parts.Length < 4 ? "" : " " + Roll(seed, parts[2]));
                    }
                }
                return "none";
            });
            // "rando_specialseed <guid> <special> [rarity]": the first seed that gives that spawner the special, at that rarity if given.
            TestAgent.RegisterCommand("rando_specialseed", args =>
            {
                string[] parts = args.Trim().Split(' ');
                for (ulong seed = 1; seed < 1000000; seed++)
                {
                    EnemyAffix affix = Affixes.RollEnemy(seed, parts[0], Affixes.NormalFrequency);
                    if (affix.Special == parts[1] && (parts.Length < 3 || affix.Rarity == int.Parse(parts[2])))
                    {
                        return seed + " " + affix;
                    }
                }
                return "none";
            });
            // "rando_forcespecial <spawner guid> <special|none>": the loaded elite gets that special, and its body is rebuilt.
            TestAgent.RegisterCommand("rando_forcespecial", args =>
            {
                string[] parts = args.Trim().Split(' ');
                Rarities.ForceSpecial(FindLoaded(parts[0]), parts[1]);
                return "forced";
            });
            // "rando_elite <spawner guid>": the loaded body's modifiers and trait words, or "common".
            TestAgent.RegisterCommand("rando_elite", guid =>
            {
                Actor? body = FindLoaded(guid.Trim()).Actor;
                return body != null && Rarities.TryGetElite(body, out EnemyAffix affix) ? affix + " " + string.Join("+", Affixes.Traits(affix)) : "common";
            });
            // "rando_label <spawner guid>": the label text the loaded elite gets once fought, lines joined by " / ".
            TestAgent.RegisterCommand("rando_label", guid =>
            {
                Actor? body = FindLoaded(guid.Trim()).Actor;
                return body != null && Rarities.TryGetElite(body, out EnemyAffix affix) ? EliteLabels.LabelText(body, affix).Replace("\n", " / ") : "common";
            });
            // "rando_affix <item id>": the modifiers of a variant or unique.
            TestAgent.RegisterCommand("rando_affix", id => RarityItems.AffixOf(id.Trim())?.ToString() ?? "none");
            // "rando_sets": per set the pieces the player wears and the count its tooltips show, as worn=a,b,c shown=a,b,c.
            TestAgent.RegisterCommand("rando_sets", _ => RarityItems.SetState());
            // "rando_gear": what the player's gear does in a fight, as the hit hook reads it.
            TestAgent.RegisterCommand("rando_gear", _ =>
            {
                RarityItems.GearEffects gear = RarityItems.GearOf(Player);
                return "leech=" + gear.SetLeech + " thorns=" + gear.SetThorns + " armour=" + gear.Armour.Length;
            });
            // "rando_weaponset": switches to the player's other weapon set as its button does, and answers the active one.
            TestAgent.RegisterCommand("rando_weaponset", _ =>
            {
                Actor.EquipmentModule equipment = Player.GetEquipmentModule();
                equipment.TrySelectEquipmentSet(equipment.ActiveSetIndex == 0 ? 1 : 0);
                return equipment.ActiveSetIndex.ToString(CultureInfo.InvariantCulture);
            });
            // "rando_drop": the last elite drop as gold=N tier=N items=id+id.
            TestAgent.RegisterCommand("rando_drop", _ => EliteDrops.LastDrop);
            // "rando_pickdrop <rarity> <tier> <n> [one]": n elite drop picks as "uniques=N rarities=r,r tiers=t,t". With "one"
            // the picks form a single drop, and "duplicates=N" counts the uniques in it more than once.
            TestAgent.RegisterCommand("rando_pickdrop", args =>
            {
                string[] words = args.Trim().Split(' ');
                int[] parts = words.Take(3).Select(int.Parse).ToArray();
                bool one = words.Length > 3 && words[3] == "one";
                List<Item> picks = [];
                for (int i = 0; i < parts[2]; i++)
                {
                    Item? pick = RarityItems.PickDrop(parts[0], parts[1], one ? picks : null);
                    if (pick != null)
                    {
                        picks.Add(pick);
                    }
                }
                List<ItemAffix> affixes = picks.Select(item => RarityItems.AffixOf(item.ReadableId)).OfType<ItemAffix>().ToList();
                List<string> uniques = picks.Select(item => item.ReadableId).Where(id => id.EndsWith("_unique", StringComparison.Ordinal)).ToList();
                return "uniques=" + uniques.Count
                    + " rarities=" + string.Join(",", affixes.Select(affix => affix.Rarity).Distinct().OrderBy(value => value))
                    + " tiers=" + string.Join(",", picks.Select(item => RarityItems.TierOf(item.ReadableId)).Distinct().OrderBy(value => value))
                    + (one ? " duplicates=" + (uniques.Count - uniques.Distinct(StringComparer.Ordinal).Count()) : "")
                    + (affixes.Any(affix => affix.Curse != "") ? " cursed=" + affixes.Count(affix => affix.Curse != "") : "");
            });
            // "rando_procs": the last procs that ran as source>target:proc:what it did.
            TestAgent.RegisterCommand("rando_procs", _ => string.Join(",", EliteCombat.ProcLog));
            // "rando_armour": the player's armour and magic resistance.
            TestAgent.RegisterCommand("rando_armour", _ =>
            {
                StatContainer stats = GlobalStatsSettings.GetStatContainer();
                AttributeStats own = Player.GetStats();
                return "armour=" + own.GetGenericStat(stats.PhysicalResistanceStat).GetIntValue()
                    + " magic=" + own.GetGenericStat(stats.MagicalResistanceStat).GetIntValue()
                    + " strength=" + own.GetGenericStat(stats.StrengthStat).GetIntValue()
                    + " dexterity=" + own.GetGenericStat(stats.DexStat).GetIntValue()
                    + " mind=" + own.GetGenericStat(stats.MindStat).GetIntValue()
                    + " crit=" + own.GetGenericStat(stats.CritChanceStat).GetFloatValue().ToString("F2", CultureInfo.InvariantCulture)
                    + " maxhealth=" + Player.GetHealth().MaxHealth
                    + " stamina=" + own.GetGenericStat(stats.StaminaGainStat).GetIntValue()
                    + " move=" + Format(own, stats.MoveSpeedStat)
                    + " haste=" + Format(own, RarityItems.ActionSpeedStat()) + " convert=" + Format(own, stats.PhysToMagicConversionStat)
                    + " ammo=" + Format(own, stats.AmmoChanceStat) + " poise=" + Format(own, stats.PoiseDmgMult)
                    + " staminareg=" + Format(own, stats.StaminaRegStat) + " staminacost=" + Format(own, stats.StaminaCostValue)
                    + " poisetaken=" + Format(own, stats.PoiseReceiveFactor) + " unstaggerable=" + (Player.PoiseController != null && Player.PoiseController._hasInfinitePoise) + " ";
            });
            // "rando_storm <spawner guid>": what a storm hit on that creature by the player would arc to.
            TestAgent.RegisterCommand("rando_storm", guid => EliteCombat.DescribeStorm(Player, FindLoaded(guid.Trim()).Actor));
            // "rando_attacks <spawner guid|me>": the actor's attacks used so far, as name:uses:speed stat=value:seconds, where the
            // seconds are its last swing's wind-up, hit and recovery together.
            TestAgent.RegisterCommand("rando_attacks", target =>
            {
                Actor actor = target.Trim() == "me" ? Player : FindLoaded(target.Trim()).Actor;
                List<string> attacks = [];
                foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AA_AttackAction>()))
                {
                    AA_AttackAction? attack = found.TryCast<AA_AttackAction>();
                    if (attack == null || attack._actor != actor || attack.UsageCounter == 0 || attack._curPhaseTimes == null)
                    {
                        continue;
                    }
                    GenericStatDesc? stat = attack.ActionType != null ? attack.ActionType.ActionSpeedStat : null;
                    AA_AttackAction.PhaseTimes times = attack._curPhaseTimes;
                    float seconds = times.AntpTime + times.KeyTime + times.ReturnTime;
                    attacks.Add(attack.name + ":" + attack.UsageCounter + ":" + (stat != null ? stat.name + "=" + Format(actor.GetStats(), stat) : "none")
                        + ":" + seconds.ToString("F3", CultureInfo.InvariantCulture));
                }
                return string.Join(",", attacks);
            });
            // "rando_vitals <spawner guid|me>": the actor's stagger, stamina and flow as current/maximum.
            TestAgent.RegisterCommand("rando_vitals", target =>
            {
                Actor actor = target.Trim() == "me" ? Player : FindLoaded(target.Trim()).Actor;
                string F(float value) => value.ToString("F1", CultureInfo.InvariantCulture);
                Il2CppDrova.Poise.PoiseController? poise = actor.PoiseController;
                Il2CppDrova.StaminaSystem.StaminaController? stamina = actor.GetStaminaController();
                FlowController? flow = actor.GetFlowBehaviour();
                return "poise=" + (poise != null ? F(poise._curValue) + "/" + F(poise._maxValue) : "-")
                    + " stamina=" + (stamina != null ? F(stamina._curStamina) + "/" + F(stamina.MaxStamina) : "-")
                    + " flow=" + (flow != null ? F(flow.GetCurrentFlow()) : "-");
            });
            // "rando_crit <chance>": adds to the player's critical hit chance, 1 for every hit.
            TestAgent.RegisterCommand("rando_crit", chance =>
            {
                Player.GetStats().GetGenericStat(GlobalStatsSettings.GetStatContainer().CritChanceStat)
                    .CreateModifier(float.Parse(chance.Trim(), CultureInfo.InvariantCulture), ModifiableFloat.Mode.Add);
                return "crit=" + Format(Player.GetStats(), GlobalStatsSettings.GetStatContainer().CritChanceStat);
            });
            // "rando_speedstats": each attack speed stat the loaded action types use, with how many use it.
            TestAgent.RegisterCommand("rando_speedstats", _ => string.Join(",", Resources.FindObjectsOfTypeAll(Il2CppType.Of<AA_ActionType>())
                .Select(found => found.TryCast<AA_ActionType>()).Where(type => type != null)
                .GroupBy(type => type!.ActionSpeedStat != null ? type.ActionSpeedStat.name : "none").Select(group => group.Key + ":" + group.Count())));
            // "rando_perf": the average frame time of the last seconds and the game's memory.
            TestAgent.RegisterCommand("rando_perf", _ => "frame=" + (ExtraMonsters.AverageFrame * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                + "ms memory=" + System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024) + "MB pending=" + ExtraMonsters.PendingCount);
            // "rando_extras": the extra creatures built so far and how many have a body.
            TestAgent.RegisterCommand("rando_extras", _ => ExtraMonsters.Describe());
            // "rando_extrapacks": loaded extras beside an epic or legendary spawner, as led=N minions=N own=N.
            TestAgent.RegisterCommand("rando_extrapacks", _ => ExtraMonsters.DescribePacks());
            // "rando_extra": the guid of the extra creature nearest to the player.
            TestAgent.RegisterCommand("rando_extra", _ => ExtraMonsters.Nearest(Player.GetCenterPosition()));
            // "rando_actorstats <guid>": a creature's attack speed, stagger damage and immunities.
            TestAgent.RegisterCommand("rando_actorstats", target =>
            {
                Actor actor = FindLoaded(target.Trim()).Actor;
                StatContainer stats = GlobalStatsSettings.GetStatContainer();
                AttributeStats own = actor.GetStats();
                return "haste=" + Format(own, RarityItems.ActionSpeedStat()) + " poise=" + Format(own, stats.PoiseDmgMult) + " move=" + Format(own, stats.MoveSpeedStat)
                    + " unstaggerable=" + (actor.PoiseController != null && actor.PoiseController._hasInfinitePoise)
                    + " rootimmune=" + (actor.GetStatusEffectHandler() != null && actor.GetStatusEffectHandler()._immuneToRoot);
            });
            // "rando_worn": each of the player's slots with an item, as id:main category:in active set:proc:effects applied.
            TestAgent.RegisterCommand("rando_worn", _ =>
            {
                List<string> worn = [];
                Il2CppCollections.List<ActorEquipSlot> slots = Player.GetEquipmentModule().AllItemSlotsRef;
                for (int i = 0; i < slots.Count; i++)
                {
                    Item? item = slots[i].GetItemOnSlot();
                    if (item != null)
                    {
                        worn.Add(item.ReadableId + ":" + item.Category.MainCategory + ":" + slots[i].IsInActiveSet() + ":" + (RarityItems.AffixOf(item.ReadableId)?.Proc ?? "-") + ":" + slots[i]._hasActiveEffectsApplied);
                    }
                }
                return string.Join(",", worn);
            });
            // "rando_elitehits": the last elite hits as weapon:proc:queued.
            TestAgent.RegisterCommand("rando_elitehits", _ => string.Join(",", EliteCombat.EliteHitLog));
            // "rando_itemstats <item id>": tooltip base damage and armour of an item.
            TestAgent.RegisterCommand("rando_itemstats", id =>
            {
                Item item = ProviderAccess.ItemDatabase!.GetItemByReadableId(id.Trim());
                Il2CppDrova.Items.Stats.ItemStats? stats = item.Category.MainCategory == ItemMainCategory.Weapon ? new(item) : null;
                Il2CppDrova.Items.Stats.ItemArmorStats armour = new(item);
                return "damage=" + (stats != null && stats._primaryStats != null ? stats._primaryStats.BaseDamage().ToString(CultureInfo.InvariantCulture) : "-")
                    + " armour=" + armour._physicalResistance + " magic=" + armour._magicalResistance + " rarity=" + item.Rarity;
            });
            // "lasthit=attacker>defender_weapon_factor variants=N elites=N unbuffed=N" plus name:rarity:health/base:xp of every loaded elite.
            TestAgent.RegisterCommand("rando_rarities", _ =>
            {
                List<string> elites = [];
                int unbuffed = 0;
                foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<LazyActor>()))
                {
                    LazyActor? lazy = found.TryCast<LazyActor>();
                    Actor? body = lazy != null && lazy.gameObject.scene.IsValid() ? lazy.Actor : null;
                    if (body == null || !body.IsInitialized || body.GetHealth() == null || body.GetHealth().IsDead || !Rarities.TryGetElite(body, out EnemyAffix affix))
                    {
                        continue;
                    }
                    Health health = body.GetHealth();
                    unbuffed += health.MaxHealth > health.BaseMaxHealth ? 0 : 1;
                    Il2CppCollections.List<ActorEquipSlot>? slots = body.GetEquipmentModule() != null ? body.GetEquipmentModule().AllItemSlotsRef : null;
                    List<string> gear = [];
                    for (int i = 0; slots != null && i < slots.Count; i++)
                    {
                        Item? worn = slots[i].GetItemOnSlot();
                        if (worn != null && worn.ReadableId.Contains("_r" + affix.Rarity + "v"))
                        {
                            gear.Add(worn.ReadableId);
                        }
                    }
                    elites.Add(lazy!.name + ":" + affix.Rarity + ":" + health.MaxHealth + "/" + health.BaseMaxHealth + ":xp" + body.GetStats().ExpOnDead
                        + ":gear=" + string.Join("+", gear));
                }
                return "lasthit=" + EliteCombat.LastHit.Replace(' ', '_') + " variants=" + RarityItems.VariantCount + " elites=" + elites.Count + " unbuffed=" + unbuffed + " labels=" + EliteLabels.LabelCount + " engaged=" + EliteCombat.EngagedCount + " " + string.Join(",", elites);
            });
            TestAgent.RegisterCommand("rando_placed", key => Randomizer.Active && Randomizer.Seed.Placement.TryGetValue(key.Trim(), out string? id) ? id : "none");
            TestAgent.RegisterCommand("rando_run", _ => Randomizer.RunKey);
            TestAgent.RegisterCommand("rando_trade", TradeCommand);
            TestAgent.RegisterCommand("rando_newgame", hero =>
            {
                SavegameGameHandler.TryGet().CreateNewCurrentSavegame(int.Parse(hero.Trim(), CultureInfo.InvariantCulture));
                SceneGameHandler.TryGet().LoadNewGameStartScene();
                return "character creation loading";
            });
            TestAgent.RegisterCommand("rando_cc", CharacterCreationCommand);
            TestAgent.RegisterCommand("rando_money", amount =>
            {
                Player.GetInventory().AddItem(new ItemStack(ItemUtil.GetMoneyItem(), int.Parse(amount.Trim(), CultureInfo.InvariantCulture)), false);
                return "money added";
            });
            TestAgent.RegisterCommand("rando_tradestock", TradeStockCommand);
            // "rando_price <item id>": the price traders ask for the item now.
            TestAgent.RegisterCommand("rando_price", id => ProviderAccess.ItemDatabase!.GetItemByReadableId(id.Trim())._buyValue.ToString(CultureInfo.InvariantCulture));
            // "rando_copycode": copies the run's share code as the button does, and answers the clipboard.
            TestAgent.RegisterCommand("rando_copycode", _ => RandoUi.Copy(RandoOptions.ShareCode(Randomizer.Seed.Number, Randomizer.Seed.Options))
                + " | clipboard=" + GUIUtility.systemCopyBuffer);
            TestAgent.RegisterCommand("rando_shelf", _ =>
            {
                GUI_Window_Merchant? window = Object.FindObjectOfType<GUI_Window_Merchant>();
                if (window == null || !window.IsWindowOpen)
                {
                    return "closed";
                }
                List<string> stacks = [];
                foreach (IItemContainer container in window._marketPlace.GetTraderLeft().GetAllItems())
                {
                    stacks.Add(container.GetItem().ReadableId + ":" + container.GetAmount());
                }
                return string.Join(";", stacks) + ";";
            });
            // "rando_hoverslot <item id>": opens the inventory and hovers the slot holding that item, which shows its tooltip there.
            TestAgent.RegisterCommand("rando_hoverslot", id =>
            {
                GUI_Window_GameMenu menu = GUIGameHandler.TryGet().GetPlayerGamePanel();
                if (!menu.IsWindowOpen)
                {
                    menu.ShowWindow();
                    menu.ChangePanel(0);
                    return "opened";
                }
                GUI_InventorySlot[] slots = Object.FindObjectsOfType<GUI_InventorySlot>();
                // A new hover only shows its tooltip once the last one ended.
                foreach (GUI_InventorySlot slot in slots.Where(slot => slot.IsHovered && slot.PointerHandler != null))
                {
                    slot.PointerHandler.OnPointerExit(new PointerEventData(EventSystem.current));
                }
                GUI_InventorySlot? target = slots.FirstOrDefault(slot => slot.isActiveAndEnabled && slot.Item != null
                    && slot.Item.ReadableId == id.Trim() && slot.PointerHandler != null);
                if (target == null)
                {
                    return "not shown";
                }
                target.PointerHandler.OnPointerEnter(new PointerEventData(EventSystem.current));
                return "hovered";
            });
            // "rando_chapter [chapter]": the story chapter traders stock by, after setting it if asked.
            TestAgent.RegisterCommand("rando_chapter", chapter =>
            {
                GInt current = GlobalAssetsGameHandler.TryGet().ChapterInt;
                if (chapter.Trim().Length > 0)
                {
                    current.SetValue(int.Parse(chapter.Trim(), CultureInfo.InvariantCulture), GVarContext.Empty);
                }
                return current.GetValue().ToString(CultureInfo.InvariantCulture);
            });
            // "rando_flow [set <value>]": the player's flow, after setting it if asked.
            TestAgent.RegisterCommand("rando_flow", args =>
            {
                FlowController flow = Player.GetFlowBehaviour();
                string[] parts = args.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && parts[0] == "set")
                {
                    float value = float.Parse(parts[1], CultureInfo.InvariantCulture);
                    flow.ChangeFlow(new FlowDeltaArgs(value - flow.GetCurrentFlow(), EFlowChangeType.Custom, null, false));
                }
                return flow.GetCurrentFlow().ToString("F1", CultureInfo.InvariantCulture);
            });
            // "rando_hide <name> ...": switches off the active objects of those names, such as overlays in the way of a screenshot.
            TestAgent.RegisterCommand("rando_hide", names => string.Join(",", names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name =>
            {
                GameObject? found = GameObject.Find(name);
                if (found == null)
                {
                    return name + "=none";
                }
                found.SetActive(false);
                return name + "=hidden";
            })));
            // "rando_resolution <width> <height>": borderless full screen at that size, for screenshots larger than the test window.
            TestAgent.RegisterCommand("rando_resolution", size =>
            {
                int[] parts = size.Trim().Split(' ').Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray();
                Screen.SetResolution(parts[0], parts[1], FullScreenMode.FullScreenWindow);
                return parts[0] + "x" + parts[1];
            });
            TestAgent.RegisterCommand("rando_finishcc", _ =>
            {
                Object.FindObjectOfType<GUI_ButtonClick_FinishCharacterCreation>()!.Finish(GameMode.Default);
                return "finished";
            });
        }

        private static string TradeCommand(string guid)
        {
            foreach (Actor npc in Resources.FindObjectsOfTypeAll<Actor>())
            {
                if (npc.gameObject.scene.IsValid() && ContainerTracker.GuidChain(npc).Contains(guid.Trim()))
                {
                    GUI_Window_Merchant window = ProviderAccess.GetGUIGameHandler()!.GetMerchantWindow();
                    window.Init(npc, true);
                    window.ShowWindow();
                    return "trading";
                }
            }
            throw new InvalidOperationException("no loaded actor " + guid);
        }

        private static string TradeStockCommand(string guid)
        {
            foreach (Actor npc in Resources.FindObjectsOfTypeAll<Actor>())
            {
                if (npc.gameObject.scene.IsValid() && ContainerTracker.GuidChain(npc).Contains(guid.Trim()))
                {
                    List<string> stacks = [];
                    foreach (ItemStack stack in npc.GetInventoryActorModule().GetTradeInventory().InventoryItems)
                    {
                        stacks.Add(stack.Item.ReadableId + ":" + stack.Amount);
                    }
                    return stacks.Count == 0 ? "none" : string.Join(";", stacks);
                }
            }
            throw new InvalidOperationException("no loaded actor " + guid);
        }

        private static string CharacterCreationCommand(string args)
        {
            string[] parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            RandoOptions options = RandoOptions.FromPreset("default")!;
            foreach (string pair in parts.Skip(1))
            {
                string[] keyValue = pair.Split('=');
                options[keyValue[0]] = int.Parse(keyValue[1], CultureInfo.InvariantCulture);
            }
            Core.Ui.ChooseNewGameRun(parts[0], options);
            return "randomize on";
        }

        private static string GateCommand(string name)
        {
            foreach (OW_Teleporter gate in TeleporterAccess.GetAllGates())
            {
                if (gate.name == name && gate.gameObject.scene.IsValid())
                {
                    Vector3 position = gate.transform.position;
                    return position.x.ToString("F0") + "," + position.y.ToString("F0") + " -> "
                        + gate._targetPos.x.ToString("F0") + "," + gate._targetPos.y.ToString("F0");
                }
            }
            throw new InvalidOperationException("no loaded gate " + name);
        }

        private static string HooksCommand(string fragment)
        {
            return string.Join(";", Hooking.FiredCounts()
                .Where(hook => hook.Label.Contains(fragment.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(hook => hook.Label + "=" + hook.Calls));
        }

        private static string ActorItemsCommand(string guid)
        {
            foreach (Actor actor in Resources.FindObjectsOfTypeAll<Actor>())
            {
                if (actor.gameObject.scene.IsValid()
                    && (ContainerTracker.GuidChain(actor).Contains(guid.Trim()) || actor.name == guid.Trim() || (actor.transform.parent != null && actor.transform.parent.name == guid.Trim())))
                {
                    List<string> stacks = [];
                    foreach (ItemStack stack in actor.GetInventory().InventoryItems)
                    {
                        stacks.Add(stack.Item.ReadableId + ":" + stack.Amount);
                    }
                    return stacks.Count == 0 ? "none" : string.Join(";", stacks);
                }
            }
            throw new InvalidOperationException("no loaded actor " + guid);
        }

        private static string BrawlCommand(string guid)
        {
            foreach (Actor npc in Resources.FindObjectsOfTypeAll<Actor>())
            {
                if (npc.gameObject.scene.IsValid() && ContainerTracker.GuidChain(npc).Contains(guid.Trim()))
                {
                    BrawlUtil.StartBrawl(Player.GetEntityInfo(), npc.GetEntityInfo(),
                        new Il2CppCollections.List<EntityInfo>(), new Il2CppCollections.List<EntityInfo>(),
                        new Il2CppCollections.List<ItemStack>());
                    return "brawl started";
                }
            }
            throw new InvalidOperationException("no loaded actor " + guid);
        }

        private static string MugCommand(string guid)
        {
            foreach (Interact_Bhvr_LootKnockout loot in Resources.FindObjectsOfTypeAll<Interact_Bhvr_LootKnockout>())
            {
                Actor? owner = loot._ownerActor;
                if (!loot.gameObject.activeInHierarchy || owner == null || !ContainerTracker.GuidChain(owner).Contains(guid.Trim()))
                {
                    continue;
                }
                InteractableTrigger trigger = loot.GetComponentInParent<InteractableTrigger>();
                if (!trigger.IsActorInRange(Player))
                {
                    throw new InvalidOperationException("not in range of the loot");
                }
                return trigger.TryStartInteractAction(Player) ? "used" : throw new InvalidOperationException("the game refused");
            }
            throw new InvalidOperationException("no knockout loot of " + guid);
        }

        private static string TeachCommand(string configName)
        {
            foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<TeacherConfig>()))
            {
                if (found.name == configName)
                {
                    List<string> names = [];
                    foreach (TeachableTalent offered in found.Cast<TeacherConfig>().GetLearnableTalents(Player))
                    {
                        names.Add(offered._talent.name);
                    }
                    return names.Count == 0 ? "nothing" : string.Join(",", names);
                }
            }
            throw new InvalidOperationException("no loaded " + configName);
        }

        private static List<TeacherConfig> LoadedTeachers()
        {
            List<TeacherConfig> teachers = [];
            foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<TeacherConfig>()))
            {
                TeacherConfig teacher = found.Cast<TeacherConfig>();
                if (teacher._talents != null && teacher._talents.Count > 0 && teachers.All(t => t.name != teacher.name))
                {
                    teachers.Add(teacher);
                }
            }
            return teachers;
        }

        private static string OpenLearnCommand(string args)
        {
            string[] parts = args.Trim().Split(' ');
            TeacherConfig teacher = LoadedTeachers().FirstOrDefault(t => t.name == parts[0])
                ?? throw new InvalidOperationException("no loaded " + parts[0]);
            Player.GetStats().TryCast<PlayerAttributeStats>()!.GiveLearningPoint(int.Parse(parts[1]));

            GUI_LearnWindow window = GUIGameHandler.TryGet().GetLearnGUI(false, true);
            window.Init();
            window.SetLearnableTalents(teacher.GetLearnableTalents(Player));
            window.DisableLearnableStats();
            return string.Join(",", VisibleButtons(window).Select(button => button._perkButton.GetTalentContainer().name));
        }

        private static string ClickLearnCommand(string index)
        {
            GUI_LearnWindow window = GUIGameHandler.TryGet().GetLearnGUI(false, true);
            List<GUI_Talent_LearnButton> buttons = VisibleButtons(window);
            buttons[int.Parse(index)]._button.onClick.Invoke();
            LearnService service = window._learnService;
            window._okButton.onClick.Invoke();
            service.FinishLearnSelection();
            service.ApplyData();
            return Player.GetStats().TryCast<PlayerAttributeStats>()!.GetAvailableTalentPoints() + " LP left";
        }

        private static List<GUI_Talent_LearnButton> VisibleButtons(GUI_LearnWindow window)
        {
            List<GUI_Talent_LearnButton> visible = [];
            foreach (GUI_Talent_LearnButton button in window._talentButtons)
            {
                if (button.gameObject.activeSelf)
                {
                    visible.Add(button);
                }
            }
            return visible;
        }

        private static string WindowCommand(string args)
        {
            string[] parts = args.Trim().Split(' ');
            Actor player = Player;
            TeacherConfig? teacher = null;
            foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<TeacherConfig>()))
            {
                if (found.name == parts[0])
                {
                    teacher = found.Cast<TeacherConfig>();
                }
            }
            if (teacher == null)
            {
                throw new InvalidOperationException("no loaded " + parts[0]);
            }

            Il2CppCollections.List<TeachableTalent> offered = teacher.GetLearnableTalents(player);
            TalentContainer? pick = null;
            foreach (TeachableTalent slot in offered)
            {
                bool random = parts[1] == "random" && RandomTalent.IsEntry(slot._talent.GUID);
                if (random || slot._talent.name == parts[1])
                {
                    pick = slot._talent;
                }
            }
            if (pick == null)
            {
                throw new InvalidOperationException(parts[1] + " is not offered");
            }

            PlayerAttributeStats stats = player.GetStats().TryCast<PlayerAttributeStats>()!;
            stats.GiveLearningPoint(pick.TalentCostLearnPoints);
            LearnService service = new(player);
            service.AddLearnableTalents(offered);
            service.ToggleTalentSelected(pick);
            service.ApplyData();
            return "cost " + pick.TalentCostLearnPoints + ", " + stats.GetAvailableTalentPoints() + " LP left";
        }

        private static LazyActor FindLoaded(string guid)
        {
            foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<LazyActor>()))
            {
                LazyActor? lazy = found.TryCast<LazyActor>();
                if (lazy != null && lazy.gameObject.scene.IsValid() && lazy._guidstring == guid)
                {
                    return lazy;
                }
            }
            throw new InvalidOperationException("no loaded spawner " + guid);
        }

        private static string ReachCommand(string points)
        {
            Vector2 from = Player.GetFeetPosition();
            List<string> answers = [];
            foreach (string point in points.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] xy = point.Split(',');
                Vector2 goal = new(float.Parse(xy[0], CultureInfo.InvariantCulture),
                    float.Parse(xy[1], CultureInfo.InvariantCulture));
                ABPath path = ABPath.Construct(new Vector3(from.x, from.y, 0f), new Vector3(goal.x, goal.y, 0f));
                AstarPath.StartPath(path);
                AstarPath.BlockUntilCalculated(path);
                bool reached = !path.error && path.vectorPath != null && path.vectorPath.Count > 0
                    && (new Vector2(path.vectorPath[path.vectorPath.Count - 1].x, path.vectorPath[path.vectorPath.Count - 1].y) - goal).magnitude <= ReachTolerance;
                answers.Add(reached ? "1" : "0");
            }
            return string.Join(";", answers);
        }

        private static string Format(AttributeStats stats, GenericStatDesc? stat)
        {
            return stat == null ? "-" : stats.GetGenericStat(stat).GetFloatValue().ToString("F2", CultureInfo.InvariantCulture);
        }

        private static string Format(Vector3 position)
        {
            return position.x.ToString("F0") + "," + position.y.ToString("F0");
        }
    }
}
