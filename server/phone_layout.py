"""Local multi-furniture handoffs. Coordinates are Unity metres relative to the group pivot."""
from array import array
import bisect
import math
import struct

EPS = 0.00001  # Same contact tolerance (metres) as the Unity placement editor.
MAX_DETAILS = 4 * 1024 * 1024


def number(row, key, low=-200, high=200):
    value = row.get(key) if isinstance(row, dict) else None
    if type(value) not in (float, int) or not low <= value <= high:
        raise ValueError('가구 배치의 위치나 크기 범위를 확인해 주세요.')
    return value


def yaw(row):
    return number(row, 'yaw', -360000, 360000) % 360


def twice_area(poly):
    return sum(x*q[1] - z*q[0] for (x, z), q in zip(poly, poly[1:] + poly[:1]))


def cross(a, b, p):
    return (b[0]-a[0])*(p[1]-a[1]) - (b[1]-a[1])*(p[0]-a[0])


def on_edge(a, b, p):
    return (abs(cross(a, b, p)) <= EPS * math.dist(a, b) and
            min(a[0], b[0])-EPS <= p[0] <= max(a[0], b[0])+EPS and
            min(a[1], b[1])-EPS <= p[1] <= max(a[1], b[1])+EPS)


def intersects(a, b, c, d):
    return ((cross(a, b, c)*cross(a, b, d) < 0 and cross(c, d, a)*cross(c, d, b) < 0)
            or on_edge(a, b, c) or on_edge(a, b, d) or on_edge(c, d, a) or on_edge(c, d, b))


def disjoint_rects(rects):
    events = []
    for i, r in enumerate(rects):
        span = (r['z'], r['z']+r['depth'], i)
        # Neighbouring pixel runs share edges; Unity float conversion may shift an edge by a few ULPs.
        events.extend(((r['x']+EPS*.5, 1, span), (r['x']+r['width']-EPS*.5, 0, span)))
    active = []
    for _, entering, span in sorted(events):
        pos = bisect.bisect_left(active, span)
        if entering:
            if (pos and active[pos-1][1] > span[0]+EPS) or (pos < len(active) and active[pos][0] < span[1]-EPS):
                return False
            active.insert(pos, span)
        else:
            active.pop(pos)
    return True


def checked_floor(floor):
    if not isinstance(floor, dict):
        raise ValueError('배치할 바닥의 외곽이 필요합니다.')
    outline, rects = floor.get('outline'), floor.get('rects')
    if outline is None: outline = []
    if rects is None: rects = []
    if type(outline) is not list or type(rects) is not list or bool(outline) == bool(rects):
        raise ValueError('바닥 범위를 확인해 주세요.')
    if outline:
        if not 3 <= len(outline) <= 256:
            raise ValueError('방 외곽 꼭짓점 수를 확인해 주세요.')
        pts = [(number(p, 'x'), number(p, 'z')) for p in outline]
        edges = list(zip(pts, pts[1:] + pts[:1]))
        if abs(twice_area(pts)) < EPS**2 or any(math.dist(a, b) <= EPS for a, b in edges):
            raise ValueError('방 외곽의 길이와 면적을 확인해 주세요.')
        for i, (a,b) in enumerate(edges):
            for j in range(i+2, len(edges)):
                if (i or j != len(edges)-1) and intersects(a,b,*edges[j]):
                    raise ValueError('방 외곽이 교차합니다.')
        return {'outline':[{'x':x,'z':z} for x,z in pts]}
    if not 1 <= len(rects) <= 16_384:
        raise ValueError('분석한 바닥 영역이 너무 많습니다.')
    cleaned = [{'x':number(r,'x'), 'z':number(r,'z'), 'width':number(r,'width',EPS*2,200),
                'depth':number(r,'depth',EPS*2,200)} for r in rects]
    if not disjoint_rects(cleaned):
        raise ValueError('분석한 바닥 영역의 내부가 겹칩니다.')
    return {'rects':cleaned}


def checked_handoff_layout(layout, raw):
    """Validate consecutive face slices. A vertex must belong to only one furniture instance."""
    if layout is None:
        return None
    items = layout.get('items') if isinstance(layout, dict) else None
    if not isinstance(items, list) or not 2 <= len(items) <= 512:
        raise ValueError('개별 편집에 필요한 가구 목록을 확인해 주세요.')
    _, vertices, triangles = struct.unpack_from('<4sII', raw)
    owners = array('H', [0]) * vertices
    faces = memoryview(raw)[12 + 12*vertices:]
    cleaned = []
    cursor = 0
    for index, item in enumerate(items, 1):
        if not isinstance(item, dict):
            raise ValueError('가구 정보를 확인해 주세요.')
        first, count = item.get('firstTriangle'), item.get('triangleCount')
        if type(first) is not int or type(count) is not int or first != cursor or count < 1 or first+count > triangles:
            raise ValueError('가구 메시의 삼각형 범위가 맞지 않습니다.')
        name = item.get('name')
        if not isinstance(name, str) or not 1 <= len(name.strip()) <= 240 or any(ord(c) < 32 for c in name):
            raise ValueError('배치한 가구의 이름을 확인해 주세요.')
        for (vertex,) in struct.iter_unpack('<I', faces[first*12:(first+count)*12]):
            if owners[vertex] and owners[vertex] != index:
                raise ValueError('서로 다른 가구가 같은 메시 정점을 공유합니다.')
            owners[vertex] = index
        cursor += count
        cleaned.append({'name':name.strip(), 'firstTriangle':first, 'triangleCount':count,
                        'x':number(item,'x'), 'z':number(item,'z'), 'yaw':yaw(item),
                        'width':number(item,'width',0.001,100), 'depth':number(item,'depth',0.001,100)})
    if cursor != triangles:
        raise ValueError('전체 가구 메시의 삼각형이 포함되어야 합니다.')
    return {'items':cleaned, 'floor':checked_floor(layout.get('floor'))}
