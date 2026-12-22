using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using Client.Main.Models;

namespace Client.Main.Core
{
    public sealed class OfflineMonsterInfo
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public ushort MonsterId { get; set; }
        public byte MapId { get; set; }
        public byte X { get; set; }
        public byte Y { get; set; }
        public byte SpawnX { get; set; }
        public byte SpawnY { get; set; }
        public uint CurrentHealth { get; set; }
        public uint MaximumHealth { get; set; }
        public uint BaseExperience { get; set; }
        public bool IsAlive { get; set; } = true;
        public long RespawnTick { get; set; }
    }

    public sealed class OfflineWorldService : IDisposable
    {
        private readonly ILogger<OfflineWorldService> _logger;
        private readonly OfflineSaveService _saveService;
        private readonly Timer _simulationTimer;
        private readonly object _sync = new();
        private readonly Random _rand = new();

        private bool _isRunning;
        private bool _disposed;
        private long _lastTickTime;

        public bool IsRunning => _isRunning;
        public List<OfflineMonsterInfo> Monsters { get; } = new();

        public OfflineWorldService(OfflineSaveService saveService, ILoggerFactory loggerFactory = null)
        {
            _saveService = saveService ?? throw new ArgumentNullException(nameof(saveService));
            _logger = loggerFactory?.CreateLogger<OfflineWorldService>();
            _simulationTimer = new Timer(OnSimulationTick, null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Start()
        {
            lock (_sync)
            {
                if (_isRunning || _disposed) return;

                InitializeLorenciaMonsters();
                _isRunning = true;
                _lastTickTime = Environment.TickCount64;
                _simulationTimer.Change(1000, 500);
                _logger?.LogInformation("OfflineWorldService started with {Count} monsters in Lorencia.", Monsters.Count);
            }
        }

        public void Stop()
        {
            lock (_sync)
            {
                if (!_isRunning) return;
                _isRunning = false;
                _simulationTimer.Change(Timeout.Infinite, Timeout.Infinite);
                _logger?.LogInformation("OfflineWorldService stopped.");
            }
        }

        private void InitializeLorenciaMonsters()
        {
            Monsters.Clear();
            var monsterTemplates = new[]
            {
                (name: "Bull Fighter", id: (ushort)0, hp: 120u, exp: 35u, count: 4),
                (name: "Hound", id: (ushort)1, hp: 90u, exp: 25u, count: 4),
                (name: "Budge Dragon", id: (ushort)2, hp: 150u, exp: 50u, count: 3),
                (name: "Spider", id: (ushort)3, hp: 70u, exp: 18u, count: 4),
                (name: "Elite Bull Fighter", id: (ushort)4, hp: 200u, exp: 80u, count: 2),
                (name: "Lich", id: (ushort)6, hp: 250u, exp: 110u, count: 2),
                (name: "Giant", id: (ushort)7, hp: 320u, exp: 150u, count: 2),
                (name: "Skeleton Warrior", id: (ushort)14, hp: 400u, exp: 200u, count: 2)
            };

            int index = 0;
            foreach (var template in monsterTemplates)
            {
                for (int i = 0; i < template.count; i++)
                {
                    byte spawnX = (byte)(120 + _rand.Next(21));
                    byte spawnY = (byte)(120 + _rand.Next(21));
                    Monsters.Add(new OfflineMonsterInfo
                    {
                        Id = ++index,
                        Name = template.name,
                        MonsterId = template.id,
                        MapId = 0,
                        SpawnX = spawnX,
                        SpawnY = spawnY,
                        X = spawnX,
                        Y = spawnY,
                        MaximumHealth = template.hp,
                        CurrentHealth = template.hp,
                        BaseExperience = template.exp,
                        IsAlive = true
                    });
                }
            }
        }

        private void OnSimulationTick(object state)
        {
            if (!_isRunning || _disposed) return;

            lock (_sync)
            {
                try
                {
                    long now = Environment.TickCount64;
                    long dt = now - _lastTickTime;
                    _lastTickTime = now;

                    var save = _saveService.Current ?? _saveService.LoadOrCreate();
                    if (save?.Character == null) return;

                    var c = save.Character;

                    for (int i = 0; i < Monsters.Count; i++)
                    {
                        var m = Monsters[i];
                        if (!m.IsAlive && now >= m.RespawnTick)
                        {
                            m.IsAlive = true;
                            m.CurrentHealth = m.MaximumHealth;
                            m.X = m.SpawnX;
                            m.Y = m.SpawnY;
                        }
                    }

                    if (c.CurrentHealth == 0)
                    {
                        c.CurrentHealth = c.MaximumHealth / 2;
                        _saveService.MarkDirty();
                        return;
                    }

                    if (c.CurrentHealth < c.MaximumHealth / 2)
                    {
                        UseHealingPotion(c);
                    }

                    OfflineMonsterInfo target = null;
                    int minDst = int.MaxValue;
                    for (int i = 0; i < Monsters.Count; i++)
                    {
                        var m = Monsters[i];
                        if (!m.IsAlive) continue;
                        int dx = m.X - c.PositionX;
                        int dy = m.Y - c.PositionY;
                        int dst = dx * dx + dy * dy;
                        if (dst < minDst && dst <= 25)
                        {
                            minDst = dst;
                            target = m;
                        }
                    }

                    if (target != null)
                    {
                        Direction faceDir = DirectionExtensions.GetDirectionFromTileDifference(
                            new Microsoft.Xna.Framework.Vector2(c.PositionX, c.PositionY),
                            new Microsoft.Xna.Framework.Vector2(target.X, target.Y));
                        c.Direction = (byte)faceDir;

                        uint damage = (uint)(25 + c.Strength / 4 + c.Level / 2);
                        if (target.CurrentHealth <= damage)
                        {
                            target.CurrentHealth = 0;
                            target.IsAlive = false;
                            target.RespawnTick = now + _rand.Next(5000, 10001);

                            ulong expGain = target.BaseExperience * 10;
                            AddExperience(c, expGain);
                            ProcessDrop(c, target);

                            _saveService.MarkDirty();
                        }
                        else
                        {
                            target.CurrentHealth -= damage;
                        }
                    }
                    else
                    {
                        OfflineMonsterInfo nearest = null;
                        int nearestDst = int.MaxValue;
                        for (int i = 0; i < Monsters.Count; i++)
                        {
                            var m = Monsters[i];
                            if (!m.IsAlive) continue;
                            int dx = m.X - c.PositionX;
                            int dy = m.Y - c.PositionY;
                            int dst = dx * dx + dy * dy;
                            if (dst < nearestDst)
                            {
                                nearestDst = dst;
                                nearest = m;
                            }
                        }

                        if (nearest != null && nearestDst > 4)
                        {
                            int stepX = Math.Sign(nearest.X - c.PositionX);
                            int stepY = Math.Sign(nearest.Y - c.PositionY);
                            c.PositionX = (byte)(c.PositionX + stepX);
                            c.PositionY = (byte)(c.PositionY + stepY);

                            Direction moveDir = DirectionExtensions.GetDirectionFromMovementDelta(stepX, stepY);
                            c.Direction = (byte)moveDir;
                        }
                    }

                    for (int i = 0; i < Monsters.Count; i++)
                    {
                        var m = Monsters[i];
                        if (!m.IsAlive) continue;
                        int dx = m.X - c.PositionX;
                        int dy = m.Y - c.PositionY;
                        if (dx * dx + dy * dy <= 4)
                        {
                            uint monsterDmg = (uint)Math.Max(1, 10 + m.MonsterId * 3);
                            if (c.CurrentHealth > monsterDmg)
                            {
                                c.CurrentHealth -= monsterDmg;
                            }
                            else
                            {
                                c.CurrentHealth = 0;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Error in OfflineWorldService simulation tick.");
                }
            }
        }


        private void AddExperience(OfflineCharacterData c, ulong exp)
        {
            c.Experience += exp;
            while (c.Experience >= c.ExperienceForNextLevel && c.Level < 400)
            {
                c.Experience -= c.ExperienceForNextLevel;
                c.Level++;
                c.LevelUpPoints += 5;
                c.ExperienceForNextLevel = (ulong)(c.Level * c.Level * 100 + 2000);

                c.MaximumHealth = (uint)(110 + (c.Level - 1) * 2 + (c.Vitality - 25) * 3);
                c.MaximumMana = (uint)(20 + (c.Level - 1) / 2 + (c.Energy - 10));
                c.CurrentHealth = c.MaximumHealth;
                c.CurrentMana = c.MaximumMana;

                _logger?.LogInformation("Character {Name} leveled up to Level {Level}!", c.Name, c.Level);
            }
        }

        private void ProcessDrop(OfflineCharacterData c, OfflineMonsterInfo monster)
        {
            int roll = _rand.Next(100);
            if (roll < 60)
            {
                uint zenAmount = (uint)(500 + monster.MonsterId * 200 + _rand.Next(1000));
                c.Zen += zenAmount;
            }
            else if (roll < 85)
            {
                if (_rand.Next(2) == 0)
                {
                    TryAddInventoryItem(c, OfflineItemCodec.CreateHealingPotion(GetNextAvailableInventorySlot(c), 3));
                }
                else
                {
                    TryAddInventoryItem(c, OfflineItemCodec.CreateShortSword(GetNextAvailableInventorySlot(c)));
                }
            }
            else
            {
                short[] jewelNumbers = { 13, 14, 15, 16 };
                short jewelNum = jewelNumbers[_rand.Next(jewelNumbers.Length)];
                var jewelItem = OfflineItemCodec.CreateItem(GetNextAvailableInventorySlot(c), group: 12, number: jewelNum, level: 0, durability: 1);
                TryAddInventoryItem(c, jewelItem);
            }
        }

        private byte GetNextAvailableInventorySlot(OfflineCharacterData c)
        {
            for (byte slot = OfflineItemCodec.InventoryStartSlot; slot < 64; slot++)
            {
                bool occupied = false;
                if (c.InventoryItems != null)
                {
                    for (int i = 0; i < c.InventoryItems.Count; i++)
                    {
                        if (c.InventoryItems[i].Slot == slot)
                        {
                            occupied = true;
                            break;
                        }
                    }
                }
                if (!occupied) return slot;
            }
            return OfflineItemCodec.InventoryStartSlot;
        }

        private void TryAddInventoryItem(OfflineCharacterData c, OfflineItemData item)
        {
            if (item == null) return;
            c.InventoryItems ??= new List<OfflineItemData>();
            if (c.InventoryItems.Count < 32)
            {
                c.InventoryItems.Add(item);
            }
        }

        private void UseHealingPotion(OfflineCharacterData c)
        {
            if (c.InventoryItems == null) return;
            for (int i = 0; i < c.InventoryItems.Count; i++)
            {
                var item = c.InventoryItems[i];
                if (item != null && item.Group == OfflineItemCodec.GroupPotions && (item.Number == OfflineItemCodec.ItemHealingPotion || item.Number == OfflineItemCodec.ItemSmallHealingPotion))
                {
                    c.CurrentHealth = Math.Min(c.MaximumHealth, c.CurrentHealth + 50);
                    if (item.Durability > 1)
                    {
                        item.Durability--;
                    }
                    else
                    {
                        c.InventoryItems.RemoveAt(i);
                    }
                    break;
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                _isRunning = false;
                _simulationTimer?.Dispose();
            }
        }
    }
}

