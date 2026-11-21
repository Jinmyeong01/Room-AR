"""Conservative raster cleanup for a development preview, not measured geometry.

The CNN predictions and opening marker masks remain untouched. Write a new JSON
and explicit change maps so morphology and opening clearance can be reviewed.
"""
import argparse
import copy
import json
import math
from pathlib import Path

import cv2
import numpy as np
from PIL import Image



def remove_small(mask, minimum):
    count, labels, stats, _ = cv2.connectedComponentsWithStats(mask.astype(np.uint8), connectivity=8)
    keep = np.zeros(count, dtype=np.uint8)
    keep[1:] = (stats[1:, cv2.CC_STAT_AREA] >= minimum).astype(np.uint8)
    return keep[labels]


def snap_near_axes(points, tolerance):
    """Snap only nearly horizontal/vertical edges; leave oblique walls oblique."""
    points = points.reshape(-1, 2).astype(float)
    if len(points) < 3:
        return np.rint(points).astype(np.int32).reshape(-1, 1, 2)
    result = points.copy()
    for axis in (0, 1):
        parent = list(range(len(points)))
        def find(i):
            while parent[i] != i:
                parent[i] = parent[parent[i]]
                i = parent[i]
            return i
        for i in range(len(points)):
            j = (i + 1) % len(points)
            change = np.abs(points[j] - points[i])
            if change[axis] <= tolerance and change[1-axis] >= max(4, 4 * change[axis]):
                parent[find(j)] = find(i)
        for root in set(find(i) for i in range(len(points))):
            members = [i for i in range(len(points)) if find(i) == root]
            result[members, axis] = np.median(points[members, axis])
    return np.rint(result).astype(np.int32).reshape(-1, 1, 2)


def simplify(mask, epsilon):
    contours, hierarchy = cv2.findContours(mask, cv2.RETR_TREE, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return mask.copy()
    simplified = []
    for contour in contours:
        candidate = cv2.approxPolyDP(contour, epsilon, True)
        if len(candidate) < 3:
            candidate = contour
        simplified.append(snap_near_axes(candidate, epsilon))
    target = np.zeros_like(mask)
    # Filled contour tree preserves room holes and nested components.
    cv2.drawContours(target, simplified, -1, 1, thickness=cv2.FILLED, hierarchy=hierarchy)
    return target


def opening_guard(openings, normal_padding):
    """Extend each footprint through wall thickness, without moving its marker.

    This is a bounded preview heuristic. It does not infer door swings or sill
    heights. Tiny detections are still protected by the original opening mask.
    """
    guard = openings.astype(np.uint8).copy()
    count, labels, stats, _ = cv2.connectedComponentsWithStats(guard, connectivity=8)
    for label in range(1, count):
        if stats[label, cv2.CC_STAT_AREA] < 8:
            continue
        ys, xs = np.where(labels == label)
        points = np.column_stack((xs, ys)).astype(np.float32)
        box = cv2.boxPoints(cv2.minAreaRect(points))
        edges = np.roll(box, -1, axis=0) - box
        tangent = edges[np.argmax(np.linalg.norm(edges, axis=1))]
        norm = np.linalg.norm(tangent)
        if norm < 1:
            continue
        tangent /= norm
        # Tiny segmentation slopes should not rotate an otherwise axis-aligned opening.
        if abs(tangent[0]) < 0.15: tangent = np.array([0., 1.])
        elif abs(tangent[1]) < 0.15: tangent = np.array([1., 0.])
        normal = np.array([-tangent[1], tangent[0]])
        # Tiny two-column projections do not need a BLAS matrix multiply.
        a, b = (points * tangent).sum(axis=1), (points * normal).sum(axis=1)
        a0, a1 = a.min() - 0.5, a.max() + 0.5
        b0, b1 = b.min() - normal_padding, b.max() + normal_padding
        polygon = np.array([tangent*a0+normal*b0, tangent*a1+normal*b0,
                            tangent*a1+normal*b1, tangent*a0+normal*b1])
        cv2.fillPoly(guard, [np.rint(polygon).astype(np.int32)], 1)
    return guard


def cleanup_wall(raw_wall, door, window):
    raw = raw_wall.astype(np.uint8)
    size_factor = max(raw.shape) / 1527.0
    radius = max(1, min(3, round(2 * size_factor)))
    epsilon = max(1.0, min(3.0, 3 * size_factor))
    # Reject small, detached wall patches (including dimension-label artifacts).
    # This is resolution-relative, not an inferred physical measurement.
    minimum = max(8, round(400 * size_factor * size_factor))
    kernel = np.ones((2*radius+1, 2*radius+1), np.uint8)
    # Padding avoids artificial erosion at the edge of a cropped input image.
    pad = 2*radius+2
    padded = np.pad(raw, pad, mode="edge")
    opened = cv2.morphologyEx(padded, cv2.MORPH_OPEN, kernel)[pad:-pad, pad:-pad]
    filtered = remove_small(opened, minimum)
    full_wall = simplify(filtered, epsilon)
    distance = cv2.distanceTransform(filtered, cv2.DIST_L2, 5)
    normal_padding = max(2, min(12, int(math.ceil(np.percentile(distance[distance > 0], 75))))) if filtered.any() else 2
    guard = opening_guard(door | window, normal_padding)
    final = remove_small((full_wall & (1-guard)).astype(np.uint8), minimum).astype(bool)
    if np.any(final & (door | window)):
        raise AssertionError("Opening pixels have been blocked")
    settings = {"opening_kernel_size": 2*radius+1, "contour_epsilon_pixels": epsilon,
                "minimum_component_area_pixels": minimum,
                "opening_normal_padding_pixels": normal_padding,
                "opening_rule": "Keep original markers; extend cut through wall thickness; no door/window height inference"}
    return final, guard.astype(bool), settings

