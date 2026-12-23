using System;
using System.Collections.Generic;
using DualFrontier.Components.Building;
using DualFrontier.Components.Pawn;
using DualFrontier.Components.Shared;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Events.Inventory;

namespace DualFrontier.Systems.Inventory;

/// <summary>
/// For each idle pawn, finds a storage with items and another with free space and moves one
/// stack between them as data, through the reserve, remove and add events. No pawn walks.
/// <para>
/// An <c>Update</c> sees the storages as they stood before it: the events are deferred, and
/// <c>InventorySystem</c> applies them at the phase boundary. The in-call reservation set keeps
/// two pawns of one call from taking the same item of the same storage; the reservations that
/// outlive the call are kept by <c>InventorySystem</c>.
/// </para>
/// </summary>
[SystemAccess(
    reads:  new[] { typeof(StorageComponent), typeof(JobComponent) },
    writes: new Type[0]
)]
[TickRate(TickRates.NORMAL)]
public sealed class HaulSystem : SystemBase
{
    private readonly HashSet<(EntityId Storage, string ItemId)> _inCallReservations = new();

    protected override void OnInitialize() { }

    public override void Update(float delta)
    {
        _inCallReservations.Clear();

        using SpanLease<JobComponent> jobs = NativeWorld.AcquireSpan<JobComponent>();
        ReadOnlySpan<JobComponent> jobSpan = jobs.Span;
        ReadOnlySpan<int> jobIndices = jobs.Indices;
        ReadOnlySpan<int> jobVersions = jobs.Versions;

        for (int i = 0; i < jobs.Count; i++)
        {
            JobComponent job = jobSpan[i];
            if (job.Current != JobKind.Idle) continue;
            var pawn = new EntityId(jobIndices[i], jobVersions[jobIndices[i]]);

            if (!TryFindHaul(out var sourceId, out var destId, out var itemId, out var quantity))
                continue;

            _inCallReservations.Add((sourceId, itemId));

            Services.Inventory.Publish(new ItemReservedEvent
            {
                StorageId  = sourceId,
                ItemId     = itemId,
                Quantity   = quantity,
                ReservedBy = pawn
            });

            Services.Inventory.Publish(new ItemRemovedEvent
            {
                StorageId = sourceId,
                ItemId    = itemId,
                Quantity  = quantity
            });

            Services.Inventory.Publish(new ItemAddedEvent
            {
                StorageId = destId,
                ItemId    = itemId,
                Quantity  = quantity
            });
        }
    }

    private bool TryFindHaul(
        out EntityId sourceId,
        out EntityId destId,
        out string itemId,
        out int quantity)
    {
        sourceId = default;
        destId   = default;
        itemId   = string.Empty;
        quantity = 0;

        EntityId src      = default;
        string   srcItem  = string.Empty;
        int      srcQty   = 0;
        bool     srcFound = false;

        using (SpanLease<StorageComponent> storages = NativeWorld.AcquireSpan<StorageComponent>())
        {
            ReadOnlySpan<StorageComponent> storageSpan = storages.Span;
            ReadOnlySpan<int> storageIndices = storages.Indices;
            ReadOnlySpan<int> storageVersions = storages.Versions;

            for (int s = 0; s < storages.Count; s++)
            {
                StorageComponent storage = storageSpan[s];
                if (!storage.Items.IsValid || storage.Items.Count == 0) continue;
                var storageId = new EntityId(storageIndices[s], storageVersions[storageIndices[s]]);

                int count = storage.Items.Count;
                var keysBuf = new InternedString[count];
                var valuesBuf = new int[count];
                storage.Items.Iterate(keysBuf, valuesBuf);

                for (int i = 0; i < count; i++)
                {
                    string? resolved = keysBuf[i].Resolve(NativeWorld);
                    if (resolved is null) continue;
                    if (_inCallReservations.Contains((storageId, resolved)))
                        continue;
                    src      = storageId;
                    srcItem  = resolved;
                    srcQty   = valuesBuf[i];
                    srcFound = true;
                    break;
                }
                if (srcFound) break;
            }
        }

        if (!srcFound) return false;

        EntityId dst      = default;
        bool     dstFound = false;
        using (SpanLease<StorageComponent> storages = NativeWorld.AcquireSpan<StorageComponent>())
        {
            ReadOnlySpan<StorageComponent> storageSpan = storages.Span;
            ReadOnlySpan<int> storageIndices = storages.Indices;
            ReadOnlySpan<int> storageVersions = storages.Versions;

            for (int s = 0; s < storages.Count; s++)
            {
                var storageId = new EntityId(storageIndices[s], storageVersions[storageIndices[s]]);
                if (storageId.Equals(src)) continue;
                StorageComponent storage = storageSpan[s];
                if (!storage.Items.IsValid || storage.IsFull) continue;
                dst      = storageId;
                dstFound = true;
                break;
            }
        }

        if (!dstFound) return false;

        sourceId = src;
        destId   = dst;
        itemId   = srcItem;
        quantity = srcQty;
        return true;
    }
}
