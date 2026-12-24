using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PristonTale.Protocol.Binary;
using PristonTale.Protocol.Packets;
using PristonTale.Protocol.Transport;
using PristonTale.Simulation.Characters;

namespace PristonTale.Server.Net;

// The owner's inventory as one connection received it, so a new revision goes out as the items that changed
// (InventoryDeltaPacket) rather than every item's entry and values again. A connection's first inventory, and a change
// too large for one message, go out whole (ItemDetailsPartPacket, then InventoryPartPacket). Each item is remembered by
// the first 128 bits of the SHA-256 of its entry and values as serialized: an item whose hash is unchanged is exactly the
// one the receiver holds, and no collision can be produced on purpose.
internal sealed class InventorySync
{
    private readonly Dictionary<Guid, UInt128> _sent = new();
    private readonly byte[] _item = new byte[FrameCodec.HeaderSize + InventoryItemEntry.MaxSize + ItemDetailEntry.Size];

    // The revision last sent; -1 before the first.
    public long Revision { get; private set; } = -1;

    public void Send(OwnerState owner, IPacketSink connection, byte[] scratch)
    {
        var items = owner.Items;
        var order = new Guid[items.Count];
        var hashes = new UInt128[items.Count];
        var changed = new List<(InventoryItemEntry Item, ItemDetailEntry Detail)>();
        var changedBytes = 0L;
        var known = 0;
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        for (var index = 0; index < items.Count; index++)
        {
            var entry = WireMapping.Item(items[index]);
            var detail = ItemWireMapping.Detail(items[index]);
            var bytes = Serialize(entry, detail);
            SHA256.HashData(bytes, digest);
            order[index] = entry.InstanceId;
            hashes[index] = MemoryMarshal.Read<UInt128>(digest);
            if (_sent.TryGetValue(entry.InstanceId, out var sent))
            {
                known++;
                if (sent == hashes[index])
                {
                    continue;
                }
            }

            changed.Add((entry, detail));
            changedBytes += bytes.Length;
        }

        if (Revision >= 0 && InventoryDeltaPacket.Fits(order.Length, changedBytes))
        {
            connection.Send(scratch.AsSpan(0, new InventoryDeltaPacket(Revision, owner.InventoryRevision, order, changed).Write(scratch)));
        }
        else
        {
            SendWhole(owner, connection, scratch);
        }

        if (known != _sent.Count)
        {
            _sent.Clear();
        }

        for (var index = 0; index < order.Length; index++)
        {
            _sent[order[index]] = hashes[index];
        }

        Revision = owner.InventoryRevision;
    }

    private static void SendWhole(OwnerState owner, IPacketSink connection, byte[] scratch)
    {
        var detailParts = ItemWireMapping.Parts(owner.Items.Select(ItemWireMapping.Detail).ToArray(), ItemDetailsPartPacket.MaxItemsPerPart);
        for (var part = 0; part < detailParts.Length; part++)
        {
            connection.Send(scratch.AsSpan(0, new ItemDetailsPartPacket(owner.InventoryRevision, part, detailParts.Length, detailParts[part]).Write(scratch)));
        }

        var parts = ItemWireMapping.Parts(owner.Items.Select(WireMapping.Item).ToArray(), InventoryPartPacket.MaxItemsPerPart);
        for (var part = 0; part < parts.Length; part++)
        {
            connection.Send(scratch.AsSpan(0, new InventoryPartPacket(owner.InventoryRevision, part, parts.Length, parts[part]).Write(scratch)));
        }
    }

    // The item's entry and values as InventoryDeltaPacket writes them.
    private ReadOnlySpan<byte> Serialize(in InventoryItemEntry entry, ItemDetailEntry detail)
    {
        var writer = new PacketWriter(_item, EtervaleOpcodes.InventoryDelta);
        entry.Write(ref writer);
        detail.Write(ref writer);
        return _item.AsSpan(FrameCodec.HeaderSize, writer.Finish() - FrameCodec.HeaderSize);
    }
}
