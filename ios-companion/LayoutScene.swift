import Foundation
import simd

struct LayoutPose: Equatable {
    var x: Float
    var z: Float
    var yaw: Float
}

struct LayoutItem {
    let label: String
    let pose: LayoutPose
    let width: Float
    let depth: Float
    let vertices: [SIMD3<Float>]
    let indices: [UInt32]
    let palette: [UInt32]
    let faceMaterials: [UInt8]
}

private struct InvalidLayout: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

private typealias Point = SIMD2<Double>
private let epsilon = 0.00001

private struct FloorPoint: Decodable {
    let x, z: Double
    var point: Point { Point(x, z) }
}

private struct FloorRect: Decodable {
    let x, z, width, depth: Double
    var endX: Double { x + width }
    var endZ: Double { z + depth }
}

private struct WireFloor: Decodable {
    let outline: [FloorPoint]?
    let rects: [FloorRect]?
}

private struct WireItem: Decodable {
    let name: String
    let firstTriangle, triangleCount: Int
    let x, z, yaw, width, depth: Float
    var pose: LayoutPose { LayoutPose(x: x, z: z, yaw: yaw) }
}

private struct WireLayout: Decodable {
    let items: [WireItem]
    let floor: WireFloor
}

private struct WireAppearance: Decodable {
    let palette: [String]
    let faceMaterials: String
    func validated(triangles: Int) throws -> ([UInt32],[UInt8]) {
        let bad = InvalidLayout("가구의 부위별 색 정보를 확인해 주세요.")
        guard (1...256).contains(palette.count) else { throw bad }
        let colors = try palette.map { value -> UInt32 in
            guard value.first == "#", value.utf8.count == 7,
                  value.dropFirst().allSatisfy({ $0.isHexDigit }), let rgb = UInt32(value.dropFirst(), radix:16) else { throw bad }
            return rgb
        }
        if colors.count == 1 {
            guard faceMaterials.isEmpty else { throw bad }
            return (colors,[])
        }
        guard faceMaterials.utf8.count == 4*((triangles+2)/3), let slots = Data(base64Encoded:faceMaterials),
              slots.count == triangles, slots.allSatisfy({ Int($0) < colors.count }) else { throw bad }
        return (colors,Array(slots))
    }
}

private struct Details: Decodable {
    let name: String
    let modelCredit: String?
    let widthMm, depthMm, heightMm: Int
    let layout: WireLayout?
    let appearance: WireAppearance?
}

private func cross(_ a: Point, _ b: Point) -> Double { a.x * b.y - a.y * b.x }

private func onSegment(_ p: Point, _ a: Point, _ b: Point) -> Bool {
    abs(cross(b-a, p-a)) <= epsilon * simd_length(b-a)
        && p.x >= min(a.x,b.x)-epsilon && p.x <= max(a.x,b.x)+epsilon
        && p.y >= min(a.y,b.y)-epsilon && p.y <= max(a.y,b.y)+epsilon
}

private func insidePolygon(_ p: Point, _ polygon: [Point]) -> Bool {
    var inside = false
    var a = polygon[polygon.count - 1]
    for b in polygon {
        if onSegment(p, a, b) { return true }
        if (a.y > p.y) != (b.y > p.y) && p.x < a.x + (p.y-a.y)*(b.x-a.x)/(b.y-a.y) {
            inside.toggle()
        }
        a = b
    }
    return inside
}

private func area(_ polygon: [Point]) -> Double {
    guard var previous = polygon.last else { return 0 }
    var sum = 0.0
    for p in polygon {
        sum += cross(previous, p)
        previous = p
    }
    return abs(sum) * 0.5
}

private struct Footprint {
    let center, right, forward: Point
    let w, d: Double

    init(_ item: LayoutItem, _ pose: LayoutPose) {
        let radians = Double(pose.yaw) * .pi / 180
        center = Point(Double(pose.x), Double(pose.z))
        right = Point(cos(radians), -sin(radians))
        forward = Point(sin(radians), cos(radians))
        w = Double(item.width) / 2
        d = Double(item.depth) / 2
    }

    var corners: [Point] {
        let u = right*w, v = forward*d
        return [center-u-v, center+u-v, center+u+v, center-u+v]
    }

    func radius(on axis: Point) -> Double {
        w * abs(simd_dot(right,axis)) + d * abs(simd_dot(forward,axis))
    }

    func overlaps(_ b: Footprint) -> Bool {
        for axis in [right,forward,b.right,b.forward] {
            if abs(simd_dot(b.center-center, axis)) >= radius(on: axis) + b.radius(on: axis) - epsilon { return false }
        }
        return true
    }

    // An inward notch can intersect a box whose four corners are all inside.
    func wallCrossesInterior(from a: Point, to b: Point) -> Bool {
        var enter = 0.0, leave = 1.0
        for (axis, extent) in [(right,w-epsilon),(forward,d-epsilon)] {
            let start = simd_dot(a-center,axis), delta = simd_dot(b-a,axis)
            if abs(delta) < 1e-12 {
                if abs(start) >= extent { return false }
            } else {
                let t0 = (-extent-start)/delta, t1 = (extent-start)/delta
                enter = max(enter, min(t0,t1))
                leave = min(leave, max(t0,t1))
                if leave <= enter { return false }
            }
        }
        return leave > enter
    }
}

private enum Floor {
    case polygon([Point])
    case rectangles([FloorRect])

    init(_ wire: WireFloor) throws {
        let outline = wire.outline ?? [], rects = wire.rects ?? []
        if (3...256).contains(outline.count), rects.isEmpty,
           outline.allSatisfy({ abs($0.x) <= 200 && abs($0.z) <= 200 }) {
            let points = outline.map(\.point)
            guard area(points) > epsilon*epsilon else { throw InvalidLayout("방 외곽의 면적을 확인해 주세요.") }
            for i in points.indices {
                let a = points[i], b = points[(i+1) % points.count]
                guard simd_distance(a,b) > epsilon else { throw InvalidLayout("방 외곽에 길이가 없는 벽이 있습니다.") }
                for j in (i+1)..<points.count where j != i+1 && !(i == 0 && j == points.count-1) {
                    let c = points[j], d = points[(j+1) % points.count]
                    if (cross(b-a,c-a)*cross(b-a,d-a) < 0 && cross(d-c,a-c)*cross(d-c,b-c) < 0)
                        || onSegment(c,a,b) || onSegment(d,a,b) || onSegment(a,c,d) || onSegment(b,c,d) {
                        throw InvalidLayout("방 외곽이 교차합니다.")
                    }
                }
            }
            self = .polygon(points)
        } else if outline.isEmpty, (1...16_384).contains(rects.count),
                  rects.allSatisfy({abs($0.x) <= 200 && abs($0.z) <= 200 &&
                      (0.00002...200).contains($0.width) && (0.00002...200).contains($0.depth)}) {
            guard Floor.disjoint(rects) else { throw InvalidLayout("분석한 바닥 영역이 겹칩니다.") }
            self = .rectangles(rects)
        } else { throw InvalidLayout("배치의 바닥 범위를 확인해 주세요.") }
    }

    private static func disjoint(_ rects: [FloorRect]) -> Bool {
        // Only neighbours in Z can conflict when inserting a vertical interval into a valid active set.
        var events = [(Double, Bool, Int)]()
        for (i,r) in rects.enumerated() {
            events.append((r.x+epsilon/2,true,i))
            events.append((r.endX-epsilon/2,false,i))
        }
        events.sort { $0.0 == $1.0 ? (!$0.1 && $1.1) : $0.0 < $1.0 }
        var active = [Int]()
        for (_, entering, i) in events {
            let r = rects[i]
            var low = 0, high = active.count
            while low < high {
                let mid = (low+high)/2, j = active[mid]
                if rects[j].z < r.z || (rects[j].z == r.z && j < i) { low = mid+1 } else { high = mid }
            }
            if entering {
                if low > 0 && rects[active[low-1]].endZ > r.z+epsilon { return false }
                if low < active.count && rects[active[low]].z < r.endZ-epsilon { return false }
                active.insert(i, at: low)
            } else {
                guard low < active.count && active[low] == i else { return false }
                active.remove(at: low)
            }
        }
        return true
    }

    func contains(_ box: Footprint) -> Bool {
        let corners = box.corners
        switch self {
        case .polygon(let polygon):
            guard corners.allSatisfy({ insidePolygon($0, polygon) }) else { return false }
            var a = polygon[polygon.count-1]
            for b in polygon {
                if box.wallCrossesInterior(from: a, to: b) { return false }
                a = b
            }
            return true
        case .rectangles(let rects):
            let minPoint = corners.reduce(corners[0], simd_min), maxPoint = corners.reduce(corners[0], simd_max)
            var covered = 0.0
            for r in rects where r.x < maxPoint.x && r.endX > minPoint.x && r.z < maxPoint.y && r.endZ > minPoint.y {
                var polygon = corners
                for (axis, edge, sign) in [(0,r.x,1.0),(0,r.endX,-1.0),(1,r.z,1.0),(1,r.endZ,-1.0)] {
                    guard var a = polygon.last else { break }
                    var result = [Point]()
                    var da = (a[axis]-edge)*sign
                    for b in polygon {
                        let db = (b[axis]-edge)*sign
                        if (da < 0) != (db < 0) { result.append(a+(b-a)*(da/(da-db))) }
                        if db >= 0 { result.append(b) }
                        a = b; da = db
                    }
                    polygon = result
                }
                covered += area(polygon)
            }
            return 4*box.w*box.d-covered <= epsilon*((maxPoint.x-minPoint.x)+(maxPoint.y-minPoint.y))
        }
    }
}

struct LayoutScene {
    let name: String
    let credit: String?
    let items: [LayoutItem]
    private let floor: Floor?

    init(details: Data, mesh: Data) throws {
        guard details.count <= 4*1024*1024 else { throw InvalidLayout("가구 편집 정보가 너무 큽니다.") }
        let info: Details
        do { info = try JSONDecoder().decode(Details.self, from: details) }
        catch { throw InvalidLayout("QR의 가구 정보를 읽지 못했습니다.") }
        guard !info.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, info.name.count <= 240,
              (info.modelCredit?.count ?? 0) <= 32_768,
              [info.widthMm, info.depthMm, info.heightMm].allSatisfy({ (1...100_000).contains($0) }) else {
            throw InvalidLayout("가구 이름이나 치수를 확인해 주세요.")
        }
        name = info.name; credit = info.modelCredit
        floor = try info.layout.map { try Floor($0.floor) }
        items = try mesh.withUnsafeBytes { (raw: UnsafeRawBufferPointer) -> [LayoutItem] in
            func word(_ offset: Int) -> UInt32 {
                UInt32(littleEndian: raw.loadUnaligned(fromByteOffset: offset, as: UInt32.self))
            }
            guard raw.count >= 12, word(0) == 0x31564d52 else { throw InvalidLayout("RMV1 가구 메시를 확인해 주세요.") }
            let nv = Int(word(4)), nt = Int(word(8))
            guard (3...500_000).contains(nv), (1...1_000_000).contains(nt), raw.count == 12+12*(nv+nt) else {
                throw InvalidLayout("가구 메시 크기가 맞지 않습니다.")
            }
            let (palette, faceMaterials) = try info.appearance?.validated(triangles: nt) ?? ([UInt32(0x8c9187)], [])
            let width = Float(info.widthMm)/1000, depth = Float(info.depthMm)/1000, height = Float(info.heightMm)/1000
            let single = WireItem(name: info.name, firstTriangle: 0, triangleCount: nt, x: 0, z: 0, yaw: 0, width: width, depth: depth)
            let entries = info.layout?.items ?? [single]
            if info.layout != nil && !(2...512).contains(entries.count) { throw InvalidLayout("가구 목록의 개수를 확인해 주세요.") }
            var next = 0, totals = [String:Int]()
            for e in entries {
                guard !e.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, e.name.count <= 240,
                      e.firstTriangle == next, e.triangleCount > 0,
                      e.triangleCount <= nt-next, abs(e.x) <= 200, abs(e.z) <= 200, abs(e.yaw) <= 360000,
                      (0.001...100).contains(e.width), (0.001...100).contains(e.depth) else {
                    throw InvalidLayout("가구별 메시 범위와 배치를 확인해 주세요.")
                }
                next += e.triangleCount; totals[e.name,default:0] += 1
            }
            guard next == nt else { throw InvalidLayout("가구별 메시 범위가 전체 메시와 맞지 않습니다.") }
            var points = [SIMD3<Float>]()
            var low = SIMD3<Float>(repeating: .infinity), high = SIMD3<Float>(repeating: -.infinity)
            points.reserveCapacity(nv)
            for i in 0..<nv {
                let offset = 12+i*12
                let p = SIMD3(Float(bitPattern:word(offset)),Float(bitPattern:word(offset+4)),Float(bitPattern:word(offset+8)))
                guard abs(p.x) <= 100, abs(p.y) <= 100, abs(p.z) <= 100 else { throw InvalidLayout("가구 정점의 위치가 잘못되었습니다.") }
                points.append(p); low = simd_min(low,p); high = simd_max(high,p)
            }
            let spans = high-low
            guard spans.x >= 0.00001, spans.y >= 0.00001, spans.z >= 0.00001 else { throw InvalidLayout("부피가 없는 가구 메시입니다.") }
            let pivot = SIMD3((low.x+high.x)*0.5,low.y,(low.z+high.z)*0.5)
            let scale = SIMD3(width,height,depth)/spans
            let faceOffset = 12+12*nv
            var seen = [String:Int](), items = [LayoutItem]()
            var owner = [Int16](repeating:-1,count:nv), local = [UInt32](repeating:0,count:nv)
            for (index,e) in entries.enumerated() {
                let angle = e.yaw * .pi / 180, c = cos(angle), s = sin(angle)
                var vertices = [SIMD3<Float>](), indices = [UInt32]()
                indices.reserveCapacity(e.triangleCount*3)
                for face in e.firstTriangle..<(e.firstTriangle+e.triangleCount) {
                    for corner in [0,2,1] { // Mirroring Z reverses triangle winding.
                        let source = Int(word(faceOffset+12*face+4*corner))
                        guard source < nv, owner[source] == -1 || owner[source] == Int16(index) else {
                            throw InvalidLayout("서로 다른 가구의 메시 정점이 섞였습니다.")
                        }
                        if owner[source] == -1 {
                            var p = points[source]
                            if info.layout == nil { p = (p-pivot)*scale }
                            // Multi-item meshes already include their authored placement in metres.
                            // Undo the initial Unity yaw here; the SceneKit node supplies the full pose.
                            let dx = p.x-e.x, dz = p.z-e.z
                            let localPoint = SIMD3(c*dx-s*dz, p.y, -(s*dx+c*dz))
                            owner[source] = Int16(index); local[source] = UInt32(vertices.count)
                            vertices.append(localPoint)
                        }
                        indices.append(local[source])
                    }
                }
                seen[e.name,default:0] += 1
                let label = totals[e.name] == 1 ? e.name : "\(e.name) \(seen[e.name]!)"
                items.append(LayoutItem(label:label,pose:e.pose,width:e.width,depth:e.depth,vertices:vertices,indices:indices,
                    palette:palette,faceMaterials:faceMaterials.isEmpty ? [] : Array(faceMaterials[e.firstTriangle..<(e.firstTriangle+e.triangleCount)])))
            }
            return items
        }
    }

    func issue(index: Int, pose: LayoutPose, poses: [LayoutPose]) -> String? {
        guard items.indices.contains(index), poses.count == items.count, pose.x.isFinite, pose.z.isFinite, pose.yaw.isFinite else {
            return "선택한 가구의 위치를 확인해 주세요."
        }
        let proposed = Footprint(items[index], pose)
        if let floor, !floor.contains(proposed) { return "가구 전체를 방 바닥 안에 놓아 주세요." }
        for j in items.indices where j != index {
            if proposed.overlaps(Footprint(items[j],poses[j])) { return items[j].label + " 가구와 겹칩니다." }
        }
        return nil
    }
}
