using ProperSave.Utils;
using RoR2;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ProperSave.SaveData
{
    /// <summary>
    /// State that belongs to the generated stage rather than to a player.
    /// Enemy transforms are intentionally excluded. The scene is regenerated and
    /// only the director budget and durable interactable state are restored.
    /// </summary>
    public class WorldStateData
    {
        public List<ChestStateData> chests = new List<ChestStateData>();
        public List<DirectorStateData> directors = new List<DirectorStateData>();

        internal static WorldStateData Create()
        {
            var data = new WorldStateData();

            foreach (var chest in UnityEngine.Object.FindObjectsOfType<ChestBehavior>())
            {
                var purchase = chest.GetComponent<PurchaseInteraction>();
                data.chests.Add(new ChestStateData
                {
                    key = GetObjectKey(chest),
                    currentPickup = chest.currentPickup.pickupIndex.value,
                    hasRolledPickup = chest.currentPickup.isValid,
                    isChestOpened = chest.isChestOpened,
                    isChestReset = chest.isChestReset,
                    available = purchase == null || purchase.available,
                });
            }

            foreach (var sceneDirector in InstanceTracker.GetInstancesList<SceneDirector>())
            {
                data.directors.Add(DirectorStateData.Create(sceneDirector));
            }

            foreach (var combatDirector in InstanceTracker.GetInstancesList<CombatDirector>())
            {
                data.directors.Add(DirectorStateData.Create(combatDirector));
            }

            return data;
        }

        internal void Apply()
        {
            var chestStates = chests
                .GroupBy(el => el.key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            foreach (var chest in UnityEngine.Object.FindObjectsOfType<ChestBehavior>())
            {
                if (!chestStates.TryGetValue(GetObjectKey(chest), out var state))
                {
                    continue;
                }

                if (state.hasRolledPickup)
                {
                    chest.currentPickup = new UniquePickup(new PickupIndex(state.currentPickup));
                }
                chest.NetworkisChestOpened = state.isChestOpened;
                chest.NetworkisChestReset = state.isChestReset;
                var purchase = chest.GetComponent<PurchaseInteraction>();
                if (purchase != null)
                {
                    purchase.SetAvailable(state.available);
                }
            }

            var directorStates = directors
                .GroupBy(el => el.key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            foreach (var sceneDirector in InstanceTracker.GetInstancesList<SceneDirector>())
            {
                if (directorStates.TryGetValue(DirectorStateData.GetKey(sceneDirector), out var state))
                {
                    state.Apply(sceneDirector);
                }
            }

            foreach (var combatDirector in InstanceTracker.GetInstancesList<CombatDirector>())
            {
                if (directorStates.TryGetValue(DirectorStateData.GetKey(combatDirector), out var state))
                {
                    state.Apply(combatDirector);
                }
            }
        }

        private static string GetObjectKey(Component component)
        {
            var position = component.transform.position;
            return string.Concat(
                component.GetType().FullName, "|", component.gameObject.name, "|",
                Quantize(position.x), ",", Quantize(position.y), ",", Quantize(position.z));
        }

        private static string Quantize(float value)
        {
            return Mathf.Round(value * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public class ChestStateData
    {
        public string key;
        public int currentPickup;
        public bool hasRolledPickup;
        public bool isChestOpened;
        public bool isChestReset;
        public bool available;

        internal static ChestStateData Read(ReaderContext context)
        {
            var reader = context.Reader;
            return new ChestStateData
            {
                key = reader.ReadString(),
                currentPickup = reader.ReadPackedInt32(),
                hasRolledPickup = reader.ReadBoolean(),
                isChestOpened = reader.ReadBoolean(),
                isChestReset = reader.ReadBoolean(),
                available = reader.ReadBoolean(),
            };
        }

        internal void Write(WriterContext context)
        {
            var writer = context.Writer;
            writer.Write(key ?? string.Empty);
            writer.WritePacked(currentPickup);
            writer.Write(hasRolledPickup);
            writer.Write(isChestOpened);
            writer.Write(isChestReset);
            writer.Write(available);
        }
    }

    public class DirectorStateData
    {
        public const int SceneDirectorKind = 1;
        public const int CombatDirectorKind = 2;

        public int kind;
        public string key;
        public int interactableCredit;
        public float monsterCredit;
        public float refundedMonsterCredit;
        public float totalCreditsSpent;
        public float monsterSpawnTimer;
        public int spawnCountInCurrentWave;

        internal static DirectorStateData Create(SceneDirector director)
        {
            return new DirectorStateData
            {
                kind = SceneDirectorKind,
                key = GetKey(director),
                interactableCredit = director.interactableCredit,
                monsterCredit = director.monsterCredit,
            };
        }

        internal static DirectorStateData Create(CombatDirector director)
        {
            return new DirectorStateData
            {
                kind = CombatDirectorKind,
                key = GetKey(director),
                monsterCredit = director.monsterCredit,
                refundedMonsterCredit = director.refundedMonsterCredit,
                totalCreditsSpent = director.totalCreditsSpent,
                monsterSpawnTimer = director.monsterSpawnTimer,
                spawnCountInCurrentWave = director.spawnCountInCurrentWave,
            };
        }

        internal static string GetKey(Component component)
        {
            var position = component.transform.position;
            return string.Concat(
                component.GetType().FullName, "|", component.gameObject.name, "|",
                Mathf.Round(position.x * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture), ",",
                Mathf.Round(position.y * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture), ",",
                Mathf.Round(position.z * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        internal void Apply(SceneDirector director)
        {
            director.interactableCredit = interactableCredit;
            director.monsterCredit = (int)monsterCredit;
        }

        internal void Apply(CombatDirector director)
        {
            director.monsterCredit = monsterCredit;
            director.refundedMonsterCredit = refundedMonsterCredit;
            director.totalCreditsSpent = totalCreditsSpent;
            director.monsterSpawnTimer = monsterSpawnTimer;
            director.spawnCountInCurrentWave = spawnCountInCurrentWave;
        }

        internal static DirectorStateData Read(ReaderContext context)
        {
            var reader = context.Reader;
            return new DirectorStateData
            {
                kind = reader.ReadPackedInt32(),
                key = reader.ReadString(),
                interactableCredit = reader.ReadPackedInt32(),
                monsterCredit = reader.ReadSingle(),
                refundedMonsterCredit = reader.ReadSingle(),
                totalCreditsSpent = reader.ReadSingle(),
                monsterSpawnTimer = reader.ReadSingle(),
                spawnCountInCurrentWave = reader.ReadPackedInt32(),
            };
        }

        internal void Write(WriterContext context)
        {
            var writer = context.Writer;
            writer.WritePacked(kind);
            writer.Write(key ?? string.Empty);
            writer.WritePacked(interactableCredit);
            writer.Write(monsterCredit);
            writer.Write(refundedMonsterCredit);
            writer.Write(totalCreditsSpent);
            writer.Write(monsterSpawnTimer);
            writer.WritePacked(spawnCountInCurrentWave);
        }
    }
}
