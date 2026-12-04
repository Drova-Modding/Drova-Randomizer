using System.Diagnostics;
using System.Globalization;
using DrovaRandomizer.Systems.Generation;
using Drova_Modding_API.Access;
using Drova_Modding_API.GlobalFields;
using Drova_Modding_API.Systems.Coop;
using Il2Cpp;
using Il2CppDrova;
using Il2CppDrova.ABI;
using Il2CppDrova.ActorActions;
using Il2CppDrova.Alignment;
using Il2CppDrova.FlowSystem;
using Il2CppDrova.Items;
using Il2CppDrova.StaminaSystem;
using Il2CppDrova.StatusEffects;
using MelonLoader;
using UnityEngine;
using Il2CppCollections = Il2CppSystem.Collections.Generic;

namespace DrovaRandomizer.Systems.World
{
    /// <summary>What elites and rarity items do in a fight: weapon power, hit effects, leech, thorns and the elite specials.</summary>
    internal static class EliteCombat
    {
        private const int MaxComboSteps = 6;

        /// <summary>A summoner only calls helpers while the player is this close, in world units.</summary>
        private const float SummonRange = 600f;

        /// <summary>Share of its maximum health a regenerating elite heals every second.</summary>
        private const float RegenShare = 0.015f;

        /// <summary>Share of the damage a vampiric elite heals.</summary>
        private const float VampiricShare = 0.3f;

        /// <summary>Share of the damage a thorned elite reflects.</summary>
        private const float EliteThornsShare = 0.25f;

        /// <summary>Chance that hitting a plaguebearer poisons the attacker.</summary>
        private const float PlagueChance = 0.5f;

        /// <summary>An enraged elite hits this much harder below <see cref="EnragedBelow"/> of its health.</summary>
        private const float EnragedFactor = 1.5f;

        private const float EnragedBelow = 0.3f;

        /// <summary>Share of its maximum health an undying elite heals when it cheats death.</summary>
        private const float UndyingHealShare = 0.3f;

        /// <summary>Seconds after a hit that an echo strikes again.</summary>
        private const float EchoDelay = 0.25f;

        /// <summary>Hits of elites deal this much more to a wearer of a hunted item, fragile items take more from every hit.</summary>
        private static float HuntedFactor => 1f + Affixes.PriceAmount(Affixes.Hunted) / 100f;

        private static float FragileFactor => 1f + Affixes.PriceAmount(Affixes.Fragile) / 100f;

        /// <summary>Effects due later than next frame, with the time each is due.</summary>
        private static readonly List<(float At, Action Effect)> TimedEffects = [];

        /// <summary>Until when each blighted body heals less and by how many percent, by instance id.</summary>
        private static readonly Dictionary<int, (float Until, int Percent)> Blighted = [];

        /// <summary>When each body may cheat death again through a phoenix or second wind item, by instance id.</summary>
        private static readonly Dictionary<int, float> RebirthReady = [];

        /// <summary>The reaper's speed boost on the player and when it ends.</summary>
        private static ModifiableFloat.Modifier? _rush;
        private static float _rushUntil;

        /// <summary>Hit effects run a frame late, because applying an effect inside the damage funnel re-enters it.</summary>
        private static readonly List<Action> PendingEffects = [];

        /// <summary>Summoners and regenerating elites in a fight, and when each acts next.</summary>
        private static readonly List<Engagement> Engaged = [];

        private static readonly List<CoopPlayer> PlayerBuffer = [];

        /// <summary>What each proc spell does: an ability spawned at the target, or else an effect on its caster.</summary>
        private static readonly Dictionary<string, (ABI_Ability? Ability, StatusEffect? Effect)> SpellEffects = new(StringComparer.Ordinal);

        private static readonly HashSet<int> SpellAbilityIds = [];

        /// <summary>Instance ids of undying elites that already cheated death once.</summary>
        private static readonly HashSet<int> RisenIds = [];

        /// <summary>Instance ids of summoners that used up their calls. A later blow must not engage them afresh.</summary>
        private static readonly HashSet<int> SpentSummonerIds = [];

        /// <summary>How often each source rolled for each proc, see <see cref="RollsProc"/>.</summary>
        private static readonly Dictionary<string, int> ProcRolls = new(StringComparer.Ordinal);

#if DEBUG
        /// <summary>The last hit the damage hook handled, as "attacker>defender weapon factor". For the test commands.</summary>
        internal static string LastHit { get; private set; } = "none";

        internal static int EngagedCount => Engaged.Count;

        /// <summary>The last hits of elites with a proc as "weapon:proc:queued", newest last. For the test commands.</summary>
        internal static readonly List<string> EliteHitLog = [];

        /// <summary>The last procs that ran as "source>target:proc:what it did", newest last. For the test commands.</summary>
        internal static readonly List<string> ProcLog = [];
#endif

        /// <summary>Runs the hit effects queued last frame and lets engaged elites act.</summary>
        internal static void Update()
        {
            TickEngaged();
            for (int i = TimedEffects.Count - 1; i >= 0; i--)
            {
                if (Time.time >= TimedEffects[i].At)
                {
                    PendingEffects.Add(TimedEffects[i].Effect);
                    TimedEffects.RemoveAt(i);
                }
            }
            if (_rush != null && Time.time >= _rushUntil)
            {
                EndRush();
            }
            if (PendingEffects.Count == 0)
            {
                return;
            }

            Action[] effects = [.. PendingEffects];
            PendingEffects.Clear();
            foreach (Action effect in effects)
            {
                effect();
            }
        }

        internal static void Clear()
        {
            Engaged.Clear();
            RisenIds.Clear();
            SpentSummonerIds.Clear();
            ProcRolls.Clear();
            TimedEffects.Clear();
            Blighted.Clear();
            RebirthReady.Clear();
            // The modifier belongs to the body of the run before.
            _rush = null;
        }

        /// <summary>Runs an effect next frame, outside the damage funnel.</summary>
        internal static void Later(Action effect)
        {
            PendingEffects.Add(effect);
        }

        internal static void OnHit(HealthChange change, Health defenderHealth, ref HealthChange.HealthChangeCalc result)
        {
            try
            {
                if (result.ResultingDamage >= 0 || defenderHealth == null)
                {
                    return;
                }

                Actor? defender = defenderHealth.OwnerEntity != null ? defenderHealth.OwnerEntity.TryCast<Actor>() : null;
                // Before the ability check: a teammate's blow reaches the machine that owns the creature without one.
                if (defender != null && CoopAccess.IsWorldAuthority)
                {
                    Engage(defender);
                }

                // Only a hit of an ability carries this, damage over time does not. A proc's own spell has no action
                // and must not proc again. The swing itself does not read the scaled base damage, so it is scaled here.
                ABI_InstanceInfo? info = change.AbiInfo;
                if (info == null || (info.RelatedAction == null && info.Ability != null && SpellAbilityIds.Contains(info.Ability.GetInstanceID())))
                {
                    return;
                }

                Actor? attacker = change.Source != null ? change.Source.TryCast<Actor>() : null;
                if (attacker == null || defender == null || attacker == defender || InBrawl(attacker) || InBrawl(defender))
                {
                    return;
                }
                if (CoopAccess.IsWorldAuthority)
                {
                    Engage(attacker);
                }

                Item? weapon = info.RelatedAction != null ? info.RelatedAction.SourceItem : null;
                ItemAffix? weaponAffix = weapon != null && RarityItems.TryGetAffix(weapon.ReadableId, out ItemAffix found) ? found : null;
                float enraged = IsEnraged(attacker) ? EnragedFactor : 1f;
                float slaying = weaponAffix is { Bonus: Affixes.Bane } bane && Rarities.TryGetElite(defender, out _) ? 1f + bane.BonusAmount / 100f : 1f;
                float ruin = weaponAffix is { Bonus: Affixes.CritDamage } crit && change.WasCrit ? 1f + crit.BonusAmount / 100f : 1f;
                float execution = weaponAffix is { Bonus: Affixes.Execution } executes
                    && defenderHealth.CurHealth * 100 < defenderHealth.MaxHealth * Affixes.ExecutionBelow ? 1f + executes.BonusAmount / 100f : 1f;
                float wrath = 1f + RarityItems.CursePower(attacker, Affixes.Wrath) / 100f;
                float hunted = Rarities.TryGetElite(attacker, out _) && RarityItems.Wears(defender, Affixes.Hunted) ? HuntedFactor : 1f;
                float fragile = RarityItems.Wears(defender, Affixes.Fragile) ? FragileFactor : 1f;
                LogFactor(attacker, defender, Affixes.Enraged, enraged);
                LogFactor(attacker, defender, Affixes.Bane, slaying);
                LogFactor(attacker, defender, Affixes.CritDamage, ruin);
                LogFactor(attacker, defender, Affixes.Execution, execution);
                LogFactor(attacker, defender, Affixes.Wrath, wrath);
                LogFactor(attacker, defender, Affixes.Hunted, hunted);
                LogFactor(attacker, defender, Affixes.Fragile, fragile);
                float factor = (weaponAffix?.Power ?? 1f) * enraged * slaying * ruin * execution * wrath * hunted * fragile;
#if DEBUG
                LastHit = attacker.name + ">" + defender.name + " " + (weapon != null ? weapon.ReadableId : "-") + " " + factor.ToString("0.##", CultureInfo.InvariantCulture);
#endif
                if (factor != 1f)
                {
                    result.ResultingDamage = -Math.Max(1, (int)MathF.Round(-result.ResultingDamage * factor));
                    // Co-op reports a client's blow on a creature by this figure, and the host applies it without the weapon.
                    change._potentialChange = (int)MathF.Round(change._potentialChange * factor);
                }

                int dealt = -result.ResultingDamage;
                if (weaponAffix is { } wielded)
                {
                    QueueProc(attacker, defender, wielded.Proc, wielded.Curse == Affixes.Overload ? 1f : Affixes.ItemProcChance(wielded.Rarity));
                    if (wielded.Bonus == Affixes.Leech)
                    {
                        QueueHeal(attacker, Share(dealt, wielded.BonusAmount / 100f), Affixes.Leech);
                    }
                    if (wielded.Curse == Affixes.Echo && RollsProc(attacker, Affixes.Echo, Affixes.CurseAmount(Affixes.Echo, wielded.Rarity) / 100f))
                    {
                        QueueEcho(attacker, defender, dealt);
                    }
                    else if (wielded.Curse == Affixes.Storm)
                    {
                        QueueStorm(attacker, defender, Share(dealt, Affixes.CurseAmount(Affixes.Storm, wielded.Rarity) / 100f));
                    }
                }
                if (RarityItems.Wears(attacker, Affixes.Bloodprice))
                {
                    QueueBloodprice(attacker);
                }
                if (Rarities.TryGetElite(attacker, out EnemyAffix elite))
                {
                    bool queued = QueueProc(attacker, defender, elite.Proc, elite.ProcChance);
                    if (elite.Special == Affixes.Vampiric)
                    {
                        QueueHeal(attacker, Share(dealt, VampiricShare), Affixes.Vampiric);
                    }
                    else if (elite.Special == Affixes.Jailer)
                    {
                        QueueProc(attacker, defender, Affixes.JailerSpell, Affixes.ProcChance);
                    }
                    else if (elite.Special is Affixes.Exhausting or Affixes.Siphoning or Affixes.Blighting && defender == Core.Player)
                    {
                        Drain(defender, elite.Special, Affixes.SpecialAmount(elite.Special, elite.Rarity));
                    }
#if DEBUG
                    if (elite.Proc != "")
                    {
                        EliteHitLog.Add((weapon != null ? weapon.ReadableId : "-") + ":" + elite.Proc + ":" + (queued ? 1 : 0));
                        if (EliteHitLog.Count > 12)
                        {
                            EliteHitLog.RemoveAt(0);
                        }
                    }
#endif
                }

                RarityItems.GearEffects attackerGear = RarityItems.GearOf(attacker);
                if (attackerGear.SetLeech > 0)
                {
                    QueueHeal(attacker, Share(dealt, attackerGear.SetLeech / 100f), Affixes.Leech);
                }
                foreach (ItemAffix worn in attackerGear.Armour.Where(worn => worn.OnAttack))
                {
                    QueueProc(attacker, defender, worn.Proc, Affixes.ItemProcChance(worn.Rarity));
                }

                bool hitEliteRolled = Rarities.TryGetElite(defender, out EnemyAffix hitElite);
                int thorns = hitEliteRolled && hitElite.Special == Affixes.Thorns ? Share(dealt, EliteThornsShare) : 0;
                if (hitEliteRolled && hitElite.Special == Affixes.Plaguebearer)
                {
                    QueueProc(defender, attacker, Affixes.Poison, PlagueChance);
                }
                RarityItems.GearEffects gear = RarityItems.GearOf(defender);
                thorns += gear.SetThorns > 0 ? Share(dealt, gear.SetThorns / 100f) : 0;
                foreach (ItemAffix armourAffix in gear.Armour)
                {
                    QueueProc(defender, attacker, armourAffix.OnAttack ? "" : armourAffix.Proc, Affixes.ItemProcChance(armourAffix.Rarity));
                    thorns += armourAffix.Bonus == Affixes.Thorns ? Share(dealt, armourAffix.BonusAmount / 100f) : 0;
                }
                if (thorns > 0)
                {
                    QueueThorns(defender, attacker, thorns);
                }

                Actor? player = Core.Player;
                Actor? opponent = player == null ? null : attacker == player ? defender : defender == player ? attacker : null;
                if (opponent != null && Rarities.TryGetElite(opponent, out EnemyAffix shown))
                {
                    EliteLabels.OnFought(opponent, shown);
                }
            }
            catch (Exception e)
            {
                MelonLogger.Error("[Rando rarities] damage postfix failed: " + e);
            }
        }

        /// <summary>
        /// An undying elite survives its first killing blow with one health and heals. Only where its health is decided,
        /// which also sees a co-op teammate's blow.
        /// </summary>
        internal static void CheatDeath(Health defenderHealth, ref HealthChange.HealthChangeCalc result)
        {
            try
            {
                Actor? elite = defenderHealth != null && defenderHealth.OwnerEntity != null ? defenderHealth.OwnerEntity.TryCast<Actor>() : null;
                if (elite == null || defenderHealth.CurHealth + result.ResultingDamage > 0 || !Rarities.TryGetElite(elite, out EnemyAffix affix)
                    || affix.Special != Affixes.Undying || !OwnsHealth(elite) || InBrawl(elite) || !RisenIds.Add(elite.GetInstanceID()))
                {
                    return;
                }

                result.ResultingDamage = 1 - defenderHealth.CurHealth;
                QueueHeal(elite, Share(defenderHealth.MaxHealth, UndyingHealShare), Affixes.Undying);
            }
            catch (Exception e)
            {
                MelonLogger.Error("[Rando rarities] undying check failed: " + e);
            }
        }

        /// <summary>
        /// A player wearing a phoenix or second wind item survives a killing blow with one health and heals, then waits out the
        /// cooldown. Only on the player's own machine.
        /// </summary>
        internal static void Rebirth(Health defenderHealth, ref HealthChange.HealthChangeCalc result)
        {
            try
            {
                Actor? player = Core.Player;
                if (player == null || defenderHealth == null || defenderHealth != player.GetHealth() || defenderHealth.CurHealth + result.ResultingDamage > 0
                    || InBrawl(player) || Time.time < RebirthReady.GetValueOrDefault(player.GetInstanceID()))
                {
                    return;
                }

                int percent = Math.Max(RarityItems.CursePower(player, Affixes.Phoenix), RarityItems.WornBonus(player, Affixes.SecondWind));
                if (percent <= 0)
                {
                    return;
                }
                RebirthReady[player.GetInstanceID()] = Time.time + Affixes.RebirthCooldown;
                result.ResultingDamage = 1 - defenderHealth.CurHealth;
                QueueHeal(player, Share(defenderHealth.MaxHealth, percent / 100f), Affixes.Phoenix);
            }
            catch (Exception e)
            {
                MelonLogger.Error("[Rando rarities] rebirth failed: " + e);
            }
        }

        /// <summary>Healing a barren item's wearer or a blighted body receives is weaker. Runs where the heal is decided.</summary>
        internal static void OnHeal(Health health, ref HealthChange.HealthChangeCalc result)
        {
            try
            {
                Actor? actor = result.ResultingDamage > 0 && health != null && health.OwnerEntity != null ? health.OwnerEntity.TryCast<Actor>() : null;
                if (actor == null)
                {
                    return;
                }

                int weaker = RarityItems.Wears(actor, Affixes.Barren) ? Affixes.PriceAmount(Affixes.Barren) : 0;
                if (Blighted.TryGetValue(actor.GetInstanceID(), out (float Until, int Percent) blight) && Time.time < blight.Until)
                {
                    weaker = Math.Max(weaker, blight.Percent);
                }
                if (weaker > 0)
                {
                    result.ResultingDamage = Math.Max(1, result.ResultingDamage * (100 - weaker) / 100);
                    LogProc(actor.name + ">" + actor.name + ":weaker_heal:" + weaker);
                }
            }
            catch (Exception e)
            {
                MelonLogger.Error("[Rando rarities] heal postfix failed: " + e);
            }
        }

        /// <summary>A kill by the player: a feasting weapon heals, a reaper weapon heals and speeds the player up for a while.</summary>
        internal static void OnPlayerKilled()
        {
            try
            {
                Actor? player = Core.Player;
                Health? health = player != null ? player.GetHealth() : null;
                if (player == null || health == null || health.IsDead)
                {
                    return;
                }

                int percent = RarityItems.WornWeaponBonus(player, Affixes.Feasting) + RarityItems.CursePower(player, Affixes.Reaper);
                if (percent > 0)
                {
                    QueueHeal(player, Share(health.MaxHealth, percent / 100f), Affixes.Feasting);
                }
                if (RarityItems.Wears(player, Affixes.Reaper))
                {
                    _rushUntil = Time.time + Affixes.ReaperSeconds;
                    _rush ??= MoveSpeed(player).CreateModifier(Affixes.ReaperSpeed / 100f, ModifiableFloat.Mode.Add);
                    LogProc(player.name + ">" + player.name + ":" + Affixes.Reaper + ":" + Affixes.ReaperSpeed);
                }
            }
            catch (Exception e)
            {
                MelonLogger.Error("[Rando rarities] kill effects failed: " + e);
            }
        }

        private static GenericStat MoveSpeed(Actor actor)
        {
            return actor.GetStats().GetGenericStat(GlobalStatsSettings.GetStatContainer().MoveSpeedStat);
        }

        private static void EndRush()
        {
            Actor? player = Core.Player;
            if (player != null && _rush != null)
            {
                MoveSpeed(player).RemoveModifier(_rush);
            }
            _rush = null;
        }

        /// <summary>An exhausting elite's hit drains stamina, a siphoning one's flow, and a blighting one's weakens the target's healing for a while.</summary>
        private static void Drain(Actor target, string special, int amount)
        {
            if (special == Affixes.Blighting)
            {
                Blighted[target.GetInstanceID()] = (Time.time + Affixes.BlightSeconds, amount);
                LogProc(target.name + ">" + target.name + ":" + special + ":" + amount);
                return;
            }

            PendingEffects.Add(() =>
            {
                if (!target)
                {
                    return;
                }
                if (special == Affixes.Exhausting)
                {
                    target.GetStaminaController().ChangeStamina(-amount, StaminaController.ChangeType.Undefined);
                }
                else
                {
                    // Flow damage only fills an overflow, so the drain is a plain change.
                    target.GetFlowBehaviour().ChangeFlow(new FlowDeltaArgs(-amount, EFlowChangeType.Custom, null, false));
                }
                LogProc(target.name + ">" + target.name + ":" + special + ":" + amount);
            });
        }

        /// <summary>
        /// The hit strikes the target again a moment later, as the attacker's damage, so a kill by it gives experience. Pure
        /// damage repeats the figure dealt after defences, and it has no ability, so it echoes no further.
        /// </summary>
        private static void QueueEcho(Actor attacker, Actor defender, int damage)
        {
            if (!ProcRunsHere(attacker, defender))
            {
                return;
            }
            TimedEffects.Add((Time.time + EchoDelay, () =>
            {
                Health? health = defender ? defender.GetHealth() : null;
                if (attacker && health != null && !health.IsDead && DamageAccess.TryGetPureDamageType(out DamageStatDesc? pure)
                    && DamageAccess.TryApplyDamage(defender, damage, pure, attacker))
                {
                    LogProc(attacker.name + ">" + defender.name + ":" + Affixes.Echo + ":" + damage);
                }
            }));
        }

        /// <summary>The hit arcs to the nearest enemies of the attacker around its target, as the attacker's damage.</summary>
        private static void QueueStorm(Actor attacker, Actor defender, int damage)
        {
            if (!ProcRunsHere(attacker, defender))
            {
                return;
            }
            PendingEffects.Add(() =>
            {
                if (!attacker || !defender || !DamageAccess.TryGetPureDamageType(out DamageStatDesc? pure))
                {
                    return;
                }

                Vector2 at = defender.GetCenterPosition();
                foreach (Actor target in StormTargets(attacker, defender).Take(Affixes.StormTargets))
                {
                    if (DamageAccess.TryApplyDamage(target, damage, pure, attacker))
                    {
                        LogProc(attacker.name + ">" + target.name + ":" + Affixes.Storm + ":" + damage);
                    }
                }
            });
        }

        /// <summary>The living enemies of the attacker within storm range of its target, nearest first.</summary>
        internal static List<Actor> StormTargets(Actor attacker, Actor defender)
        {
            EntityGameHandler? entities = EntityGameHandler.TryGet();
            if (entities == null)
            {
                return [];
            }

            // The loaded actors by guid. A physics search of the area misses creatures whose colliders sit on other layers.
            Vector2 at = defender.GetCenterPosition();
            AlignmentArgs args = new(attacker);
            List<Actor> targets = [];
            foreach (Actor actor in entities._entityGuidDictionary.Values)
            {
                Health? health = actor != null ? actor.GetHealth() : null;
                if (actor != null && health != null && !health.IsDead && actor != attacker && actor != defender
                    && Vector2.Distance(actor.GetCenterPosition(), at) <= Affixes.StormRange && !CoopAccess.IsRemotePlayer(actor) && !InBrawl(actor)
                    && actor.Alignment.CheckAlignment(args.Cast<IAlignmentArgs>(), AlignmentState.Enemy))
                {
                    targets.Add(actor);
                }
            }
            return [.. targets.OrderBy(target => Vector2.Distance(target.GetCenterPosition(), at))];
        }

#if DEBUG
        /// <summary>What the storm search sees around an actor: the actors in range, whether each is an enemy, and the ones it keeps. For the test commands.</summary>
        internal static string DescribeStorm(Actor attacker, Actor defender)
        {
            List<Actor> targets = StormTargets(attacker, defender);
            List<string> near = [];
            AlignmentArgs args = new(attacker);
            foreach (Actor actor in EntityGameHandler.TryGet()._entityGuidDictionary.Values)
            {
                if (actor != null && actor != defender && Vector2.Distance(actor.GetCenterPosition(), defender.GetCenterPosition()) <= Affixes.StormRange)
                {
                    near.Add(actor.name + ":" + actor.Alignment.CheckAlignment(args.Cast<IAlignmentArgs>(), AlignmentState.Enemy));
                }
            }
            return "near=" + string.Join("+", near) + " targets=" + string.Join("+", targets.Select(target => target.name));
        }
#endif

        /// <summary>A bloodprice item takes a share of its wearer's health for each hit dealt, never the last point.</summary>
        private static void QueueBloodprice(Actor attacker)
        {
            if (!OwnsHealth(attacker))
            {
                return;
            }
            PendingEffects.Add(() =>
            {
                Health? health = attacker ? attacker.GetHealth() : null;
                int amount = health != null ? Math.Min(Share(health.MaxHealth, Affixes.PriceAmount(Affixes.Bloodprice) / 100f), health.CurHealth - 1) : 0;
                if (amount > 0 && DamageAccess.TryGetPureDamageType(out DamageStatDesc? pure) && DamageAccess.TryApplyDamage(attacker, amount, pure))
                {
                    LogProc(attacker.name + ">" + attacker.name + ":" + Affixes.Bloodprice + ":" + amount);
                }
            });
        }

        /// <summary>A brood elite releases a pack at the nearest player when it dies. Only on the world's owner, so the pack exists once.</summary>
        internal static void Hatch(Actor elite)
        {
            if (!CoopAccess.IsWorldAuthority)
            {
                return;
            }

            string spell = Affixes.SummonSpell(elite.GetGuidComponent().GuidString);
            Vector2 at = elite.GetCenterPosition();
            Later(() =>
            {
                Actor? target = NearestPlayer(at, SummonRange);
                if (elite && target != null)
                {
                    RunProc(elite, target, spell);
                }
            });
        }

        private static bool IsEnraged(Actor actor)
        {
            Health? health = actor.GetHealth();
            return health != null && health.CurHealth < health.MaxHealth * EnragedBelow
                && Rarities.TryGetElite(actor, out EnemyAffix affix) && affix.Special == Affixes.Enraged;
        }

        private static bool InBrawl(Actor actor)
        {
            return actor.CustomStats != null && actor.CustomStats.IsInBrawl;
        }

        /// <summary>
        /// Whether this machine decides the actor's health: the local player's own, or anything but a teammate's body on
        /// the machine that owns the world. Heals and thorns carry no source, so co-op never reports them.
        /// </summary>
        private static bool OwnsHealth(Actor actor)
        {
            return actor == Core.Player || (CoopAccess.IsWorldAuthority && !CoopAccess.IsRemotePlayer(actor));
        }

        /// <summary>
        /// Whether a proc runs here. Its damage counts as the source's, which co-op reports from a client, so it runs where
        /// either side is the local player, and on the world's owner when no teammate's body takes part.
        /// </summary>
        private static bool ProcRunsHere(Actor source, Actor target)
        {
            return source == Core.Player || target == Core.Player
                || (CoopAccess.IsWorldAuthority && !CoopAccess.IsRemotePlayer(source) && !CoopAccess.IsRemotePlayer(target));
        }

        private static bool QueueProc(Actor source, Actor target, string proc, float chance)
        {
            if (proc == "" || !ProcRunsHere(source, target) || !RollsProc(source, proc, chance))
            {
                return false;
            }
            PendingEffects.Add(() =>
            {
                if (source && target)
                {
                    RunProc(source, target, proc);
                }
            });
            return true;
        }

        /// <summary>
        /// A proc roll from the run's seed, the source and how often it rolled for this proc, the same on every machine and
        /// every replay. Only one machine rolls for a hit, see <see cref="ProcRunsHere"/>.
        /// </summary>
        private static bool RollsProc(Actor source, string proc, float chance)
        {
            if (chance >= 1f)
            {
                return true;
            }

            // The local player's guid is made anew each session, so its rolls go by a fixed name.
            GuidComponent? guid = source == Core.Player ? null : source.GetGuidComponent();
            string key = (source == Core.Player ? "player" : guid != null ? guid.GuidString : source.name) + ":" + proc;
            int rolls = ProcRolls.GetValueOrDefault(key);
            ProcRolls[key] = rolls + 1;
            return new SeededRandom((Rarities.Seed ?? 0) ^ Generator.Fnv(key + ":" + rolls)).Next(1000) < chance * 1000f;
        }

        private static void QueueHeal(Actor actor, int amount, string kind)
        {
            if (!OwnsHealth(actor))
            {
                return;
            }
            PendingEffects.Add(() =>
            {
                if (actor && DamageAccess.TryHeal(actor, amount))
                {
                    LogProc(actor.name + ">" + actor.name + ":" + kind + ":" + amount);
                }
            });
        }

        /// <summary>
        /// Pure damage back at the attacker. Without a source the game adds no offensive stats to the figure,
        /// so a kill by thorns gives no kill credit.
        /// </summary>
        private static void QueueThorns(Actor source, Actor attacker, int amount)
        {
            if (!OwnsHealth(attacker))
            {
                return;
            }
            PendingEffects.Add(() =>
            {
                if (attacker && DamageAccess.TryGetPureDamageType(out DamageStatDesc? pure) && DamageAccess.TryApplyDamage(attacker, amount, pure))
                {
                    LogProc((source ? source.name : "-") + ">" + attacker.name + ":" + Affixes.Thorns + ":" + amount);
                }
            });
        }

        /// <summary>Notes a volley in the proc log.</summary>
        [Conditional("DEBUG")]
        internal static void LogVolley(Entity owner)
        {
            LogProc(owner.name + ">-:" + Affixes.Volley + ":2");
        }

        /// <summary>A share of some damage, at least one point.</summary>
        private static int Share(int damage, float share)
        {
            return Math.Max(1, (int)MathF.Round(damage * share));
        }

        /// <summary>A hit's extra damage factor of one kind, if any, as "attacker>defender:kind:factor".</summary>
        [Conditional("DEBUG")]
        private static void LogFactor(Actor attacker, Actor defender, string kind, float factor)
        {
            if (factor != 1f)
            {
                LogProc(attacker.name + ">" + defender.name + ":" + kind + ":" + factor.ToString(CultureInfo.InvariantCulture));
            }
        }

        [Conditional("DEBUG")]
        private static void LogProc(string entry)
        {
#if DEBUG
            ProcLog.Add(entry);
            if (ProcLog.Count > 30)
            {
                ProcLog.RemoveAt(0);
            }
#endif
        }

        /// <summary>
        /// A summoner or regenerating elite starts acting with the first blow it takes or deals, a summoner calling its first
        /// pack at once. Called only where the creatures' health is decided, so summons and heals exist once in co-op.
        /// </summary>
        private static void Engage(Actor elite)
        {
            if (!Rarities.TryGetElite(elite, out EnemyAffix affix) || affix.Special is not (Affixes.Summoner or Affixes.Regenerating)
                || InBrawl(elite) || SpentSummonerIds.Contains(elite.GetInstanceID()) || Engaged.Any(engaged => engaged.Actor == elite))
            {
                return;
            }

            Engaged.Add(affix.Special == Affixes.Summoner
                ? new Engagement(elite, affix.Special, Time.time, Affixes.SummonCasts(affix.Rarity), Affixes.SummonInterval(affix.Rarity))
                : new Engagement(elite, affix.Special, Time.time + 1f, -1, 1f));
        }

        /// <summary>The living player body nearest to a point within a range, the local one or a teammate's.</summary>
        private static Actor? NearestPlayer(Vector2 at, float range)
        {
            Actor? nearest = null;
            float best = range;
            CoopAccess.GetPlayers(PlayerBuffer);
            foreach (CoopPlayer player in PlayerBuffer)
            {
                Health? health = CoopAccess.TryGetPlayerActor(player.Id, out Actor? body) ? body.GetHealth() : null;
                float distance = health != null && !health.IsDead ? Vector2.Distance(body!.GetCenterPosition(), at) : float.MaxValue;
                if (distance < best)
                {
                    nearest = body;
                    best = distance;
                }
            }
            return nearest;
        }

        /// <summary>Summoners call helpers and regenerating elites heal, until they die or unload.</summary>
        private static void TickEngaged()
        {
            for (int i = Engaged.Count - 1; i >= 0; i--)
            {
                Engagement engaged = Engaged[i];
                Health? health = engaged.Actor ? engaged.Actor.GetHealth() : null;
                if (health == null || health.IsDead || engaged.SummonsLeft == 0)
                {
                    if (engaged.SummonsLeft == 0 && engaged.Actor)
                    {
                        SpentSummonerIds.Add(engaged.Actor.GetInstanceID());
                    }
                    Engaged.RemoveAt(i);
                    continue;
                }
                if (Time.time < engaged.Next)
                {
                    continue;
                }

                Actor actor = engaged.Actor;
                Engaged[i] = engaged with { Next = Time.time + engaged.Interval };
                if (engaged.Special == Affixes.Summoner)
                {
                    Actor? target = NearestPlayer(actor.GetCenterPosition(), SummonRange);
                    if (target != null)
                    {
                        Engaged[i] = Engaged[i] with { SummonsLeft = engaged.SummonsLeft - 1 };
                        RunProc(actor, target, Affixes.SummonSpell(actor.GetGuidComponent().GuidString));
                    }
                    continue;
                }

                if (health.CurHealth < health.MaxHealth)
                {
                    QueueHeal(actor, Share(health.MaxHealth, RegenShare), Affixes.Regenerating);
                }
            }
        }

        internal static void RunProc(Actor source, Actor target, string proc)
        {
            LogProc(source.name + ">" + target.name + ":" + proc + ":" + (proc is Affixes.Poison or Affixes.Bleed ? "status"
                : GetSpellEffect(proc) is { Ability: not null } ? "ability" : GetSpellEffect(proc).Effect != null ? "effect" : "nothing"));
            try
            {
                switch (proc)
                {
                    // On the source's behalf: its ticks count as the source's damage, for kill credit and the co-op report.
                    case Affixes.Poison:
                        if (StatusEffectAccess.TryGet(StatusEffectGuids.Other.Poison, out StatusEffect? poison))
                        {
                            StatusEffectAccess.TryApplyFrom(target, poison, source);
                        }
                        break;
                    case Affixes.Bleed:
                        Health? health = target.GetHealth();
                        if (health != null)
                        {
                            StatusEffectAccess.TryApplyBleedingFrom(target, Math.Max(1, health.MaxHealth / 10), source);
                        }
                        break;
                    default:
                        (ABI_Ability? ability, StatusEffect? effect) = GetSpellEffect(proc);
                        if (ability != null)
                        {
                            Vector2 from = source.GetCenterPosition();
                            Vector2 to = target.GetCenterPosition();
                            ability.SpawnAbility(source, from, to, (to - from).normalized, null, null, target, null);
                        }
                        else if (effect != null)
                        {
                            StatusEffectAccess.TryApply(source, effect);
                        }
                        break;
                }
            }
            catch (Exception e)
            {
                MelonLogger.Error("[Rando rarities] proc " + proc + " failed: " + e);
            }
        }

        /// <summary>
        /// What casting a spell item does, read off its action prefab and the combo steps behind it. An ability
        /// wins over an effect, so a spell with both hits the target.
        /// </summary>
        internal static (ABI_Ability? Ability, StatusEffect? Effect) GetSpellEffect(string spellId)
        {
            if (SpellEffects.TryGetValue(spellId, out (ABI_Ability? Ability, StatusEffect? Effect) known))
            {
                return known;
            }

            ABI_Ability? ability = null;
            StatusEffect? effect = null;
            SubDatabase_Item? database = ProviderAccess.ItemDatabase;
            Item? spell = database != null ? database.GetItemByReadableId(spellId) : null;
            for (int i = 0; spell != null && i < spell._itemBehaviours.Count; i++)
            {
                ItemBhvr_ActorAction_FromPrefab? action = spell._itemBehaviours[i].TryCast<ItemBhvr_ActorAction_FromPrefab>();
                AA_ABase? prefab = action != null ? action._actionPrefab : null;
                for (int step = 0; prefab != null && step < MaxComboSteps; step++)
                {
                    ability ??= FindAbility(prefab);
                    effect ??= prefab.GetComponentsInChildren<AA_Trigger_StatusEffect>(true)
                        .Select(trigger => trigger._statusEffect).FirstOrDefault(found => found != null);
                    AA_Atk_BhvrChanges? changes = prefab.GetComponent<AA_Atk_BhvrChanges>();
                    prefab = changes != null && changes._hasCombo ? changes._comboPrefab : null;
                }
            }

            if (ability != null)
            {
                SpellAbilityIds.Add(ability.GetInstanceID());
            }
            SpellEffects[spellId] = (ability, effect);
            return (ability, effect);
        }

        /// <summary>The first ability of any component of an action prefab that spawns one.</summary>
        private static ABI_Ability? FindAbility(AA_ABase prefab)
        {
            return prefab.GetComponentsInChildren<AA_Trigger_Ability>(true)
                    .Select(trigger => FirstAbility(trigger._chargeLevels)).FirstOrDefault(found => found != null)
                ?? prefab.GetComponentsInChildren<AA_Trigger_AbilityOnTarget>(true)
                    .Select(trigger => FirstAbility(trigger._chargeLevels)).FirstOrDefault(found => found != null)
                ?? prefab.GetComponentsInChildren<AA_Trigger_AimedAbility>(true)
                    .Select(trigger => trigger._ability).FirstOrDefault(found => found != null)
                ?? prefab.GetComponentsInChildren<AA_Trigger_RandAbility>(true)
                    .Select(trigger => trigger._chargeLevels != null && trigger._chargeLevels.Count > 0
                        ? FirstAbility(trigger._chargeLevels[0].Abilities) : null).FirstOrDefault(found => found != null)
                ?? prefab.GetComponentsInChildren<AA_Trigger_FixPositions>(true)
                    .Select(trigger => trigger._ability).FirstOrDefault(found => found != null)
                ?? prefab.GetComponentsInChildren<AA_Atk_Channel_AbilitySpawn>(true)
                    .Select(trigger => trigger._ability).FirstOrDefault(found => found != null)
                ?? prefab.GetComponentsInChildren<AA_Atk_Channel_TimeSpawnAbility>(true)
                    .Select(trigger => trigger._ability).FirstOrDefault(found => found != null);
        }

        private static ABI_Ability? FirstAbility(Il2CppCollections.List<ABI_Ability>? chargeLevels)
        {
            return chargeLevels != null && chargeLevels.Count > 0 && chargeLevels[0] != null ? chargeLevels[0] : null;
        }

        /// <summary>
        /// A summoner or regenerating elite the player fought, acting every <c>Interval</c> seconds. <c>SummonsLeft</c> is -1
        /// for a regenerating one.
        /// </summary>
        private readonly record struct Engagement(Actor Actor, string Special, float Next, int SummonsLeft, float Interval);
    }
}
