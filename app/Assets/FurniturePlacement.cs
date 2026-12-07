using System;
using System.Collections.Generic;
using UnityEngine;

public partial class RoomPrototype
{
    // Only the current placement room needs a coverage mask. The floorplan and
    // its region share immutable rectangle data, including holes and concavities.
    AnalyzedFloorplan placementFloor;

    readonly struct PlacementFootprint
    {
        public readonly Vector2 center, extent;
        readonly Vector2 right, forward, half;

        public PlacementFootprint(FurnitureData item) : this(item.x, item.z, item.yaw, item.w, item.d) { }
        public PlacementFootprint(float x, float z, float yaw, float width, float depth)
        {
            center = new Vector2(x, z);
            float angle = yaw * Mathf.Deg2Rad;
            right = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle));
            forward = new Vector2(-right.y, right.x);
            half = new Vector2(width, depth) * .5f;
            extent = new Vector2(Projection(Vector2.right, right, forward, half),
                                 Projection(Vector2.up, right, forward, half));
        }

        static float Projection(Vector2 axis, Vector2 right, Vector2 forward, Vector2 half) =>
            Mathf.Abs(Vector2.Dot(axis, right)) * half.x + Mathf.Abs(Vector2.Dot(axis, forward)) * half.y;

        public bool Overlaps(Vector2 position, PlacementFootprint other, float gap)
        {
            // Rotated edges that meet may differ by a few float ULPs.
            gap -= .00001f;
            var delta = other.center - position;
            return Mathf.Abs(Vector2.Dot(delta, right)) < half.x + Projection(right, other.right, other.forward, other.half) + gap &&
                   Mathf.Abs(Vector2.Dot(delta, forward)) < half.y + Projection(forward, other.right, other.forward, other.half) + gap &&
                   Mathf.Abs(Vector2.Dot(delta, other.right)) < other.half.x + Projection(other.right, right, forward, half) + gap &&
                   Mathf.Abs(Vector2.Dot(delta, other.forward)) < other.half.y + Projection(other.forward, right, forward, half) + gap;
        }
    }

    internal bool OverlapsPlacedFurniture(FurnitureData item) =>
        OverlappingNeighbor(item, new PlacementFootprint(item)) != null;

    FurnitureData OverlappingNeighbor(FurnitureData item, PlacementFootprint footprint)
    {
        foreach (var other in data.furniture)
            if (other != item && !other.removed && footprint.Overlaps(footprint.center, new PlacementFootprint(other), 0))
                return other;
        return null;
    }

    bool HasFurnitureOverlap() => data.furniture.Exists(f => !f.removed && OverlapsPlacedFurniture(f));

    void PlacementNotice(string text)
    {
        message = text;
        lastMessage = null; // Show the notice again when an identical action is retried.
    }

    bool AcceptFootprint(FurnitureData item, float x, float z, float yaw, float width, float depth)
    {
        if (item.removed) return true;
        var other = OverlappingNeighbor(item, new PlacementFootprint(x, z, yaw, width, depth));
        if (other == null) return true;
        PlacementNotice(other.name + " 가구와 겹칩니다. 위치나 방향을 바꿔 주세요.");
        return false;
    }

    bool SetFurniturePose(FurnitureData item, float x, float z, float yaw)
    {
        if (!AcceptFootprint(item, x, z, yaw, item.w, item.d)) return false;
        item.x = x; item.z = z; item.yaw = yaw;
        return true;
    }

    bool SetFurnitureSize(FurnitureData item, float width, float depth, float height)
    {
        if ((item.w != width || item.d != depth) && !AcceptFootprint(item, item.x, item.z, item.yaw, width, depth))
            return false;
        item.w = width; item.d = depth; item.h = height;
        return true;
    }

    void AddPlacedFurniture(FurnitureData item, bool keepCatalogOpen = false)
    {
        EndPreviewGesture();
        var preferred = new Vector2(data.w, data.d) * .5f;
        if (!TryFindFreePlacement(item, preferred, out var position)) {
            PlacementNotice("가구를 놓을 빈자리를 찾지 못했습니다. 기존 가구를 옮기거나 방 크기를 확인해 주세요.");
            return;
        }
        item.x = position.x;
        item.z = position.y;
        data.furniture.Add(item);
        selected = data.furniture.Count - 1;
        dirty = true;
        if (keepCatalogOpen) {
            Rebuild();
            message = "";
            UpdateCatalogSelection();
        } else Go(4);
    }

    internal bool TryFindFreePlacement(FurnitureData item, Vector2 preferred, out Vector2 position)
    {
        position = preferred;
        var bounds = new Rect(0, 0, data.w, data.d);
        AnalyzedFloorplan floor = null;
        if (HasAnalyzedPlan) {
            var plan = data.floorplan;
            var region = Array.Find(plan.rooms, r => r.id == data.selectedPlanRoom) ?? plan.rooms[0];
            if (data.furniture.Contains(item)) {
                Vector2 pixel = new Vector2(item.x, item.z) / PlanScale;
                region = Array.Find(plan.rooms, r => FloorplanGeometry.Contains(r.rectangles, pixel.x, pixel.y)) ?? region;
            } else {
                preferred = new Vector2(region.anchorX, region.anchorZ) * PlanScale;
            }
            if (placementFloor == null || placementFloor.rooms[0] != region) {
                placementFloor = new AnalyzedFloorplan { width = plan.width, depth = plan.depth, rooms = new[] { region } };
            }
            floor = placementFloor;
            var min = new Vector2(plan.width, plan.depth);
            var max = Vector2.zero;
            foreach (var r in region.rectangles) {
                min = Vector2.Min(min, new Vector2(r.x, r.z));
                max = Vector2.Max(max, new Vector2(r.x + r.w, r.z + r.d));
            }
            bounds = Rect.MinMaxRect(min.x * PlanScale, min.y * PlanScale, max.x * PlanScale, max.y * PlanScale);
        }

        var shape = new PlacementFootprint(item);
        var minCenter = bounds.min + shape.extent;
        var maxCenter = bounds.max - shape.extent;
        if (minCenter.x > maxCenter.x || minCenter.y > maxCenter.y) return false;
        var occupied = new List<PlacementFootprint>(data.furniture.Count);
        foreach (var other in data.furniture)
            if (!other.removed && other != item) occupied.Add(new PlacementFootprint(other));
        var probe = new FurnitureData { w = item.w, d = item.d, yaw = item.yaw };
        var best = preferred;
        float bestDistance = float.PositiveInfinity;

        void Consider(Vector2 candidate, float gap)
        {
            candidate = Vector2.Min(Vector2.Max(candidate, minCenter), maxCenter);
            float distance = (candidate - preferred).sqrMagnitude;
            if (distance >= bestDistance) return;
            foreach (var other in occupied)
                if (shape.Overlaps(candidate, other, gap)) return;
            probe.x = candidate.x;
            probe.z = candidate.y;
            bool inside = floor != null ? FloorplanGeometry.ContainsFurniture(floor, PlanScale, probe) : FurnitureInsideRoom(probe);
            if (!inside) return;
            best = candidate;
            bestDistance = distance;
        }

        // Try the preferred spot and neighbors first. The bounded grid also finds
        // free patches along irregular room edges, for both small and large plans.
        int stepsX = Mathf.Clamp(Mathf.CeilToInt((maxCenter.x - minCenter.x) / .1f), 1, 48);
        int stepsZ = Mathf.Clamp(Mathf.CeilToInt((maxCenter.y - minCenter.y) / .1f), 1, 48);
        for (int pass = 0; pass < 2; pass++) {
            float gap = pass == 0 ? .15f : 0;
            Consider(preferred, gap);
            if (bestDistance > 0) {
                foreach (var other in occupied) {
                    var offset = shape.extent + other.extent + Vector2.one * (gap + .00001f);
                    Consider(other.center + new Vector2(offset.x, 0), gap);
                    Consider(other.center - new Vector2(offset.x, 0), gap);
                    Consider(other.center + new Vector2(0, offset.y), gap);
                    Consider(other.center - new Vector2(0, offset.y), gap);
                }
                for (int x = 0; x <= stepsX; x++)
                    for (int z = 0; z <= stepsZ; z++)
                        Consider(new Vector2(Mathf.Lerp(minCenter.x, maxCenter.x, (float)x / stepsX),
                                             Mathf.Lerp(minCenter.y, maxCenter.y, (float)z / stepsZ)), gap);
            }
            if (!float.IsPositiveInfinity(bestDistance)) {
                position = best;
                return true;
            }
        }
        return false;
    }
}
