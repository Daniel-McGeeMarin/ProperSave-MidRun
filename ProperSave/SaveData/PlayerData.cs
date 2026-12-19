using ProperSave.Data;
using ProperSave.Utils;
using RoR2;
using RoR2.Stats;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Collections;
using UnityEngine;

namespace ProperSave.SaveData
{
    public class PlayerData
    {
        public UserIDData userId;
        public List<StatFieldData> statsFields = new List<StatFieldData>();
        public List<UnlockableIndex> statsUnlockables = new List<UnlockableIndex>();
        public uint lunarCoins;
        public float lunarCoinChanceMultiplier;
        public BodyIndex preferredBodyIndex;
        public CharacterMasterData master;
        public PlayerPositionData position;

        internal static PlayerData Create(PlayerCharacterMasterController player, LostNetworkUser lostNetworkUser = null)
        {
            var data = new PlayerData();
            var networkUser = player.networkUser;

            if (lostNetworkUser != null)
            {
                data.userId = UserIDData.Create(lostNetworkUser.userID);
                data.lunarCoins = lostNetworkUser.lunarCoins;
                data.preferredBodyIndex = lostNetworkUser.bodyIndexPreference;
            }
            else
            {
                data.userId = UserIDData.Create(networkUser.id);
                data.lunarCoins = networkUser.lunarCoins;
                data.preferredBodyIndex = networkUser.bodyIndexPreference;
            }
            data.lunarCoinChanceMultiplier = player.lunarCoinChanceMultiplier;


            data.master = CharacterMasterData.Create(player.master);
            var body = player.master.GetBody();
            if (body)
            {
                data.position = PlayerPositionData.Create(body);
            }

            var stats = player.GetComponent<PlayerStatsComponent>().currentStats;
            for (var i = 0; i < stats.fields.Length; i++)
            {
                var field = stats.fields[i];
                if (!field.IsDefault())
                {
                    data.statsFields.Add(new StatFieldData
                    {
                        index = field.statDef.index,
                        value = field.ulongValue,
                    });
                }
            }
            for (var i = 0; i < stats.unlockables.Length; i++)
            {
                var unlockableIndex = stats.GetUnlockableIndex(i);
                data.statsUnlockables.Add(unlockableIndex);
            }

            return data;
        }

        internal void LoadPlayer(NetworkUser player)
        {
            if (preferredBodyIndex != BodyIndex.None)
            {
                player.SetBodyPreference(preferredBodyIndex);
            }

            master.LoadMaster(player.master, false);
            if (position != null)
            {
                ApplyPosition(player.master, position);
            }

            player.masterController.lunarCoinChanceMultiplier = lunarCoinChanceMultiplier;
            var stats = player.masterController.GetComponent<PlayerStatsComponent>().currentStats;
            foreach (var statField in statsFields)
            {
                var statIndex = statField.index;
                if (statIndex == -1)
                {
                    continue;
                }
                stats.fields[statIndex].ulongValue = statField.value;
            }
            foreach (var unlockableIndex in statsUnlockables)
            {
                if (unlockableIndex == UnlockableIndex.None)
                {
                    continue;
                }

                stats.AddUnlockable(unlockableIndex);
            }
        }

        internal static PlayerData Read(ReaderContext context)
        {
            var data = new PlayerData();
            var reader = context.Reader;
            var version = context.Version;

            data.userId = UserIDData.Read(context);
            var statsFieldsCount = version > 1 ? reader.ReadPackedInt32() : reader.ReadInt32();
            data.statsFields = new List<StatFieldData>(statsFieldsCount);
            for (var i = 0; i < statsFieldsCount; i++)
            {
                data.statsFields.Add(StatFieldData.Read(context));
            }
            var statsUnlockablesCount = version > 1 ? reader.ReadPackedInt32() : reader.ReadInt32();
            data.statsUnlockables = new List<UnlockableIndex>(statsUnlockablesCount);
            for (var i = 0; i < statsUnlockablesCount; i++)
            {
                data.statsUnlockables.Add(SharedIndexHelpers.ResolveUnlockable(version > 1 ? reader.ReadPackedInt32() : reader.ReadInt32(), context));
            }
            data.lunarCoins = version > 1 ? reader.ReadPackedUInt32() : reader.ReadUInt32();
            data.lunarCoinChanceMultiplier = reader.ReadSingle();
            data.preferredBodyIndex = SharedIndexHelpers.ResolveBody(version > 1 ? reader.ReadPackedInt32() : reader.ReadInt32(), context);
            data.master = CharacterMasterData.Read(context);
            if (version > 3)
            {
                data.position = PlayerPositionData.Read(context);
            }

            return data;
        }

        internal void Write(WriterContext context)
        {
            var writer = context.Writer;
            userId.Write(context);
            writer.WritePacked(statsFields.Count);
            for (var i = 0; i < statsFields.Count; i++)
            {
                statsFields[i].Write(context);
            }
            writer.WritePacked(statsUnlockables.Count);
            for (var i = 0; i < statsUnlockables.Count; i++)
            {
                writer.WritePacked(SharedIndexHelpers.FromUnlockable(statsUnlockables[i], context));
            }
            writer.WritePacked(lunarCoins);
            writer.Write(lunarCoinChanceMultiplier);
            writer.WritePacked(SharedIndexHelpers.FromBody(preferredBodyIndex, context));
            master.Write(context);
            (position ?? new PlayerPositionData()).Write(context);
        }

        private static void ApplyPosition(CharacterMaster master, PlayerPositionData position)
        {
            var body = master.GetBody();
            if (body)
            {
                position.Apply(body);
                return;
            }

            ProperSavePlugin.Instance.StartCoroutine(ApplyPositionWhenReady(master, position));
        }

        private static IEnumerator ApplyPositionWhenReady(CharacterMaster master, PlayerPositionData position)
        {
            for (var i = 0; i < 60; i++)
            {
                var body = master.GetBody();
                if (body)
                {
                    position.Apply(body);
                    yield break;
                }
                yield return null;
            }
        }
    }

    public class PlayerPositionData
    {
        public float x;
        public float y;
        public float z;
        public float rotationX;
        public float rotationY;
        public float rotationZ;
        public float rotationW = 1f;

        internal static PlayerPositionData Create(CharacterBody body)
        {
            var position = body.transform.position;
            var rotation = body.transform.rotation;
            return new PlayerPositionData
            {
                x = position.x,
                y = position.y,
                z = position.z,
                rotationX = rotation.x,
                rotationY = rotation.y,
                rotationZ = rotation.z,
                rotationW = rotation.w,
            };
        }

        internal void Apply(CharacterBody body)
        {
            var position = new Vector3(x, y, z);
            TeleportHelper.TeleportBody(body, position);
            body.transform.rotation = new Quaternion(rotationX, rotationY, rotationZ, rotationW);
        }

        internal static PlayerPositionData Read(ReaderContext context)
        {
            var reader = context.Reader;
            return new PlayerPositionData
            {
                x = reader.ReadSingle(),
                y = reader.ReadSingle(),
                z = reader.ReadSingle(),
                rotationX = reader.ReadSingle(),
                rotationY = reader.ReadSingle(),
                rotationZ = reader.ReadSingle(),
                rotationW = reader.ReadSingle(),
            };
        }

        internal void Write(WriterContext context)
        {
            var writer = context.Writer;
            writer.Write(x);
            writer.Write(y);
            writer.Write(z);
            writer.Write(rotationX);
            writer.Write(rotationY);
            writer.Write(rotationZ);
            writer.Write(rotationW);
        }
    }
}
