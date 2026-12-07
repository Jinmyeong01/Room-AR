using System;
using UnityEngine;

public partial class RoomPrototype
{
    WeakReference<RoomData> deletionProject;
    FurnitureData deletedFurniture;
    int deletionIndex, deletionRevision;

    bool CanUndoCatalogDeletion => deletedFurniture != null && dirty &&
        deletionRevision == data.layoutRevision &&
        deletionProject.TryGetTarget(out var project) && ReferenceEquals(project, data);

    void DeleteCatalogSelection()
    {
        if (screen != 3 && screen != 4) return;
        EndPreviewGesture();
        if (SelectedFurniture == null) return;

        deletionProject = new WeakReference<RoomData>(data);
        deletionRevision = data.layoutRevision;
        deletionIndex = selected;
        deletedFurniture = SelectedFurniture;
        data.furniture.RemoveAt(selected);

        // Prefer the next visible instance. Hidden items may still be edited or deleted.
        selected = data.furniture.FindIndex(deletionIndex, item => !item.removed);
        if (selected < 0) selected = data.furniture.FindLastIndex(item => !item.removed);
        if (selected < 0) selected = Mathf.Min(deletionIndex, data.furniture.Count - 1);
        RefreshAfterFurnitureDeletion(deletedFurniture.name + " 가구를 이 배치에서 삭제했습니다.");
    }

    void UndoCatalogDeletion()
    {
        if (screen != 3 && screen != 4) return;
        EndPreviewGesture();
        if (!CanUndoCatalogDeletion) return;
        if (!deletedFurniture.removed && OverlapsPlacedFurniture(deletedFurniture)) {
            PlacementNotice("삭제 전 위치에 다른 가구가 있습니다. 자리를 비운 뒤 다시 시도해 주세요.");
            return;
        }

        var restored = deletedFurniture;
        selected = Mathf.Min(deletionIndex, data.furniture.Count);
        data.furniture.Insert(selected, restored);
        deletedFurniture = null;
        deletionProject = null;
        RefreshAfterFurnitureDeletion(restored.name + " 가구를 삭제 전 위치에 복원했습니다.");
    }

    void RefreshAfterFurnitureDeletion(string notice)
    {
        dirty = true;
        Rebuild();
        if (screen == 3) UpdateCatalogSelection();
        else RefreshEditorSelection();
        PlacementNotice(notice);
    }
}
