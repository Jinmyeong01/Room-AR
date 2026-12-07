import Foundation
import SceneKit
import CoreGraphics

@main
struct Colors {
    static func main() throws {
        let root = URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true)
        let files = FileManager.default
        let folders = try files.contentsOfDirectory(at:root,includingPropertiesForKeys:nil).filter {
            files.fileExists(atPath:$0.appendingPathComponent("details.json").path)
        }.sorted { $0.lastPathComponent < $1.lastPathComponent }
        precondition(!folders.isEmpty, "No AR models found")
        let srgb = CGColorSpace(name:CGColorSpace.sRGB)!
        for dir in folders {
            let info = try Data(contentsOf:dir.appendingPathComponent("details.json"))
            let data = try Data(contentsOf:dir.appendingPathComponent("mesh.rmv"))
            let items = try LayoutScene(details:info,mesh:data).items
            for item in items {
                let geometry = SceneGeometry.geometry(for:item)
                var counts = Array(repeating:0,count:item.palette.count)
                if item.faceMaterials.isEmpty { counts[0] = item.indices.count/3 }
                else { for slot in item.faceMaterials { counts[Int(slot)] += 1 } }
                let used = counts.indices.filter { counts[$0] > 0 }
                precondition(geometry.elements.count == used.count && geometry.materials.count == used.count)
                for (i,slot) in used.enumerated() {
                    let rawColor = geometry.materials[i].diffuse.contents as! CGColor
                    let color = rawColor.converted(to:srgb,intent:.defaultIntent,options:nil)!
                    let channels = color.components!.prefix(3).map { UInt32(($0*255).rounded()) }
                    let rgb = channels[0]<<16 | channels[1]<<8 | channels[2]
                    precondition(rgb == item.palette[slot])
                    precondition(geometry.elements[i].primitiveCount == counts[slot])
                }
            }
            print("\(dir.lastPathComponent): SceneKit material RGB and face counts match for \(items.count) item(s)")
        }
    }
}
