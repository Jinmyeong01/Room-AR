import UIKit

@main
final class CameraApp: UIResponder, UIApplicationDelegate {
    func application(_ application: UIApplication, configurationForConnecting session: UISceneSession,
                     options: UIScene.ConnectionOptions) -> UISceneConfiguration {
        let configuration = UISceneConfiguration(name: "Camera", sessionRole: session.role)
        configuration.delegateClass = CameraScene.self
        return configuration
    }
}

final class CameraScene: UIResponder, UIWindowSceneDelegate {
    var window: UIWindow?
    private let camera = CameraViewController()

    func scene(_ scene: UIScene, willConnectTo session: UISceneSession,
               options connectionOptions: UIScene.ConnectionOptions) {
        guard let scene = scene as? UIWindowScene else { return }
        let window = UIWindow(windowScene: scene)
        window.rootViewController = camera
        self.window = window
        window.makeKeyAndVisible()
        if let url = connectionOptions.urlContexts.first?.url { camera.open(url.absoluteString) }
    }

    func scene(_ scene: UIScene, openURLContexts contexts: Set<UIOpenURLContext>) {
        if let url = contexts.first?.url { camera.open(url.absoluteString) }
    }

    func sceneDidEnterBackground(_ scene: UIScene) { camera.suspendCamera() }
    func sceneWillEnterForeground(_ scene: UIScene) { camera.resumeCamera() }
}
