import Foundation
import SceneKit
import simd
import CoreGraphics

enum SceneGeometry {
    /// Vertices are already in right-handed metres, around this instance’s own floor pivot.
    static func geometry(for item: LayoutItem) -> SCNGeometry {
        let vertices = item.vertices
        var normals = Array(repeating: SIMD3<Float>.zero, count: vertices.count)
        for j in stride(from: 0, to: item.indices.count, by: 3) {
            let a = Int(item.indices[j]), b = Int(item.indices[j+1]), c = Int(item.indices[j+2])
            let normal = simd_cross(vertices[b]-vertices[a], vertices[c]-vertices[a])
            normals[a] += normal
            normals[b] += normal
            normals[c] += normal
        }
        for j in normals.indices {
            let length = simd_length(normals[j])
            normals[j] = length > 0 ? normals[j] / length : SIMD3<Float>(0,1,0)
        }
        func source(_ array: [SIMD3<Float>], semantic: SCNGeometrySource.Semantic) -> SCNGeometrySource {
            let data = array.withUnsafeBytes { Data($0) }
            return SCNGeometrySource(data: data, semantic: semantic, vectorCount: array.count,
                                     usesFloatComponents: true, componentsPerVector: 3,
                                     bytesPerComponent: MemoryLayout<Float>.size, dataOffset: 0,
                                     dataStride: MemoryLayout<SIMD3<Float>>.stride)
        }
        var bins = Array(repeating:[UInt32](),count:item.palette.count)
        if item.faceMaterials.isEmpty { bins[0] = item.indices }
        else {
            for (i,slot) in item.faceMaterials.enumerated() {
                bins[Int(slot)].append(contentsOf:item.indices[3*i..<(3*i+3)])
            }
        }
        var elements = [SCNGeometryElement](), materials = [SCNMaterial]()
        for (i,faces) in bins.enumerated() where !faces.isEmpty {
            elements.append(SCNGeometryElement(data: faces.withUnsafeBytes { Data($0) },
                primitiveType:.triangles, primitiveCount:faces.count/3, bytesPerIndex:MemoryLayout<UInt32>.size))
            let rgb = item.palette[i]
            let material = SCNMaterial()
            material.isDoubleSided = true
            material.lightingModel = .lambert
            material.diffuse.contents = CGColor(srgbRed:CGFloat((rgb >> 16) & 255)/255,
                green:CGFloat((rgb >> 8) & 255)/255, blue:CGFloat(rgb & 255)/255, alpha:1)
            materials.append(material)
        }
        let mesh = SCNGeometry(sources:[source(vertices,semantic:.vertex),source(normals,semantic:.normal)],elements:elements)
        mesh.materials = materials
        return mesh
    }
}
