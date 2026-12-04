using System.Globalization;
using DrovaRandomizer.Data;
using DrovaRandomizer.Systems.Generation;
using Drova_Modding_API.Access;
using Drova_Modding_API.Systems.Spawning;
using Il2Cpp;
using Il2CppDrova;
using Il2CppDrova.Utilities.LazyLoading;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DrovaRandomizer.Systems.World
{
    /// <summary>
    /// More enemies: extra creatures beside the ordinary monster spawners, the ones the monster shuffle uses. Each extra has
    /// a guid from the run's seed, its spawner and its number, so the game keeps its health and death in the save like a
    /// spawner's, and every co-op machine builds the same creature that the host then owns.
    /// </summary>
    public sealed class ExtraMonsters : IRandoSystem
    {
        /// <summary>How far from its spawner an extra stands, and how far snapping it onto walkable ground may move it.</summary>
        private const float MinOffset = 60f;
        private const float MaxOffset = 150f;
        private const float MaxSnap = 32f;

        /// <summary>Spawners handled per frame, so a streamed-in chunk does not stall.</summary>
        private const int SpawnersPerFrame = 4;

        private static readonly HashSet<string> Pool = new(MonsterTable.Spawners.Select(spawner => spawner.Guid), StringComparer.Ordinal);

        /// <summary>Each extra by its guid.</summary>
        private static readonly Dictionary<string, LazyActor> Extras = new(StringComparer.Ordinal);

        /// <summary>The spawner guid of each extra, by the extra's guid.</summary>
        private static readonly Dictionary<string, string> SourceByExtra = new(StringComparer.Ordinal);

        /// <summary>Spawners waiting for their extras, with where they were authored.</summary>
        private static readonly Queue<(LazyActor Spawner, Vector2 At)> Pending = new();

        private static ulong _seed;
        private static int _level;

        void IRandoSystem.Configure(RandoSeed? seed)
        {
            foreach (LazyActor extra in Extras.Values)
            {
                if (extra != null)
                {
                    ActorSpawnAccess.TryDespawn(extra);
                }
            }
            Extras.Clear();
            SourceByExtra.Clear();
            Pending.Clear();
            _seed = seed?.Number ?? 0;
            _level = seed != null ? seed.Options[RandoOptions.MoreEnemies] : 0;
            if (_level == 0)
            {
                return;
            }

            foreach (Object found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<LazyActor>()))
            {
                LazyActor? lazy = found.TryCast<LazyActor>();
                if (lazy != null && lazy.gameObject.scene.IsValid())
                {
                    OnAwake(lazy);
                }
            }
        }

        void IRandoSystem.Update()
        {
#if DEBUG
            AverageFrame += (Time.unscaledDeltaTime - AverageFrame) * 0.02f;
#endif
            for (int i = 0; i < SpawnersPerFrame && Pending.Count > 0; i++)
            {
                (LazyActor spawner, Vector2 at) = Pending.Dequeue();
                try
                {
                    if (spawner != null)
                    {
                        Spawn(spawner, at);
                    }
                }
                catch (Exception e)
                {
                    MelonLogger.Error("[Rando enemies] spawning extras failed: " + e);
                }
            }
        }

        /// <summary>A spawner streamed in. Its transform still stands where the scene put it.</summary>
        internal static void OnAwake(LazyActor spawner)
        {
            if (_level > 0 && Pool.Contains(spawner._guidstring ?? ""))
            {
                Pending.Enqueue((spawner, spawner.transform.position));
            }
        }

        /// <summary>The spawner guid an extra belongs to, so it joins its spawner's pack.</summary>
        internal static bool TryGetSource(string guid, out string source)
        {
            return SourceByExtra.TryGetValue(guid, out source!);
        }

#if DEBUG
        /// <summary>The frame time in seconds, averaged over about the last fifty frames. For the test commands.</summary>
        internal static float AverageFrame { get; private set; }

        internal static int PendingCount => Pending.Count;

        /// <summary>The extras built so far, how many have a body and how many handles share a guid with another. For the test commands.</summary>
        internal static string Describe()
        {
            int handles = Resources.FindObjectsOfTypeAll(Il2CppType.Of<LazyActor>()).Select(found => found.TryCast<LazyActor>())
                .Count(lazy => lazy != null && Extras.ContainsKey(lazy._guidstring ?? ""));
            return "extras=" + Extras.Count + " loaded=" + Extras.Values.Count(extra => extra != null && extra.IsLoaded) + " dupes=" + (handles - Extras.Count) + " ";
        }

        /// <summary>
        /// Loaded extras whose spawner leads a pack, and how many of them are its minions or elites of their own. For the
        /// test commands.
        /// </summary>
        internal static string DescribePacks()
        {
            int ledExtras = 0;
            int minions = 0;
            int ownElites = 0;
            foreach (KeyValuePair<string, LazyActor> extra in Extras)
            {
                Actor? body = extra.Value != null && extra.Value.IsLoaded ? extra.Value.Actor : null;
                if (body == null || Rarities.Seed is not { } seed
                    || Affixes.RollEnemy(seed, SourceByExtra[extra.Key], Rarities.Frequency).Rarity < Affixes.SetPieceRarity)
                {
                    continue;
                }
                ledExtras++;
                bool elite = Rarities.TryGetElite(body, out EnemyAffix affix);
                minions += elite && affix.Leader == SourceByExtra[extra.Key] ? 1 : 0;
                ownElites += elite && affix.Leader == "" ? 1 : 0;
            }
            return "led=" + ledExtras + " minions=" + minions + " own=" + ownElites;
        }

        /// <summary>The guid of the nearest extra to a point, or "none". For the test commands.</summary>
        internal static string Nearest(Vector2 at)
        {
            KeyValuePair<string, LazyActor> nearest = Extras.Where(extra => extra.Value != null)
                .OrderBy(extra => Vector2.Distance(extra.Value.transform.position, at)).FirstOrDefault();
            return nearest.Key ?? "none";
        }
#endif

        private static string ExtraGuid(string spawnerGuid, int number)
        {
            return LazyActorCreator.StableGuid("rando-extra/" + _seed.ToString("x16", CultureInfo.InvariantCulture), spawnerGuid + "#" + number);
        }

        private static void Spawn(LazyActor spawner, Vector2 at)
        {
            string source = spawner._guidstring;
            int count = Generator.ExtraEnemies(_seed, source, _level);
            for (int number = 0; number < count; number++)
            {
                string guid = ExtraGuid(source, number);
                if (Extras.TryGetValue(guid, out LazyActor? existing) && existing != null)
                {
                    continue;
                }

                LazyActor extra = LazyActorCreator.CreateLazyActor(spawner.gameObject.name, spawner._actorReference, Place(guid, at),
                    customEntityInfo: spawner.EntityInfo, isNpc: false, guid: guid);
                extra._health = CopyHealth(spawner._health);
                extra._disableAI = spawner._disableAI;
                Extras[guid] = extra;
                SourceByExtra[guid] = source;
            }
        }

        /// <summary>A spot around the spawner on walkable ground, the same on every machine, or the spawner's own spot.</summary>
        private static Vector2 Place(string guid, Vector2 at)
        {
            SeededRandom random = new(Generator.Fnv(guid));
            float angle = random.Next(360) * Mathf.Deg2Rad;
            float distance = MinOffset + random.Next(101) * (MaxOffset - MinOffset) / 100f;
            Vector2 wanted = at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
            AstarPath? paths = AstarPath.active;
            if (paths == null)
            {
                return at;
            }

            Vector2 walkable = paths.GetNearest(wanted).position;
            return Vector2.Distance(walkable, wanted) <= MaxSnap ? walkable : at;
        }

        private static CustomActorHealth? CopyHealth(CustomActorHealth? health)
        {
            if (health == null)
            {
                return null;
            }

            CustomActorHealth copy = new();
            copy._maxHealth.IsActive = health._maxHealth.IsActive;
            copy._maxHealth.Value = health._maxHealth.Value;
            copy._currentHealth.IsActive = health._currentHealth.IsActive;
            copy._currentHealth.Value = health._currentHealth.Value;
            copy._percentageHealth.IsActive = health._percentageHealth.IsActive;
            copy._percentageHealth.Value = health._percentageHealth.Value;
            return copy;
        }
    }
}
