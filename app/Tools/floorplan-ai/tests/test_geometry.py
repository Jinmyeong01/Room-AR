import sys
from pathlib import Path
import unittest
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from analyze import rectangles, geometry, restore_original_grid


def restore(rects, shape):
    h, w = shape
    result = np.zeros(shape, bool)
    for r in rects:
        result[h-r['z']-r['d']:h-r['z'], r['x']:r['x']+r['w']] = True
    return result


class GeometryTests(unittest.TestCase):
    def test_original_grid_restoration_preserves_discrete_labels(self):
        rooms=np.array([[0,2,4],[5,6,7]],np.uint8)
        icons=np.array([[0,1,2],[2,1,0]],np.uint8)
        actual_rooms, actual_icons=restore_original_grid(rooms,icons,(9,4))
        np.testing.assert_array_equal(actual_rooms,rooms.repeat(2,axis=0).repeat(3,axis=1))
        np.testing.assert_array_equal(actual_icons,icons.repeat(2,axis=0).repeat(3,axis=1))
        np.testing.assert_array_equal(restore_original_grid(rooms,icons,(3,2))[0],rooms)

    def test_rectangles_preserve_holes_and_disjoint_parts(self):
        mask = np.zeros((20, 30), bool)
        mask[2:17, 3:18] = True
        mask[6:14, 8:14] = False
        mask[2:5, 25:29] = True
        np.testing.assert_array_equal(mask, restore(rectangles(mask), mask.shape))

    def test_random_roundtrip(self):
        rng = np.random.default_rng(104)
        for _ in range(10):
            mask = rng.random((24, 32)) > .6
            np.testing.assert_array_equal(mask, restore(rectangles(mask), mask.shape))

    def test_empty_is_rejected(self):
        with self.assertRaisesRegex(ValueError, '벽과 실내'):
            geometry(np.zeros((100, 100), np.uint8), np.zeros((100, 100), np.uint8))

    def test_crop_rooms_and_openings(self):
        rooms = np.zeros((120, 160), np.uint8)
        rooms[15:105, 25:145] = 2
        rooms[22:98, 32:80] = 4
        rooms[22:98, 87:138] = 5
        icons = np.zeros_like(rooms)
        icons[50:64, 80:87] = 2
        result, wall, _, _ = geometry(rooms, icons)
        self.assertGreater(result['cropX'], 0)
        self.assertGreater(result['cropY'], 0)
        self.assertEqual(len(result['rooms']), 2)
        doors = restore(result['doors'], wall.shape)
        self.assertFalse(np.any(doors & wall))
        self.assertLess(result['width'], rooms.shape[1])
        for region in result['rooms']:
            mask = restore(region['rectangles'], wall.shape)
            self.assertTrue(mask[int(wall.shape[0]-region['anchorZ']), int(region['anchorX'])])
        np.testing.assert_array_equal(wall, restore(result['wall'], wall.shape))


if __name__ == '__main__':
    unittest.main()
