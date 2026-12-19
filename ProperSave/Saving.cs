using ProperSave.SaveData;
using RoR2;
using System;
using System.Collections;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using MonoMod.Cil;
using Mono.Cecil.Cil;
using RoR2.UI;
using ProperSave.Data;
using ProperSave.Utils;

namespace ProperSave
{
    internal static class Saving
    {
        internal static RunRngData PreStageRng { get; private set; }
        internal static RngData PreStageInfiniteTowerSafeWardRng { get; private set; }
        internal static string PreStageSceneName { get; private set; }

        private static bool saveInProgress;
        private static float nextAutosaveAt;

        internal static void RegisterHooks()
        {
            // Save game after stage is loaded.
            On.RoR2.Run.BeginStage += StageOnStageStartGlobal;

            // Take bounded mid-stage snapshots from the host only.
            On.RoR2.Run.FixedUpdate += RunFixedUpdate;

            // Capture state before a remote player is removed from the run.
            NetworkUser.onNetworkUserLost += NetworkUserOnNetworkUserLost;

            // Restore durable stage state after the regenerated scene is populated.
            SceneDirector.onPostPopulateSceneServer += SceneDirectorOnPostPopulateSceneServer;

            // Delete save files when the run is over.
            Run.onServerGameOver += RunOnServerGameOver;

            // Save stage RNG before it changes.
            On.RoR2.Run.AdvanceStage += RunAdvanceStage;

            // Add a savepoint and timeline to the quit confirmation dialog.
            IL.RoR2.QuitConfirmationHelper.IssueQuitCommand_Action += IssueQuitCommandIL;
        }

        internal static void UnregisterHooks()
        {
            On.RoR2.Run.BeginStage -= StageOnStageStartGlobal;
            On.RoR2.Run.FixedUpdate -= RunFixedUpdate;
            NetworkUser.onNetworkUserLost -= NetworkUserOnNetworkUserLost;
            SceneDirector.onPostPopulateSceneServer -= SceneDirectorOnPostPopulateSceneServer;
            Run.onServerGameOver -= RunOnServerGameOver;
            On.RoR2.Run.AdvanceStage -= RunAdvanceStage;
            IL.RoR2.QuitConfirmationHelper.IssueQuitCommand_Action -= IssueQuitCommandIL;
        }

        private static void RunAdvanceStage(On.RoR2.Run.orig_AdvanceStage orig, Run self, SceneDef sceneDef)
        {
            PreStageSceneName = SceneCatalog.GetSceneDefForCurrentScene().cachedName;
            PreStageRng = RunRngData.Create(Run.instance);
            if (self is InfiniteTowerRun infiniteTowerRun)
            {
                PreStageInfiniteTowerSafeWardRng = RngData.Create(infiniteTowerRun.safeWardRng);
            }
            orig(self, sceneDef);
        }

        private static void RunFixedUpdate(On.RoR2.Run.orig_FixedUpdate orig, Run self)
        {
            orig(self);

            if (!NetworkServer.active || self != Run.instance || Loading.IsLoading || saveInProgress)
            {
                return;
            }

            var interval = ProperSavePlugin.MidStageAutosaveIntervalSeconds.Value;
            if (interval <= 0f || self.fixedTime < nextAutosaveAt)
            {
                return;
            }

            if (SaveGame("Interval", false))
            {
                nextAutosaveAt = self.fixedTime + interval;
            }
        }

        private static void NetworkUserOnNetworkUserLost(NetworkUser networkUser)
        {
            // This event runs while the leaving user's master is still available.
            // The resulting snapshot is the last consistent state for the host.
            SaveGame("PlayerLeft", false);
        }

        private static void SceneDirectorOnPostPopulateSceneServer(SceneDirector sceneDirector)
        {
            if (!Loading.IsLoading || Loading.CurrentSave?.WorldStateData == null)
            {
                return;
            }

            var worldState = Loading.CurrentSave.WorldStateData;
            ProperSavePlugin.Instance.StartCoroutine(RestoreWorldState(worldState));
        }

        private static IEnumerator RestoreWorldState(WorldStateData worldState)
        {
            // SceneDirector has spawned all interactables by this event, but one
            // frame gives network identities and purchase components time to settle.
            yield return null;
            yield return null;
            try
            {
                worldState.Apply();
            }
            catch (Exception ex)
            {
                ProperSavePlugin.InstanceLogger.LogWarning("Failed to restore stage state");
                ProperSavePlugin.InstanceLogger.LogError(ex);
            }
            finally
            {
                ObjectBuffer.Clear();
            }
        }

        private static void RunOnServerGameOver(Run run, GameEndingDef ending)
        {
            try
            {
                foreach (var metadata in SaveFileMetadata.GetCurrentRunSaves().ToList())
                {
                    if (metadata.FilePath.HasValue && ProperSavePlugin.SavesFileSystem.FileExists(metadata.FilePath.Value))
                    {
                        ProperSavePlugin.SavesFileSystem.DeleteFile(metadata.FilePath.Value);
                    }
                    SaveFileMetadata.Remove(metadata);
                }
                ProperSavePlugin.CurrentSave = null;
            }
            catch (Exception e)
            {
                ProperSavePlugin.InstanceLogger.LogWarning("Failed to delete save timeline");
                ProperSavePlugin.InstanceLogger.LogError(e);
            }
        }

        private static void StageOnStageStartGlobal(On.RoR2.Run.orig_BeginStage orig, Run self)
        {
            try
            {
                if (!NetworkServer.active)
                {
                    return;
                }
                if (Loading.FirstRunStage)
                {
                    Loading.FirstRunStage = false;
                    return;
                }

                var sceneDef = SceneCatalog.GetSceneDefForCurrentScene();
                if (sceneDef.sceneType == SceneType.Menu || sceneDef.sceneType == SceneType.Cutscene)
                {
                    return;
                }

                if (ProperSavePlugin.CurrentSave?.ForceLoad ?? false)
                {
                    return;
                }

                if (SaveGame("StageStart", true))
                {
                    nextAutosaveAt = self.fixedTime + ProperSavePlugin.MidStageAutosaveIntervalSeconds.Value;
                }
            }
            catch (Exception ex)
            {
                ProperSavePlugin.InstanceLogger.LogError(ex);
            }
            finally
            {
                orig(self);
            }
        }

        private static bool SaveGame(string reason, bool announce)
        {
            if (!NetworkServer.active || Run.instance == null || Run.instance.isGameOverServer || saveInProgress || Loading.IsLoading)
            {
                return false;
            }

            var sceneDef = SceneCatalog.GetSceneDefForCurrentScene();
            if (sceneDef == null || sceneDef.sceneType == SceneType.Menu || sceneDef.sceneType == SceneType.Cutscene)
            {
                return false;
            }
            if (ProperSavePlugin.CurrentSave?.ForceLoad ?? false)
            {
                return false;
            }

            saveInProgress = true;
            try
            {
                var metadata = new SaveFileMetadata();
                metadata.FillMetadataForCurrentLobby(reason);
                metadata.Write(ProperSavePlugin.Resilient.Value);
                ProperSavePlugin.CurrentSave = metadata;
                SaveFileMetadata.Add(metadata);
                PruneTimeline();

                if (announce)
                {
                    Chat.SendBroadcastChat(new Chat.SimpleChatMessage
                    {
                        baseToken = string.Format(Language.GetString(LanguageConsts.PROPER_SAVE_CHAT_SAVE), Language.GetString(sceneDef.nameToken))
                    });
                }
                return true;
            }
            catch (Exception e)
            {
                if (announce)
                {
                    Chat.SendBroadcastChat(new Chat.SimpleChatMessage
                    {
                        baseToken = string.Format(Language.GetString(LanguageConsts.PROPER_SAVE_CHAT_SAVE_FAILED), Language.GetString(sceneDef.nameToken))
                    });
                }
                ProperSavePlugin.InstanceLogger.LogWarning("Failed to save the game");
                ProperSavePlugin.InstanceLogger.LogError(e);
                return false;
            }
            finally
            {
                saveInProgress = false;
                ObjectBuffer.Clear();
            }
        }

        private static void PruneTimeline()
        {
            var currentHeader = ProperSavePlugin.CurrentSave?.Header;
            if (currentHeader != null && currentHeader.RunSeed != 0)
            {
                foreach (var oldRun in SaveFileMetadata.SavesMetadata
                    .Where(el => el != ProperSavePlugin.CurrentSave &&
                        el.Header.UserProfileId == currentHeader.UserProfileId &&
                        el.Header.GameMode == currentHeader.GameMode &&
                        el.Header.RunSeed != 0 &&
                        el.Header.RunSeed != currentHeader.RunSeed)
                    .ToList())
                {
                    DeleteMetadata(oldRun);
                }
            }

            var keep = Math.Max(1, ProperSavePlugin.MaxTimelineEntries.Value);
            var saves = SaveFileMetadata.GetCurrentRunSaves();
            for (var i = keep; i < saves.Count; i++)
            {
                var metadata = saves[i];
                DeleteMetadata(metadata);
            }
        }

        private static void DeleteMetadata(SaveFileMetadata metadata)
        {
            try
            {
                if (metadata.FilePath.HasValue && ProperSavePlugin.SavesFileSystem.FileExists(metadata.FilePath.Value))
                {
                    ProperSavePlugin.SavesFileSystem.DeleteFile(metadata.FilePath.Value);
                }
                SaveFileMetadata.Remove(metadata);
            }
            catch (Exception ex)
            {
                ProperSavePlugin.InstanceLogger.LogWarning($"Failed to prune save file {metadata.FileName}");
                ProperSavePlugin.InstanceLogger.LogError(ex);
            }
        }

        internal static void SaveBeforeQuit()
        {
            SaveGame("HostQuit", false);
        }

        internal static string GetTimelineDescription()
        {
            var saves = SaveFileMetadata.GetCurrentRunSaves();
            if (saves.Count == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder("\n\n<b>[ProperSave]</b> Save timeline (newest first):\n");
            for (var i = 0; i < saves.Count; i++)
            {
                var header = saves[i].Header;
                builder.Append("  ")
                    .Append(i + 1)
                    .Append(". ")
                    .Append(header.SaveDate.ToLocalTime().ToString("HH:mm:ss"))
                    .Append(" ")
                    .Append(string.IsNullOrEmpty(header.SaveReason) ? "StageStart" : header.SaveReason)
                    .Append("\n");
            }
            return builder.ToString();
        }

        [ConCommand(commandName = "ps_save_timeline", flags = ConVarFlags.SenderMustBeServer, helpText = "[ProperSave] Print recent host savepoints.")]
        private static void PrintSaveTimeline(ConCommandArgs args)
        {
            Debug.Log(GetTimelineDescription());
        }

        private static void IssueQuitCommandIL(ILContext il)
        {
            var c = new ILCursor(il);

            c.GotoNext(
                x => x.MatchLdarg(0),
                x => x.MatchLdftn(out _),
                x => x.MatchNewobj(out _),
                x => x.MatchLdstr(out _));

            c.Emit(OpCodes.Dup);
            c.EmitDelegate<Action<SimpleDialogBox>>(AddQuitText);
        }

        private static void AddQuitText(SimpleDialogBox simpleDialogBox)
        {
            if (!NetworkServer.active && NetworkUser.readOnlyInstancesList.Count != NetworkUser.readOnlyLocalPlayersList.Count)
            {
                return;
            }

            if (NetworkServer.active && Run.instance != null)
            {
                SaveBeforeQuit();
            }

            if (ProperSavePlugin.CurrentSave == null || Run.instance == null)
            {
                simpleDialogBox.descriptionLabel.text += Language.GetString(LanguageConsts.PROPER_SAVE_QUIT_DIALOG_NOT_SAVED);
                return;
            }
            if (ProperSavePlugin.CurrentSave.Header.StageClearCount == Run.instance.stageClearCount)
            {
                simpleDialogBox.descriptionLabel.text += Language.GetString(LanguageConsts.PROPER_SAVE_QUIT_DIALOG_SAVED);
            }
            else
            {
                simpleDialogBox.descriptionLabel.text += Language.GetStringFormatted(LanguageConsts.PROPER_SAVE_QUIT_DIALOG_SAVED_BEFORE, new[] { (Run.instance.stageClearCount - ProperSavePlugin.CurrentSave.Header.StageClearCount).ToString() });
            }
            simpleDialogBox.descriptionLabel.text += GetTimelineDescription();
        }
    }
}
