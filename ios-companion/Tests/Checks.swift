import Foundation
import simd

@main
struct Checks {
    static var checks = 0

    static func require(_ value: Bool, _ description: String) {
        precondition(value, description)
        checks += 1
    }

    static func rejects(_ description: String, _ body: () throws -> Void) {
        do { try body(); preconditionFailure(description) }
        catch { checks += 1 }
    }

    static func word(_ value: UInt32, _ bytes: inout Data) {
        var little = value.littleEndian
        withUnsafeBytes(of: &little) { bytes.append(contentsOf: $0) }
    }

    static func converted(_ local: SIMD3<Float>, _ p: LayoutPose) -> SIMD3<Float> {
        // An independent implementation of SceneKit's right-handed node transform.
        let orientation = simd_quatf(angle: -p.yaw * .pi/180, axis: SIMD3<Float>(0,1,0))
        return orientation.act(local) + SIMD3<Float>(p.x,0,-p.z)
    }

    static func main() throws {
        let local: [SIMD3<Float>] = [SIMD3(-0.5,0,-0.25),SIMD3(0.5,0,-0.25),
                                      SIMD3(0.1,0.77,0.25),SIMD3(-0.4,0,0.25)]
        let original = [LayoutPose(x:-1,z:0,yaw:0),LayoutPose(x:1,z:0,yaw:90)]
        let faces = [0,1,2, 3,2,1, 3,0,2, 0,3,1]
        var bytes = Data()
        for n: UInt32 in [0x31564d52,8,8] { word(n,&bytes) }
        var entries = [[String:Any]]()
        var actual = [SIMD3<Float>]()
        for (i,p) in original.enumerated() {
            let yaw = p.yaw * .pi/180
            for v in local {
                let x = cos(yaw)*v.x + sin(yaw)*v.z + p.x, z = -sin(yaw)*v.x + cos(yaw)*v.z + p.z
                for value in [x,v.y,z] { word(value.bitPattern, &bytes) }
                actual.append(SIMD3(x,v.y,-z))
            }
            entries.append(["name":"식탁 의자","firstTriangle":i*4,"triangleCount":4,
                            "x":p.x,"z":p.z,"yaw":p.yaw,"width":1.0,"depth":0.5])
        }
        for i in 0..<2 { for v in faces { word(UInt32(4*i+v),&bytes) } }
        func points(_ pairs: [(Double,Double)]) -> [[String:Double]] { pairs.map { ["x":$0.0,"z":$0.1] } }
        let rectangle = ["outline":points([(-3,-3),(3,-3),(3,3),(-3,3)])]
        func details(_ floor: [String:Any]?, entries: [[String:Any]], appearance: [String:Any]? = nil) throws -> Data {
            var json: [String:Any] = ["name":"테스트 배치","modelCredit":"원작자","widthMm":2800,"depthMm":1000,"heightMm":770]
            if let appearance { json["appearance"] = appearance }
            if let floor { json["layout"] = ["items":entries,"floor":floor] }
            return try JSONSerialization.data(withJSONObject: json)
        }

        let data = try details(rectangle,entries:entries)
        let scene = try LayoutScene(details:data,mesh:bytes)
        require(scene.name == "테스트 배치" && scene.credit == "원작자","User-facing handoff metadata")
        require(scene.items.map(\.label) == ["식탁 의자 1","식탁 의자 2"],"Separate duplicate instances")
        require(scene.items.map(\.pose) == original,"Recorded positions and different initial yaws")
        let slots:[UInt8] = [0,1,0,1,1,0,1,0]
        let wire:[String:Any] = ["palette":["#f0eeea","#181818"],"faceMaterials":Data(slots).base64EncodedString()]
        let colored = try LayoutScene(details:try details(rectangle,entries:entries,appearance:wire),mesh:bytes)
        require(colored.items.allSatisfy { $0.palette == [0xf0eeea,0x181818] } &&
                colored.items[0].faceMaterials == [0,1,0,1] && colored.items[1].faceMaterials == [1,0,1,0],
                "Each furniture instance receives its own original-order per-face palette")
        rejects("Out-of-range face material") {
            _ = try LayoutScene(details:try details(rectangle,entries:entries,appearance:[
                "palette":["#ffffff","#000000"],"faceMaterials":Data(repeating:2,count:8).base64EncodedString()]),mesh:bytes)
        }
        var posed = original
        for (i,item) in scene.items.enumerated() {
            require(item.vertices.count == 4 && item.indices.count == 12,"Independent geometry")
            let reversed = [0,2,1, 3,1,2, 3,2,0, 0,1,3]
            for (a,b) in zip(item.indices,reversed) {
                let initial = converted(item.vertices[Int(a)], item.pose)
                require(simd_distance(initial,actual[i*4+b]) < 0.00001, "Initial measured geometry, axis and triangle winding")
            }
        }
        posed[1] = LayoutPose(x:1.25,z:1,yaw:135)
        require(scene.issue(index:1,pose:posed[1],poses:original) == nil,"The selected instance can move and rotate")
        require(posed[0] == original[0] && scene.items[0].pose == original[0], "Other instance is unchanged")
        require(scene.issue(index:1,pose:LayoutPose(x:0,z:0,yaw:0),poses:original) == nil,"Touching edges")
        require(scene.issue(index:1,pose:LayoutPose(x:0,z:0,yaw:45),poses:original)?.contains("겹") == true,"Rotated footprint collision")
        require(scene.issue(index:1,pose:LayoutPose(x:2.6,z:2.8,yaw:45),poses:original)?.contains("바닥") == true,"Corner overhang")

        let notch = ["outline":points([(-3,-3),(3,-3),(3,3),(0.1,3),(0.1,0),(-0.1,0),(-0.1,3),(-3,3)])]
        let concave = try LayoutScene(details:details(notch,entries:entries),mesh:bytes)
        require(concave.issue(index:1,pose:LayoutPose(x:0,z:1,yaw:0),poses:original) != nil,
                "A concave notch crosses the chair even when all corners are inside")
        func rect(_ x:Double,_ z:Double,_ w:Double,_ d:Double) -> [String:Double] {
            ["x":x,"z":z,"width":w,"depth":d]
        }
        let strips = [rect(-3,-3,6,3.9),rect(-3,0.9,2.9,0.2),rect(0.1,0.9,2.9,0.2),rect(-3,1.1,6,1.9)]
        let tiled = try LayoutScene(details:details(["rects":strips],entries:entries),mesh:bytes)
        require(tiled.issue(index:1,pose:LayoutPose(x:0,z:1,yaw:45),poses:original) != nil,"Hole in analyzed floor")
        require(tiled.issue(index:1,pose:LayoutPose(x:1.5,z:1,yaw:45),poses:original) == nil,"Adjacent floor runs")

        let single = try LayoutScene(details:details(nil,entries:[]),mesh:bytes)
        require(single.items.count == 1 && single.items[0].label == "테스트 배치","Old group/single handoffs")
        let vertices = single.items[0].vertices
        let low = vertices.reduce(vertices[0],simd_min), high = vertices.reduce(vertices[0],simd_max)
        require(simd_distance(high-low,SIMD3<Float>(2.8,0.77,1.0)) < 0.00001 && abs(low.y) < 0.00001,
                "Single item is normalized to millimetre dimensions on the ground")

        var invalid = entries
        invalid[1]["firstTriangle"] = 0
        rejects("Overlapping face slices") { _ = try LayoutScene(details:details(rectangle,entries:invalid),mesh:bytes) }
        rejects("Crossed polygon") { _ = try LayoutScene(details:details(["outline":points([(-2,-2),(2,2),(-2,2),(2,-2)])],entries:entries),mesh:bytes) }
        rejects("Double-counted floor") { _ = try LayoutScene(details:details(["rects":strips+[strips[0]]],entries:entries),mesh:bytes) }
        rejects("Invalid mesh length") { _ = try LayoutScene(details:data,mesh:bytes.dropLast()) }
        var badIndices = bytes
        let shared = 12+8*12+4*12
        badIndices.replaceSubrange(shared..<(shared+4),with:[UInt8](repeating:0,count:4))
        rejects("Cross-instance mesh indices") { _ = try LayoutScene(details:data,mesh:badIndices) }
        print("\(checks) iOS layout checks passed")
    }
}
