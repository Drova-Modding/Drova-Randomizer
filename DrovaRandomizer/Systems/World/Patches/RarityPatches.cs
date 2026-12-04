using Drova_Modding_API;
using Il2CppDrova;
using Il2CppDrova.ABI;
using Il2CppDrova.ActorActions;
using Il2CppDrova.FlowSystem;
using Il2CppDrova.InventorySystem;
using Il2CppDrova.Items.Stats;
using UnityEngine;

namespace DrovaRandomizer.Systems.World.Patches
{
    /// <summary>The actor and damage hooks of <see cref="Rarities"/>.</summary>
    internal static class RarityPatches
    {
        internal static void Apply(HarmonyLib.Harmony harmony)
        {
            // FinishInit runs once per body, after its equip preset set health and attributes.
            Hooking.TryPostfix(harmony, typeof(Actor), "FinishInit", typeof(RarityPatches), nameof(FinishInitPostfix));
            // Every hit of every actor ends here, after armour, and nothing else calls it.
            Hooking.TryPostfix(harmony, typeof(HealthChange), nameof(HealthChange.Intern_CalculateResultingValue),
                typeof(RarityPatches), nameof(CalculatePostfix));
            // The one place a spawned human gets its gear and hands it to its AI.
            Hooking.TryPrefix(harmony, typeof(ActorEquipPreset), nameof(ActorEquipPreset.SetStartupSettings),
                typeof(RarityPatches), nameof(StartupSettingsPrefix));
            Hooking.TryPostfix(harmony, typeof(ActorEquipPreset), nameof(ActorEquipPreset.SetStartupSettings),
                typeof(RarityPatches), nameof(StartupSettingsPostfix));
            // Feeds the weapon tooltip and the spells that scale with the held weapon.
            Hooking.TryPostfix(harmony, typeof(ActionStats), nameof(ActionStats.BaseDamage),
                typeof(RarityPatches), nameof(BaseDamagePostfix));
            // Each frame's passive flow drift toward the resting point. The method that computes it is inlined into this one.
            Hooking.TryPrefix(harmony, typeof(FlowBhvr_PassiveRegeneration), nameof(FlowBhvr_PassiveRegeneration.ManagedUpdate),
                typeof(RarityPatches), nameof(FlowUpdatePrefix));
            Hooking.TryPostfix(harmony, typeof(FlowBhvr_PassiveRegeneration), nameof(FlowBhvr_PassiveRegeneration.ManagedUpdate),
                typeof(RarityPatches), nameof(FlowUpdatePostfix));
            // A bow or sling shot: spawns its projectile once, then takes its ammunition.
            Hooking.TryPrefix(harmony, typeof(AA_Trigger_AimedAbility), nameof(AA_Trigger_AimedAbility.TriggerInternal),
                typeof(RarityPatches), nameof(ShotPrefix));
            Hooking.TryPostfix(harmony, typeof(AA_Trigger_AimedAbility), nameof(AA_Trigger_AimedAbility.TriggerInternal),
                typeof(RarityPatches), nameof(ShotPostfix));
            Hooking.TryPostfix(harmony, typeof(ABI_Ability), nameof(ABI_Ability.SpawnAbility), typeof(RarityPatches), nameof(SpawnAbilityPostfix));
        }

        private static void ShotPrefix(AA_Trigger_AimedAbility __instance)
        {
            RarityItems.OnShotStarting(__instance);
        }

        private static void ShotPostfix()
        {
            RarityItems.OnShotDone();
        }

        private static void SpawnAbilityPostfix(ABI_Ability __instance, Entity owner, Vector2 spawnPos, Vector2 targetPos, Vector2 direction,
            AA_ABase actorAction, Il2CppSystem.Action<ABI_InstanceInfo> changeInstanceInfoCallback, Entity targetActor, ABI_Ability originAbility)
        {
            RarityItems.OnAbilitySpawned(__instance, owner, spawnPos, targetPos, direction, actorAction, changeInstanceInfoCallback, targetActor, originAbility);
        }

        private static void FinishInitPostfix(Actor __instance)
        {
            Rarities.OnActorInitialised(__instance);
        }

        private static void StartupSettingsPrefix(ActorEquipPreset __instance, Actor actor)
        {
            Rarities.OnEquipPresetStarting(__instance, actor);
        }

        private static void StartupSettingsPostfix()
        {
            Rarities.RestoreEquipPreset();
        }

        private static void FlowUpdatePrefix(FlowBhvr_PassiveRegeneration __instance, out float __state)
        {
            __state = __instance._flow != null ? __instance._flow.GetCurrentFlow() : 0f;
        }

        private static void FlowUpdatePostfix(FlowBhvr_PassiveRegeneration __instance, float __state)
        {
            RarityItems.OnFlowUpdated(__instance, __state);
        }

        private static void BaseDamagePostfix(ActionStats __instance, ref float __result)
        {
            RarityItems.OnBaseDamage(__instance, ref __result);
        }

        private static void CalculatePostfix(HealthChange __instance, Health defenderHealth, ref HealthChange.HealthChangeCalc __result)
        {
            EliteCombat.OnHit(__instance, defenderHealth, ref __result);
            EliteCombat.CheatDeath(defenderHealth, ref __result);
            EliteCombat.Rebirth(defenderHealth, ref __result);
            EliteCombat.OnHeal(defenderHealth, ref __result);
        }
    }
}
