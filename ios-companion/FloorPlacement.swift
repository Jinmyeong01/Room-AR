import simd

enum FloorPlacement {
    enum Surface { case floor, unclassified, other }
    enum Decision { case accept, askUser, reject }

    /// The input height is from the first visible horizontal surface along the ray.
    static func decision(surface: Surface, height: Float, lowestVisible: Float?) -> Decision {
        guard height.isFinite, surface != .other else { return .reject }
        // Small variations are common while ARKit refines two pieces of the same floor.
        if let lowestVisible, height > lowestVisible + 0.08 { return .reject }
        return surface == .floor ? .accept : .askUser
    }

    /// Intersect a camera ray with the confirmed floor, including spots hidden by a real object.
    static func target(origin: SIMD3<Float>, direction: SIMD3<Float>, height: Float) -> SIMD3<Float>? {
        guard origin.y > height, direction.y < -0.01 else { return nil }
        let t = (height - origin.y) / direction.y
        let point = origin + direction * t
        guard simd_distance(point, origin) <= 10 else { return nil }
        return SIMD3(point.x, height, point.z)
    }
}
