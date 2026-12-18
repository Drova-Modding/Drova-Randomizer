using DrovaRandomizer.Data;
using DrovaRandomizer.Systems.Generation;
using DrovaRandomizer.Systems.Run;
using Drova_Modding_API.Access;
using Drova_Modding_API.GlobalFields;
using Drova_Modding_API.Systems.Networking;
using Drova_Modding_API.Systems.Spawning.Templates;
using Il2Cpp;
using Il2CppDrova;
using Il2CppDrova.InventorySystem;
using Il2CppDrova.Items;
using Il2CppDrova.StatusEffects;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Random = System.Random;

namespace DrovaRandomizer.Systems.World
{
    /// <summary>Springs the traps the traps option mixes into the loot, on the player who checked the location.</summary>
    internal sealed class Traps : IRandoSystem
    {
        private const ushort MessageId = 181;

        private const string Ambush = "trap_ambush";
        private const string Poison = "trap_poison";
        private const string Gold = "misc_currency";

        private const int MinAmbushers = 2;
        private const int MaxAmbushers = 3;
        private const float AmbushDistance = 120f;
        private const int AmbushMaxTier = 1;

        private const int PoisonStacks = 3;

        /// <summary>A thief takes this share of the coins carried, in percent.</summary>
        private const int ThiefPercent = 30;

        /// <summary>How far a thief runs before it stops.</summary>
        private const float EscapeDistance = 1500f;

        private static readonly string[] AmbushPrefabs =
            [.. MonsterTable.Spawners.Where(spawner => spawner.Tier <= AmbushMaxTier).Select(spawner => spawner.Prefab).Distinct()];

        /// <summary>Kept loaded, since a spawned creature's art goes with its prefab's handle.</summary>
        private static readonly Dictionary<string, AsyncOperationHandle<GameObject>> Loads = new(StringComparer.Ordinal);

        /// <summary>Ambushes waiting for their creatures to load: where, and whether it is this machine's player.</summary>
        private static readonly Queue<(Vector2 At, bool Here)> Pending = new();

        private static readonly Random Roll = new();

        /// <summary>The creature the next ambush brings, until it is spawned.</summary>
        private static string? _ambushPrefab;

        /// <summary>Creatures ambushes have spawned on this machine. For tests.</summary>
        internal static int Ambushers { get; private set; }

        /// <summary>A client's ambush or thief. Only the host spawns, and the co-op mod builds its spawns for everyone.</summary>
        private struct SpawnRequest : INetMessage
        {
            public string Run;
            public float X;
            public float Y;

            /// <summary>The coins a thief carries off. Zero for an ambush.</summary>
            public int Coins;

            public void Write(INetWriter w)
            {
                w.Put(Run);
                w.Put(X);
                w.Put(Y);
                w.Put(Coins);
            }

            public void Read(INetReader r)
            {
                Run = r.GetString();
                X = r.GetFloat();
                Y = r.GetFloat();
                Coins = r.GetInt();
            }
        }

        void IRandoSystem.Initialize(HarmonyLib.Harmony harmony)
        {
            NetworkAccess.RegisterWithId<SpawnRequest>(MessageId, OnSpawnRequest);
        }

        void IRandoSystem.Configure(RandoSeed? seed)
        {
            if (seed == null)
            {
                Pending.Clear();
            }
        }

        void IRandoSystem.Update()
        {
            if (Pending.Count == 0)
            {
                return;
            }
            _ambushPrefab ??= AmbushPrefabs[Roll.Next(AmbushPrefabs.Length)];
            if (!Loads.TryGetValue(_ambushPrefab, out AsyncOperationHandle<GameObject> load))
            {
                Loads[_ambushPrefab] = load = Addressables.LoadAssetAsync<GameObject>(_ambushPrefab);
            }
            if (!load.IsDone)
            {
                return;
            }

            string prefabGuid = _ambushPrefab;
            _ambushPrefab = null;
            (Vector2 at, bool here) = Pending.Dequeue();
            GameObject? prefab = load.Status == AsyncOperationStatus.Succeeded ? load.Result : null;
            int spawned = 0;
            int count = Roll.Next(MinAmbushers, MaxAmbushers + 1);
            for (int i = 0; i < count && prefab != null; i++)
            {
                spawned += ActorSpawnAccess.TrySpawn(prefab, Around(at), out _, prefabGuid) ? 1 : 0;
            }
            Ambushers += spawned;
            if (spawned > 0)
            {
                MelonLogger.Msg("[Rando trap] an ambush of " + spawned + " '" + prefabGuid + "'.");
                return;
            }
            MelonLogger.Warning("[Rando trap] the ambush of '" + prefabGuid + "' did not spawn.");
            Actor? player = Core.Player;
            if (here && player != null && player)
            {
                ApplyPoison(player);
            }
        }

        /// <summary>Springs a trap on this machine's player.</summary>
        internal static bool TrySpring(Actor player, ItemDef trap)
        {
            if (trap.Id == Poison)
            {
                ApplyPoison(player);
                return true;
            }

            int coins = trap.Id == Ambush ? 0 : Rob(player);
            if (trap.Id != Ambush && coins == 0)
            {
                return true;
            }
            Vector2 at = player.GetCenterPosition();
            if (CoopAccess.IsWorldAuthority)
            {
                Spawn(at, coins, true);
            }
            else
            {
                NetworkAccess.SendToAll(new SpawnRequest { Run = Randomizer.RunKey, X = at.x, Y = at.y, Coins = coins });
            }
            return true;
        }

        private static void OnSpawnRequest(INetPeer peer, SpawnRequest message)
        {
            if (CoopAccess.IsWorldAuthority && Randomizer.Active && message.Run == Randomizer.RunKey)
            {
                Spawn(new Vector2(message.X, message.Y), message.Coins, false);
            }
        }

        /// <summary>Queues an ambush, or sends a thief off with <paramref name="coins"/>.</summary>
        private static void Spawn(Vector2 at, int coins, bool here)
        {
            if (coins <= 0)
            {
                Pending.Enqueue((at, here));
                return;
            }
            float angle = Roll.Next(360) * Mathf.Deg2Rad;
            Vector2 escape = at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * EscapeDistance;
            AstarPath? paths = AstarPath.active;
            if (paths != null)
            {
                escape = paths.GetNearest(escape).position;
            }
            BanditCreator.CreateThiefLazy("Thief", Around(at), escape, Gold, coins);
        }

        /// <summary>A walkable spot <see cref="AmbushDistance"/> from the target, or the target's own if none is near.</summary>
        private static Vector2 Around(Vector2 at)
        {
            float angle = Roll.Next(360) * Mathf.Deg2Rad;
            Vector2 wanted = at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * AmbushDistance;
            AstarPath? paths = AstarPath.active;
            if (paths == null)
            {
                return wanted;
            }
            Vector2 walkable = paths.GetNearest(wanted).position;
            return Vector2.Distance(walkable, wanted) <= AmbushDistance / 2f ? walkable : at;
        }

        private static void ApplyPoison(Actor player)
        {
            if (!StatusEffectAccess.TryGet(StatusEffectGuids.Other.Poison, out StatusEffect? poison)
                || !StatusEffectAccess.TryApply(player, poison, stacks: PoisonStacks))
            {
                MelonLogger.Warning("[Rando trap] could not poison the player.");
            }
        }

        /// <summary>Takes the thief's share of the player's coins and returns it.</summary>
        private static int Rob(Actor player)
        {
            Inventory inventory = player.GetInventory();
            SubDatabase_Item? database = ProviderAccess.ItemDatabase;
            int coins = inventory ? inventory.GetCurrencyFromInventory() : 0;
            int taken = coins * ThiefPercent / 100;
            if (taken <= 0 || database == null)
            {
                ToastAccess.Show("The thief found nothing to take.");
                return 0;
            }
            inventory.RemoveItem(database.GetItemByReadableId(Gold), taken, true);
            ToastAccess.Show("A thief took " + taken + " coins and runs off. Catch the thief!");
            return taken;
        }
    }
}
