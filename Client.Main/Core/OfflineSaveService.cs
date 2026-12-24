using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Client.Main.Core.Client;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.Network.Packets;

namespace Client.Main.Core
{
    public sealed class OfflineSaveData
    {
        public int Version { get; set; } = 1;
        public string LastSavedUtc { get; set; } = string.Empty;
        public OfflineCharacterData Character { get; set; } = new();
    }

    public sealed class OfflineCharacterData
    {
        public string Name { get; set; } = OfflineSaveService.DefaultCharacterName;
        public string Class { get; set; } = "DarkKnight";
        public ushort Level { get; set; } = OfflineSaveService.DefaultLevel;
        public int Resets { get; set; }
        public ulong Experience { get; set; }
        public ulong ExperienceForNextLevel { get; set; } = 1;
        public ushort LevelUpPoints { get; set; } = OfflineSaveService.DefaultLevelUpPoints;

        public ushort MasterLevel { get; set; }
        public ulong MasterExperience { get; set; }
        public ulong MasterExperienceForNextLevel { get; set; } = 1;
        public ushort MasterLevelUpPoints { get; set; }

        public ushort MapId { get; set; } = OfflineSaveService.DefaultMapId;
        public byte PositionX { get; set; } = OfflineSaveService.DefaultPositionX;
        public byte PositionY { get; set; } = OfflineSaveService.DefaultPositionY;
        public byte Direction { get; set; }

        public ushort Strength { get; set; } = 28;
        public ushort Agility { get; set; } = 20;
        public ushort Vitality { get; set; } = 25;
        public ushort Energy { get; set; } = 10;
        public ushort Leadership { get; set; }

        public uint CurrentHealth { get; set; } = 908;
        public uint MaximumHealth { get; set; } = 908;
        public uint CurrentMana { get; set; } = 219;
        public uint MaximumMana { get; set; } = 219;
        public uint CurrentShield { get; set; } = 100;
        public uint MaximumShield { get; set; } = 100;
        public uint CurrentAbility { get; set; } = 24;
        public uint MaximumAbility { get; set; } = 24;

        public uint Zen { get; set; } = OfflineSaveService.DefaultZen;
        public byte InventoryExpansionState { get; set; }
        public List<OfflineItemData> EquippedItems { get; set; } = new();
        public List<OfflineItemData> InventoryItems { get; set; } = new();
        public List<OfflineSkillData> Skills { get; set; } = new();
    }

    public sealed class OfflineSkillData
    {
        public ushort SkillId { get; set; }
        public byte SkillLevel { get; set; }
    }

    [JsonSourceGenerationOptions(
        WriteIndented = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(OfflineSaveData))]
    [JsonSerializable(typeof(OfflineCharacterData))]
    [JsonSerializable(typeof(OfflineItemData))]
    [JsonSerializable(typeof(OfflineSkillData))]
    [JsonSerializable(typeof(List<OfflineItemData>))]
    [JsonSerializable(typeof(List<OfflineSkillData>))]
    internal sealed partial class OfflineSaveJsonContext : JsonSerializerContext
    {
    }

    public sealed class OfflineSaveService : IDisposable
    {
        public const string DefaultSaveFileName = "mu_offline_save.json";
        public const string DefaultCharacterName = "OfflineHero";
        public const ushort DefaultLevel = 400;
        public const ushort DefaultLevelUpPoints = 65000;
        public const ushort DefaultMapId = 0; // Lorencia
        public const byte DefaultPositionX = 130;
        public const byte DefaultPositionY = 130;
        public const uint DefaultZen = 10000;

        private const int AutoSaveDebounceMs = 1500;

        private readonly object _sync = new();
        private readonly ILogger _logger;
        private readonly Timer _autoSaveTimer;
        private bool _isDirty;
        private bool _disposed;

        public string SaveFilePath { get; }
        public OfflineSaveData Current { get; private set; }

        public OfflineSaveService(string fileName = null, ILoggerFactory loggerFactory = null)
        {
            _logger = loggerFactory?.CreateLogger<OfflineSaveService>();
            SaveFilePath = ResolveSaveFilePath(fileName);
            _autoSaveTimer = new Timer(OnAutoSaveTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
        }

        public static string ResolveSaveFilePath(string fileName = null)
        {
            string resolvedName = string.IsNullOrWhiteSpace(fileName) ? DefaultSaveFileName : fileName.Trim();
            if (Path.IsPathRooted(resolvedName)) return resolvedName;

            string baseDir = OperatingSystem.IsIOS()
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(baseDir)) baseDir = AppContext.BaseDirectory;
            return Path.Combine(baseDir, resolvedName);
        }

        public OfflineSaveData LoadOrCreate()
        {
            lock (_sync)
            {
                if (File.Exists(SaveFilePath))
                {
                    try
                    {
                        string json = File.ReadAllText(SaveFilePath);
                        var loaded = JsonSerializer.Deserialize(json, OfflineSaveJsonContext.Default.OfflineSaveData);
                        if (loaded?.Character != null)
                        {
                            NormalizeSaveData(loaded);
                            Current = loaded;
                            _isDirty = false;
                            _logger?.LogInformation("Loaded offline save from {Path} ({Name}, Lv {Level}, Map {MapId} {X},{Y}).",
                                SaveFilePath, loaded.Character.Name, loaded.Character.Level,
                                loaded.Character.MapId, loaded.Character.PositionX, loaded.Character.PositionY);
                            return Current;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "Failed to load offline save from {Path}; creating default save.", SaveFilePath);
                    }
                }

                Current = CreateDefaultSave();
                SaveInternal(Current);
                _logger?.LogInformation("Created default offline save at {Path}.", SaveFilePath);
                return Current;
            }
        }

        public static OfflineSaveData CreateDefaultSave()
        {
            const ushort str = 28, agi = 20, vit = 25, ene = 10, cmd = 0;
            uint maxHp = (uint)(110 + (DefaultLevel - 1) * 2 + (vit - 25) * 3);
            uint maxMp = (uint)(20 + (DefaultLevel - 1) / 2 + (ene - 10));
            uint maxAg = (uint)Math.Max(1, (int)(str * 0.15f + agi * 0.2f + vit * 0.3f + ene * 1.0f));
            const uint maxSd = 100;

            return new OfflineSaveData
            {
                Version = 1,
                LastSavedUtc = DateTime.UtcNow.ToString("O"),
                Character = new OfflineCharacterData
                {
                    Name = DefaultCharacterName,
                    Class = FormatClass(CharacterClassNumber.DarkKnight),
                    Level = DefaultLevel,
                    Resets = 0,
                    Experience = 0,
                    ExperienceForNextLevel = 1,
                    LevelUpPoints = DefaultLevelUpPoints,
                    MapId = DefaultMapId,
                    PositionX = DefaultPositionX,
                    PositionY = DefaultPositionY,
                    Strength = str,
                    Agility = agi,
                    Vitality = vit,
                    Energy = ene,
                    Leadership = cmd,
                    CurrentHealth = maxHp,
                    MaximumHealth = maxHp,
                    CurrentMana = maxMp,
                    MaximumMana = maxMp,
                    CurrentShield = maxSd,
                    MaximumShield = maxSd,
                    CurrentAbility = maxAg,
                    MaximumAbility = maxAg,
                    Zen = DefaultZen,
                    EquippedItems = new List<OfflineItemData>
                    {
                        OfflineItemCodec.CreateShortSword(OfflineItemCodec.SlotRightHand)
                    },
                    InventoryItems = new List<OfflineItemData>
                    {
                        OfflineItemCodec.CreateHealingPotion(OfflineItemCodec.InventoryStartSlot, count: 3),
                        OfflineItemCodec.CreateManaPotion((byte)(OfflineItemCodec.InventoryStartSlot + 1), count: 3)
                    },
                    Skills = new List<OfflineSkillData>()
                }
            };
        }
        public void SaveNow(CharacterState state, int? resets = null)
        {
            if (state == null) return;
            lock (_sync)
            {
                CaptureFromCharacterStateNoLock(state, resets);
                SaveInternal(Current);
            }
        }

        public void Save(OfflineSaveData data = null)
        {
            lock (_sync)
            {
                if (data != null)
                {
                    NormalizeSaveData(data);
                    Current = data;
                }

                Current ??= CreateDefaultSave();
                SaveInternal(Current);
            }
        }

        public void RequestAutoSave(CharacterState state, int? resets = null)
        {
            if (state == null || _disposed) return;
            lock (_sync)
            {
                if (_disposed) return;
                CaptureFromCharacterStateNoLock(state, resets);
                _isDirty = true;
                _autoSaveTimer.Change(AutoSaveDebounceMs, Timeout.Infinite);
            }
        }

        public void MarkDirty()
        {
            if (_disposed) return;
            lock (_sync)
            {
                if (_disposed || Current == null) return;
                _isDirty = true;
                _autoSaveTimer.Change(AutoSaveDebounceMs, Timeout.Infinite);
            }
        }

        public void FlushAutoSave()
        {
            lock (_sync)
            {
                if (!_disposed) _autoSaveTimer.Change(Timeout.Infinite, Timeout.Infinite);
                if (_isDirty && Current != null) SaveInternal(Current);
            }
        }

        public OfflineSaveData CaptureFromCharacterState(CharacterState state, int? resets = null)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            lock (_sync)
            {
                CaptureFromCharacterStateNoLock(state, resets);
                return Current;
            }
        }

        public void ApplyToCharacterState(CharacterState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));

            OfflineSaveData snapshot;
            lock (_sync)
            {
                if (Current == null) LoadOrCreate();
                snapshot = Current;
            }

            var c = snapshot.Character;
            state.UpdateCoreCharacterInfo(
                id: state.Id == 0 || state.Id == 0xFFFF ? (ushort)1 : state.Id,
                name: c.Name,
                characterClass: ParseClass(c.Class),
                level: c.Level,
                posX: c.PositionX,
                posY: c.PositionY,
                mapId: c.MapId);

            state.UpdateDirection(c.Direction);
            state.UpdateLevelAndExperience(c.Level, c.Experience, Math.Max(1UL, c.ExperienceForNextLevel), c.LevelUpPoints);
            state.UpdateMasterLevelAndExperience(c.MasterLevel, c.MasterExperience, Math.Max(1UL, c.MasterExperienceForNextLevel), c.MasterLevelUpPoints);
            state.UpdateStats(c.Strength, c.Agility, c.Vitality, c.Energy, c.Leadership);

            uint maxHp = Math.Max(1u, c.MaximumHealth);
            uint maxMp = Math.Max(1u, c.MaximumMana);
            state.UpdateMaximumHealthShield(maxHp, c.MaximumShield);
            state.UpdateCurrentHealthShield(Math.Min(c.CurrentHealth, maxHp), Math.Min(c.CurrentShield, c.MaximumShield));
            state.UpdateMaximumManaAbility(maxMp, c.MaximumAbility);
            state.UpdateCurrentManaAbility(Math.Min(c.CurrentMana, maxMp), Math.Min(c.CurrentAbility, c.MaximumAbility));

            state.InventoryExpansionState = c.InventoryExpansionState;
            state.UpdateInventoryZen(c.Zen);

            state.ClearInventory();
            ApplyItems(state, c.EquippedItems);
            ApplyItems(state, c.InventoryItems);

            state.ClearSkillList();
            if (c.Skills != null)
            {
                for (int i = 0; i < c.Skills.Count; i++)
                {
                    var skill = c.Skills[i];
                    if (skill == null) continue;
                    state.AddOrUpdateSkill(new SkillEntryState { SkillId = skill.SkillId, SkillLevel = skill.SkillLevel });
                }
            }
        }

        public OfflineSaveData ResetToDefault()
        {
            lock (_sync)
            {
                Current = CreateDefaultSave();
                SaveInternal(Current);
                return Current;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _autoSaveTimer.Change(Timeout.Infinite, Timeout.Infinite);
                if (_isDirty && Current != null) SaveInternal(Current);
                _disposed = true;
                _autoSaveTimer.Dispose();
            }
        }
        private void CaptureFromCharacterStateNoLock(CharacterState state, int? resets)
        {
            Current ??= CreateDefaultSave();
            Current.Character ??= new OfflineCharacterData();

            var c = Current.Character;
            c.Name = string.IsNullOrWhiteSpace(state.Name) || state.Name == "???" ? DefaultCharacterName : state.Name;
            c.Class = FormatClass(state.Class);
            c.Level = state.Level;
            if (resets.HasValue) c.Resets = Math.Max(0, resets.Value);

            c.Experience = state.Experience;
            c.ExperienceForNextLevel = Math.Max(1UL, state.ExperienceForNextLevel);
            c.LevelUpPoints = state.LevelUpPoints;

            c.MasterLevel = state.MasterLevel;
            c.MasterExperience = state.MasterExperience;
            c.MasterExperienceForNextLevel = Math.Max(1UL, state.MasterExperienceForNextLevel);
            c.MasterLevelUpPoints = state.MasterLevelUpPoints;

            c.MapId = state.MapId;
            c.PositionX = state.PositionX;
            c.PositionY = state.PositionY;
            c.Direction = state.Direction;

            c.Strength = state.Strength;
            c.Agility = state.Agility;
            c.Vitality = state.Vitality;
            c.Energy = state.Energy;
            c.Leadership = state.Leadership;

            c.CurrentHealth = state.CurrentHealth;
            c.MaximumHealth = Math.Max(1u, state.MaximumHealth);
            c.CurrentMana = state.CurrentMana;
            c.MaximumMana = Math.Max(1u, state.MaximumMana);
            c.CurrentShield = state.CurrentShield;
            c.MaximumShield = state.MaximumShield;
            c.CurrentAbility = state.CurrentAbility;
            c.MaximumAbility = state.MaximumAbility;

            c.Zen = state.InventoryZen;
            c.InventoryExpansionState = state.InventoryExpansionState;

            var equipped = new List<OfflineItemData>();
            var inventory = new List<OfflineItemData>();
            foreach (var kvp in state.GetInventoryItems())
            {
                var encoded = OfflineItemCodec.FromRaw(kvp.Key, kvp.Value);
                if (encoded == null) continue;
                if (kvp.Key < OfflineItemCodec.InventoryStartSlot) equipped.Add(encoded);
                else inventory.Add(encoded);
            }

            equipped.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            inventory.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            c.EquippedItems = equipped;
            c.InventoryItems = inventory;

            var skills = new List<OfflineSkillData>();
            foreach (var skill in state.GetSkills())
            {
                skills.Add(new OfflineSkillData { SkillId = skill.SkillId, SkillLevel = skill.SkillLevel });
            }

            c.Skills = skills;
        }

        private static void ApplyItems(CharacterState state, List<OfflineItemData> items)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                var raw = OfflineItemCodec.ToRaw(item);
                if (raw.Length > 0) state.AddOrUpdateInventoryItem(item.Slot, raw);
            }
        }
        private void OnAutoSaveTimerElapsed(object state)
        {
            lock (_sync)
            {
                if (_disposed || !_isDirty || Current == null) return;
                SaveInternal(Current);
            }
        }

        private void SaveInternal(OfflineSaveData data)
        {
            try
            {
                data.Version = 1;
                data.LastSavedUtc = DateTime.UtcNow.ToString("O");

                string directory = Path.GetDirectoryName(SaveFilePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                string json = JsonSerializer.Serialize(data, OfflineSaveJsonContext.Default.OfflineSaveData);
                string tempPath = SaveFilePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, SaveFilePath, overwrite: true);

                _isDirty = false;
                _logger?.LogDebug("Saved offline progress to {Path}.", SaveFilePath);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to save offline progress to {Path}.", SaveFilePath);
            }
        }

        private static void NormalizeSaveData(OfflineSaveData data)
        {
            data.Character ??= new OfflineCharacterData();
            data.Character.EquippedItems ??= new List<OfflineItemData>();
            data.Character.InventoryItems ??= new List<OfflineItemData>();
            data.Character.Skills ??= new List<OfflineSkillData>();
            if (data.Character.ExperienceForNextLevel == 0) data.Character.ExperienceForNextLevel = 1;
            if (data.Character.MasterExperienceForNextLevel == 0) data.Character.MasterExperienceForNextLevel = 1;
            if (data.Character.MaximumHealth == 0) data.Character.MaximumHealth = 1;
            if (data.Character.MaximumMana == 0) data.Character.MaximumMana = 1;
        }

        public static string FormatClass(CharacterClassNumber characterClass) => characterClass switch
        {
            CharacterClassNumber.DarkWizard => "DarkWizard",
            CharacterClassNumber.SoulMaster => "SoulMaster",
            CharacterClassNumber.GrandMaster => "GrandMaster",
            CharacterClassNumber.DarkKnight => "DarkKnight",
            CharacterClassNumber.BladeKnight => "BladeKnight",
            CharacterClassNumber.BladeMaster => "BladeMaster",
            CharacterClassNumber.FairyElf => "FairyElf",
            CharacterClassNumber.MuseElf => "MuseElf",
            CharacterClassNumber.HighElf => "HighElf",
            CharacterClassNumber.MagicGladiator => "MagicGladiator",
            CharacterClassNumber.DuelMaster => "DuelMaster",
            CharacterClassNumber.DarkLord => "DarkLord",
            CharacterClassNumber.LordEmperor => "LordEmperor",
            CharacterClassNumber.Summoner => "Summoner",
            CharacterClassNumber.BloodySummoner => "BloodySummoner",
            CharacterClassNumber.DimensionMaster => "DimensionMaster",
            CharacterClassNumber.RageFighter => "RageFighter",
            CharacterClassNumber.FistMaster => "FistMaster",
            _ => "DarkKnight"
        };

        public static CharacterClassNumber ParseClass(string className) => className switch
        {
            "DarkWizard" or "Dark Wizard" => CharacterClassNumber.DarkWizard,
            "SoulMaster" or "Soul Master" => CharacterClassNumber.SoulMaster,
            "GrandMaster" or "Grand Master" => CharacterClassNumber.GrandMaster,
            "DarkKnight" or "Dark Knight" => CharacterClassNumber.DarkKnight,
            "BladeKnight" or "Blade Knight" => CharacterClassNumber.BladeKnight,
            "BladeMaster" or "Blade Master" => CharacterClassNumber.BladeMaster,
            "FairyElf" or "Fairy Elf" => CharacterClassNumber.FairyElf,
            "MuseElf" or "Muse Elf" => CharacterClassNumber.MuseElf,
            "HighElf" or "High Elf" => CharacterClassNumber.HighElf,
            "MagicGladiator" or "Magic Gladiator" => CharacterClassNumber.MagicGladiator,
            "DuelMaster" or "Duel Master" => CharacterClassNumber.DuelMaster,
            "DarkLord" or "Dark Lord" => CharacterClassNumber.DarkLord,
            "LordEmperor" or "Lord Emperor" => CharacterClassNumber.LordEmperor,
            "Summoner" => CharacterClassNumber.Summoner,
            "BloodySummoner" or "Bloody Summoner" => CharacterClassNumber.BloodySummoner,
            "DimensionMaster" or "Dimension Master" => CharacterClassNumber.DimensionMaster,
            "RageFighter" or "Rage Fighter" => CharacterClassNumber.RageFighter,
            "FistMaster" or "Fist Master" => CharacterClassNumber.FistMaster,
            _ => CharacterClassNumber.DarkKnight
        };
    }
}
