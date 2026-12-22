using System;
using System.Threading.Tasks;
using Client.Main.Controls.UI;
using Client.Main.Models;
using Microsoft.Extensions.Logging;

namespace Client.Main.Scenes
{
    internal sealed class GameSceneChatController
    {
        private readonly GameSceneMapController _mapController;
        private readonly GameSceneDuelController _duelController;
        private readonly ChatLogWindow _chatLog;
        private readonly ILogger _logger;

        public GameSceneChatController(
            GameSceneMapController mapController,
            GameSceneDuelController duelController,
            ChatLogWindow chatLog,
            ILogger logger)
        {
            _mapController = mapController;
            _duelController = duelController;
            _chatLog = chatLog;
            _logger = logger;
        }

        public void OnChatMessageSendRequested(object sender, ChatMessageEventArgs e)
        {
            string msg = e.Message?.Trim() ?? string.Empty;
            if (msg.StartsWith("/"))
            {
                var parts = msg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string cmd = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;
                int val = parts.Length > 1 && int.TryParse(parts[1], out var parsed) ? parsed : 0;
                var state = MuGame.Network?.GetCharacterState();
                var saveService = MuGame.OfflineSaveService;

                if (state != null)
                {
                    switch (cmd)
                    {
                        case "/str":
                            state.Strength = (ushort)Math.Clamp(val, 0, 65535);
                            saveService?.RequestAutoSave(state);
                            _chatLog?.AddMessage("System", $"Strength set to {state.Strength}.", MessageType.System);
                            return;
                        case "/agi":
                            state.Agility = (ushort)Math.Clamp(val, 0, 65535);
                            saveService?.RequestAutoSave(state);
                            _chatLog?.AddMessage("System", $"Agility set to {state.Agility}.", MessageType.System);
                            return;
                        case "/vit":
                            state.Vitality = (ushort)Math.Clamp(val, 0, 65535);
                            saveService?.RequestAutoSave(state);
                            _chatLog?.AddMessage("System", $"Vitality set to {state.Vitality}.", MessageType.System);
                            return;
                        case "/ene":
                            state.Energy = (ushort)Math.Clamp(val, 0, 65535);
                            saveService?.RequestAutoSave(state);
                            _chatLog?.AddMessage("System", $"Energy set to {state.Energy}.", MessageType.System);
                            return;
                        case "/cmd":
                            state.Leadership = (ushort)Math.Clamp(val, 0, 65535);
                            saveService?.RequestAutoSave(state);
                            _chatLog?.AddMessage("System", $"Leadership set to {state.Leadership}.", MessageType.System);
                            return;
                        case "/zen":
                            state.UpdateInventoryZen((uint)Math.Clamp(val, 0, 2000000000));
                            saveService?.RequestAutoSave(state);
                            _chatLog?.AddMessage("System", $"Zen set to {state.InventoryZen}.", MessageType.System);
                            return;
                        case "/reset":
                            state.UpdateLevelAndExperience(1, 0, 100, (ushort)(state.LevelUpPoints + 1000));
                            saveService?.RequestAutoSave(state, (saveService.Current?.Character?.Resets ?? 0) + 1);
                            _chatLog?.AddMessage("System", "Character reset! Level set to 1.", MessageType.System);
                            return;
                        case "/save":
                            saveService?.SaveNow(state);
                            _chatLog?.AddMessage("System", "Offline progress saved successfully.", MessageType.System);
                            return;
                    }
                }
            }

            if (MuGame.AppSettings?.OfflineMode == true)
            {
                _chatLog?.AddMessage(MuGame.Network?.GetCharacterState()?.Name ?? "Hero", e.Message, MessageType.Normal);
                return;
            }
            if (_mapController?.IsChangingWorld == true || MuGame.Network == null || !MuGame.Network.IsConnected)
            {
                _chatLog.AddMessage("System", "Cannot send message while disconnected or changing maps.", MessageType.Error);
                return;
            }

            if (e.MessageType != MessageType.Whisper && _duelController?.TryHandleDuelChatCommand(e.Message) == true)
            {
                return;
            }
            if (e.MessageType == MessageType.Whisper)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await MuGame.Network.SendWhisperMessageAsync(e.Receiver, e.Message);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "Failed to send whisper message");
                        MuGame.ScheduleOnMainThread(() =>
                        {
                            _chatLog?.AddMessage("System", "Failed to send whisper message.", MessageType.Error);
                        });
                    }
                });
            }
            else
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await MuGame.Network.SendPublicChatMessageAsync(e.Message);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "Failed to send chat message");
                        MuGame.ScheduleOnMainThread(() =>
                        {
                            _chatLog?.AddMessage("System", "Failed to send message.", MessageType.Error);
                        });
                    }
                });
            }
        }
    }
}
