using System;
using Client.Main.Core.Utilities;

namespace Client.Main.Core
{
    public sealed class OfflineItemData
    {
        public byte Slot { get; set; }
        public byte Group { get; set; }
        public short Number { get; set; }
        public byte Level { get; set; }
        public byte Durability { get; set; }
        public byte OptionLevel { get; set; }
        public byte OptionType { get; set; }
        public bool HasLuck { get; set; }
        public bool HasSkill { get; set; }
        public byte ExcellentFlags { get; set; }
        public byte AncientDiscriminator { get; set; }
        public byte AncientBonusOption { get; set; }
        public byte HarmonyOption { get; set; }
        public bool HasGuardian { get; set; }
        public byte SocketBonusOption { get; set; }
        public byte[] SocketOptions { get; set; }
        public string DataHex { get; set; }
    }

    public static class OfflineItemCodec
    {
        public const byte SlotRightHand = 0;
        public const byte SlotLeftHand = 1;
        public const byte SlotHelm = 2;
        public const byte SlotArmor = 3;
        public const byte SlotPants = 4;
        public const byte SlotGloves = 5;
        public const byte SlotBoots = 6;
        public const byte SlotWings = 7;
        public const byte SlotPet = 8;
        public const byte SlotPendant = 9;
        public const byte SlotRingLeft = 10;
        public const byte SlotRingRight = 11;
        public const byte InventoryStartSlot = 12;

        public const byte GroupSwords = 0;
        public const short ItemShortSword = 1;
        public const byte GroupPotions = 14;
        public const short ItemSmallHealingPotion = 1;
        public const short ItemHealingPotion = 2;
        public const short ItemLargeHealingPotion = 3;
        public const short ItemSmallManaPotion = 4;
        public const short ItemManaPotion = 5;
        public const short ItemLargeManaPotion = 6;

        public static byte[] EncodeExtended(
            byte group,
            short number,
            byte level = 0,
            byte durability = 0,
            byte optionLevel = 0,
            byte optionType = 0,
            bool hasLuck = false,
            bool hasSkill = false,
            byte excellentFlags = 0,
            byte ancientDiscriminator = 0,
            byte ancientBonusOption = 0,
            byte harmonyOption = 0,
            bool hasGuardian = false,
            byte socketBonusOption = 0,
            byte[] socketOptions = null)
        {
            var flags = ItemDataParser.ItemOptionFlags.None;
            bool hasOption = optionLevel > 0 || optionType > 0;
            bool hasExcellent = excellentFlags != 0;
            bool hasAncient = ancientDiscriminator != 0 || ancientBonusOption != 0;
            bool hasHarmony = harmonyOption != 0;
            int socketCount = socketOptions != null ? Math.Min(socketOptions.Length, 5) : 0;
            bool hasSockets = socketCount > 0 || socketBonusOption != 0;

            if (hasOption) flags |= ItemDataParser.ItemOptionFlags.HasOption;
            if (hasLuck) flags |= ItemDataParser.ItemOptionFlags.HasLuck;
            if (hasSkill) flags |= ItemDataParser.ItemOptionFlags.HasSkill;
            if (hasExcellent) flags |= ItemDataParser.ItemOptionFlags.HasExcellent;
            if (hasAncient) flags |= ItemDataParser.ItemOptionFlags.HasAncient;
            if (hasHarmony) flags |= ItemDataParser.ItemOptionFlags.HasHarmony;
            if (hasGuardian) flags |= ItemDataParser.ItemOptionFlags.HasGuardian;
            if (hasSockets) flags |= ItemDataParser.ItemOptionFlags.HasSockets;

            int size = ItemDataParser.ExtendedItemMinLength;
            if (hasOption) size++;
            if (hasExcellent) size++;
            if (hasAncient) size++;
            if (hasHarmony) size++;
            if (hasSockets) size += 1 + socketCount;

            var bytes = new byte[size];
            bytes[0] = (byte)(((group & 0x0F) << 4) | ((number >> 8) & 0x0F));
            bytes[1] = (byte)(number & 0xFF);
            bytes[2] = level;
            bytes[3] = durability;
            bytes[4] = (byte)flags;

            int offset = ItemDataParser.ExtendedItemMinLength;
            if (hasOption) bytes[offset++] = (byte)(((optionType & 0x0F) << 4) | (optionLevel & 0x0F));
            if (hasExcellent) bytes[offset++] = excellentFlags;
            if (hasAncient) bytes[offset++] = (byte)(((ancientBonusOption & 0x0F) << 4) | (ancientDiscriminator & 0x0F));
            if (hasHarmony) bytes[offset++] = harmonyOption;
            if (hasSockets)
            {
                bytes[offset++] = (byte)(((socketBonusOption & 0x0F) << 4) | (socketCount & 0x0F));
                for (int i = 0; i < socketCount; i++)
                {
                    bytes[offset++] = socketOptions[i];
                }
            }

            return bytes;
        }

        public static OfflineItemData FromRaw(byte slot, byte[] rawData)
        {
            if (rawData == null || rawData.Length == 0)
            {
                return null;
            }

            var item = new OfflineItemData
            {
                Slot = slot,
                DataHex = ToHex(rawData)
            };

            if (ItemDataParser.TryParseExtendedItemData(rawData, out var ext) && ext.Length <= rawData.Length)
            {
                item.Group = ext.Group;
                item.Number = ext.Number;
                item.Level = ext.Level;
                item.Durability = ext.Durability;
                item.OptionLevel = ext.OptionLevel;
                item.OptionType = ext.OptionType;
                item.HasLuck = ext.HasLuck;
                item.HasSkill = ext.HasSkill;
                item.ExcellentFlags = ext.ExcellentFlags;
                item.AncientDiscriminator = ext.AncientDiscriminator;
                item.AncientBonusOption = ext.AncientBonusOption;
                item.HarmonyOption = ext.HarmonyOption;
                item.HasGuardian = ext.HasGuardian;
                item.SocketBonusOption = ext.SocketBonusOption;

                if (ext.HasSockets && ext.SocketCount > 0)
                {
                    int socketsStart = ext.Length - ext.SocketCount;
                    if (socketsStart >= ItemDataParser.ExtendedItemMinLength && socketsStart + ext.SocketCount <= rawData.Length)
                    {
                        var sockets = new byte[ext.SocketCount];
                        Array.Copy(rawData, socketsStart, sockets, 0, ext.SocketCount);
                        item.SocketOptions = sockets;
                    }
                }
            }
            else if (ItemDataParser.TryGetGroupAndNumber(rawData, out byte group, out short number))
            {
                item.Group = group;
                item.Number = number;
                item.Durability = ItemDataParser.TryGetDurability(rawData, out byte dur) ? dur : (byte)0;
            }

            return item;
        }

        public static byte[] ToRaw(OfflineItemData item)
        {
            if (item == null)
            {
                return Array.Empty<byte>();
            }

            if (!string.IsNullOrWhiteSpace(item.DataHex) && TryFromHex(item.DataHex, out var raw) && raw.Length >= ItemDataParser.ExtendedItemMinLength)
            {
                return raw;
            }

            return EncodeExtended(
                item.Group,
                item.Number,
                item.Level,
                item.Durability,
                item.OptionLevel,
                item.OptionType,
                item.HasLuck,
                item.HasSkill,
                item.ExcellentFlags,
                item.AncientDiscriminator,
                item.AncientBonusOption,
                item.HarmonyOption,
                item.HasGuardian,
                item.SocketBonusOption,
                item.SocketOptions);
        }

        public static OfflineItemData CreateItem(
            byte slot,
            byte group,
            short number,
            byte level = 0,
            byte durability = 1,
            byte optionLevel = 0,
            bool hasLuck = false,
            bool hasSkill = false,
            byte excellentFlags = 0)
        {
            var bytes = EncodeExtended(
                group: group,
                number: number,
                level: level,
                durability: durability,
                optionLevel: optionLevel,
                hasLuck: hasLuck,
                hasSkill: hasSkill,
                excellentFlags: excellentFlags);

            return new OfflineItemData
            {
                Slot = slot,
                Group = group,
                Number = number,
                Level = level,
                Durability = durability,
                OptionLevel = optionLevel,
                HasLuck = hasLuck,
                HasSkill = hasSkill,
                ExcellentFlags = excellentFlags,
                DataHex = ToHex(bytes)
            };
        }

        public static OfflineItemData CreateShortSword(byte slot = SlotRightHand)
            => CreateItem(slot, GroupSwords, ItemShortSword, level: 0, durability: 22);

        public static OfflineItemData CreateHealingPotion(byte slot, byte count = 3)
            => CreateItem(slot, GroupPotions, ItemHealingPotion, level: 0, durability: count);

        public static OfflineItemData CreateManaPotion(byte slot, byte count = 3)
            => CreateItem(slot, GroupPotions, ItemManaPotion, level: 0, durability: count);

        public static string ToHex(ReadOnlySpan<byte> data) => Convert.ToHexString(data);

        public static bool TryFromHex(string hex, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(hex))
            {
                return false;
            }

            try
            {
                bytes = Convert.FromHexString(hex.Trim());
                return bytes.Length > 0;
            }
            catch (FormatException)
            {
                bytes = Array.Empty<byte>();
                return false;
            }
        }
    }
}
