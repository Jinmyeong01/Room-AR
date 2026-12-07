import simd

@main
enum FloorChecks {
    static func main() {
        typealias Floor = FloorPlacement
        precondition(Floor.decision(surface: .other, height: 0.55, lowestVisible: nil) == .reject)
        precondition(Floor.decision(surface: .unclassified, height: 0.55, lowestVisible: 0.01) == .reject)
        precondition(Floor.decision(surface: .floor, height: 0.55, lowestVisible: 0.01) == .reject)
        precondition(Floor.decision(surface: .unclassified, height: 0.55, lowestVisible: 0.55) == .askUser)
        precondition(Floor.decision(surface: .unclassified, height: 0.02, lowestVisible: 0) == .askUser)
        precondition(Floor.decision(surface: .floor, height: 0.02, lowestVisible: 0) == .accept)
        precondition(Floor.decision(surface: .floor, height: .nan, lowestVisible: 0) == .reject)

        // Aim at a bed 60 cm above the floor. The placement projects below the bed along
        // the same line of sight. Moving the camera changes X/Z while preserving floor Y.
        let camera = SIMD3<Float>(0,1.6,0), mattress = SIMD3<Float>(0.4,0.6,-1.0)
        let direction = simd_normalize(mattress-camera)
        let target = Floor.target(origin: camera, direction: direction, height: 0)!
        precondition(target.y == 0 && abs(target.x - 0.64) < 0.001 && abs(target.z + 1.6) < 0.001)
        let repositioned = Floor.target(origin: camera + SIMD3(0.7,0,-0.2), direction: direction, height: 0)!
        precondition(repositioned.y == target.y && abs(repositioned.x - target.x - 0.7) < 0.001)
        precondition(Floor.target(origin: camera, direction: SIMD3(0,0,-1), height: 0) == nil)
        precondition(Floor.target(origin: camera, direction: SIMD3(0,-0.02,-1), height: 0) == nil)
        precondition(Floor.target(origin: camera, direction: SIMD3(0,1,0), height: 0) == nil)
        precondition(Floor.target(origin: camera, direction: direction, height: 1.8) == nil)
        print("13 floor reference, mattress and reprojection assertions passed")
    }
}
