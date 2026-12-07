import UIKit
import ARKit
import AVFoundation
import SceneKit
import simd

@MainActor
final class CameraViewController: UIViewController, ARSCNViewDelegate {
    private let camera = ARSCNView(frame: .zero)
    private let landing = UIStackView(), panel = UIStackView(), header = UIStackView()
    private let address = UITextField(), intro = UILabel(), note = UILabel(), reticle = UILabel()
    private let fetchButton = UIButton(type: .system), startButton = UIButton(type: .system)
    private let chooseButton = UIButton(type: .system), moveButton = UIButton(type: .system)
    private let rotateButton = UIButton(type: .system), cancelButton = UIButton(type: .system)
    private let directionButton = UIButton(type: .system), creditButton = UIButton(type: .system)
    private let exitButton = UIButton(type: .system)
    private let titleLabel = UILabel()
    private let green = UIColor(red: 0.08, green: 0.32, blue: 0.23, alpha: 1)
    private let selectedColor = UIColor(red: 0.30, green: 0.83, blue: 0.65, alpha: 1)

    private var loadTask: Task<Void,Never>?, loadID = UUID()
    private var sceneData: LayoutScene?, nodes: [SCNNode] = [], poses: [LayoutPose] = []
    private let group = SCNNode()
    private var originalMaterials = [[SCNMaterial]]()
    private let invalidMaterial: SCNMaterial = {
        let material = SCNMaterial()
        material.isDoubleSided = true; material.lightingModel = .lambert
        material.diffuse.contents = UIColor.systemRed
        return material
    }()
    private var anchor: ARAnchor?, selected: Int?, moving = false
    private var hasPlaced = false
    private var isUsingCamera = false, wantsCamera = false
    private var resetWorldOnRun = true, sessionInterrupted = false
    private var recoveryMessage: String?, anchorMissingSince: TimeInterval?
    private var orientationMask = UIInterfaceOrientationMask.allButUpsideDown
    private var timer: CADisplayLink?, lastTick = 0.0, validTarget = false
    override var supportedInterfaceOrientations: UIInterfaceOrientationMask { orientationMask }
    override var preferredStatusBarStyle: UIStatusBarStyle { isUsingCamera ? .lightContent : .default }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .systemBackground
        camera.scene = SCNScene()
        camera.delegate = self
        camera.automaticallyUpdatesLighting = true
        camera.autoenablesDefaultLighting = true
        camera.isHidden = true
        camera.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(camera)
        NSLayoutConstraint.activate([camera.leadingAnchor.constraint(equalTo: view.leadingAnchor),
                                    camera.trailingAnchor.constraint(equalTo: view.trailingAnchor),
                                    camera.topAnchor.constraint(equalTo: view.topAnchor),
                                    camera.bottomAnchor.constraint(equalTo: view.bottomAnchor)])
        camera.addGestureRecognizer(UITapGestureRecognizer(target: self, action: #selector(tapCamera(_:))))
        setupLanding()
        setupOverlay()
        refreshButtons()
    }

    private func button(_ b: UIButton, _ title: String, action: @escaping () -> Void) {
        var config = UIButton.Configuration.filled()
        config.title = title
        config.baseBackgroundColor = green
        config.cornerStyle = .capsule
        b.configuration = config
        b.addAction(UIAction { _ in action() }, for: .touchUpInside)
        b.heightAnchor.constraint(greaterThanOrEqualToConstant: 40).isActive = true
    }

    private func setupLanding() {
        landing.axis = .vertical; landing.spacing = 12
        titleLabel.text = "내 방에 가구 놓기"; titleLabel.font = .preferredFont(forTextStyle: .title1)
        intro.text = "Mac에서 배치 전체 AR의 QR을 여세요. 같은 Wi-Fi에서 QR 링크를 붙여넣어도 됩니다."
        intro.font = .preferredFont(forTextStyle: .body); intro.numberOfLines = 0
        intro.textColor = .secondaryLabel
        address.placeholder = "Mac의 배치 QR 링크"
        address.textContentType = .URL; address.keyboardType = .URL
        address.autocorrectionType = .no; address.autocapitalizationType = .none; address.borderStyle = .roundedRect
        address.accessibilityLabel = "배치 QR 주소"
        address.returnKeyType = .go
        address.addAction(UIAction { [weak self] _ in self?.open(self?.address.text ?? "") }, for: .editingDidEndOnExit)
        address.addAction(UIAction { [weak self] _ in self?.changedAddress() }, for: .editingChanged)
        button(fetchButton, "가구 불러오기") { [weak self] in self?.open(self?.address.text ?? "") }
        button(startButton, "카메라 AR 시작") { [weak self] in self?.startCamera() }
        [titleLabel,intro,address,fetchButton,startButton].forEach { landing.addArrangedSubview($0) }
        let scroll = UIScrollView()
        scroll.translatesAutoresizingMaskIntoConstraints = false; view.addSubview(scroll)
        let safe = view.safeAreaLayoutGuide
        NSLayoutConstraint.activate([scroll.leadingAnchor.constraint(equalTo: safe.leadingAnchor),
                                     scroll.trailingAnchor.constraint(equalTo: safe.trailingAnchor),
                                     scroll.topAnchor.constraint(equalTo: safe.topAnchor),
                                     scroll.bottomAnchor.constraint(equalTo: view.keyboardLayoutGuide.topAnchor)])
        scroll.keyboardDismissMode = .onDrag
        landing.translatesAutoresizingMaskIntoConstraints = false
        scroll.addSubview(landing)
        let content = scroll.contentLayoutGuide, frame = scroll.frameLayoutGuide
        let ideal = landing.widthAnchor.constraint(equalTo: frame.widthAnchor,constant: -40)
        ideal.priority = .defaultHigh
        NSLayoutConstraint.activate([landing.topAnchor.constraint(equalTo: content.topAnchor,constant: 24),
                                     landing.bottomAnchor.constraint(equalTo: content.bottomAnchor,constant: -18),
                                     landing.centerXAnchor.constraint(equalTo: frame.centerXAnchor),
                                     content.widthAnchor.constraint(equalTo: frame.widthAnchor),
                                     landing.widthAnchor.constraint(lessThanOrEqualTo: frame.widthAnchor, constant: -40),
                                     landing.widthAnchor.constraint(lessThanOrEqualToConstant: 540), ideal])
    }

    private func setupOverlay() {
        header.axis = .horizontal; header.spacing = 6
        button(exitButton, "나가기") { [weak self] in self?.leaveCamera() }
        button(directionButton, "화면 방향") {}
        directionButton.showsMenuAsPrimaryAction = true
        directionButton.menu = UIMenu(children: [
            ("자동 회전",UIInterfaceOrientationMask.allButUpsideDown),
            ("세로 보기",.portrait), ("가로 보기",.landscape)
        ].map { name, mask in UIAction(title: name) { [weak self] _ in self?.changeOrientation(mask) } })
        button(creditButton, "모델 출처") { [weak self] in self?.showCredit() }
        [exitButton,directionButton,creditButton].forEach { header.addArrangedSubview($0) }

        note.font = .preferredFont(forTextStyle: .callout); note.numberOfLines = 3
        note.textColor = .white
        panel.axis = .vertical; panel.spacing = 6; panel.isLayoutMarginsRelativeArrangement = true
        panel.layoutMargins = UIEdgeInsets(top: 8,left: 12,bottom: 8,right: 12)
        panel.backgroundColor = UIColor.black.withAlphaComponent(0.74)
        panel.layer.cornerRadius = 14
        button(chooseButton, "편집 대상") {}
        chooseButton.showsMenuAsPrimaryAction = true
        button(moveButton, "여기에 놓기") { [weak self] in self?.primary() }
        button(rotateButton, "45° 회전") { [weak self] in self?.rotate() }
        button(cancelButton, "취소") { [weak self] in
            guard let self else { return }
            if self.moving { self.cancelMove() } else { self.clearFloor() }
        }
        let actions = UIStackView(arrangedSubviews: [moveButton,rotateButton,cancelButton])
        actions.axis = .horizontal; actions.spacing = 6; actions.distribution = .fillEqually
        [note,chooseButton,actions].forEach { panel.addArrangedSubview($0) }
        reticle.text = "⊕"; reticle.font = .systemFont(ofSize: 30, weight: .medium)
        reticle.textColor = .white; reticle.layer.shadowOpacity = 0.9; reticle.layer.shadowRadius = 2
        reticle.isAccessibilityElement = false
        for v in [header,panel,reticle] as [UIView] {
            v.translatesAutoresizingMaskIntoConstraints = false; view.addSubview(v)
        }
        let safe = view.safeAreaLayoutGuide
        NSLayoutConstraint.activate([header.topAnchor.constraint(equalTo: safe.topAnchor,constant: 5),
                                     header.leadingAnchor.constraint(equalTo: safe.leadingAnchor,constant: 8),
                                     header.trailingAnchor.constraint(lessThanOrEqualTo: safe.trailingAnchor,constant: -8),
                                     panel.bottomAnchor.constraint(equalTo: safe.bottomAnchor,constant: -6),
                                     panel.leadingAnchor.constraint(equalTo: safe.leadingAnchor,constant: 10),
                                     panel.trailingAnchor.constraint(equalTo: safe.trailingAnchor,constant: -10),
                                     reticle.centerXAnchor.constraint(equalTo: camera.centerXAnchor),
                                     reticle.centerYAnchor.constraint(equalTo: camera.centerYAnchor)])
    }

    private func changedAddress() {
        if !isUsingCamera {
            loadTask?.cancel(); loadID = UUID(); wantsCamera = false
            sceneData = nil; nodes = []; poses = []
            fetchButton.isEnabled = true; startButton.isHidden = true
        }
    }

    func open(_ input: String) {
        loadViewIfNeeded()
        if isUsingCamera { leaveCamera() }
        changedAddress()
        view.endEditing(true)
        let link: HandoffLink
        do { link = try HandoffLink(input) }
        catch { intro.text = error.localizedDescription; return }
        address.text = link.base.absoluteString
        intro.text = "선택한 배치와 가구를 가져오는 중입니다…"; fetchButton.isEnabled = false
        let id = loadID
        loadTask = Task { [weak self] in
            do {
                let loaded = try await Handoff.read(link)
                guard let self, !Task.isCancelled, id == self.loadID else { return }
                self.sceneData = loaded
                self.poses = loaded.items.map(\.pose)
                self.titleLabel.text = loaded.name
                self.intro.text = loaded.items.count > 1
                  ? "카메라로 바닥에 배치 전체를 놓은 뒤 가구를 눌러 옮길 수 있습니다. 변경은 이번 카메라 세션에 적용됩니다."
                  : "실제 바닥을 비춘 뒤 모델을 놓으세요."
                self.fetchButton.isEnabled = true; self.refreshButtons()
            } catch {
                guard let self, id == self.loadID, !Task.isCancelled else { return }
                self.intro.text = error.localizedDescription; self.fetchButton.isEnabled = true
            }
        }
    }

    private func startCamera() {
        guard sceneData != nil, !wantsCamera else { return }
        guard ARWorldTrackingConfiguration.isSupported else { intro.text = "ARKit 세계 추적을 지원하는 실제 iPhone에서 열어 주세요."; return }
        view.endEditing(true); wantsCamera = true
        Task { [weak self] in
            let allowed = await AVCaptureDevice.requestAccess(for: .video)
            guard let self, self.wantsCamera, let layout = self.sceneData else { return }
            guard allowed else {
                self.wantsCamera = false
                self.intro.text = "설정에서 Room-AR 카메라의 카메라 접근을 허용한 뒤 다시 열어 주세요."
                return
            }
            self.isUsingCamera = true; self.resetWorldOnRun = true; self.recoveryMessage = nil; self.sessionInterrupted = false
            self.poses = layout.items.map(\.pose); self.selected = nil; self.moving = false
            self.nodes = layout.items.enumerated().map { i,item in
                let node = SCNNode(geometry: SceneGeometry.geometry(for: item))
                node.name = "roomar-item-\(i)"
                self.group.addChildNode(node)
                return node
            }
            self.originalMaterials = self.nodes.map { $0.geometry?.materials ?? [] }
            for i in self.nodes.indices { self.applyPose(i,self.poses[i]); self.tint(i) }
            self.refreshMenu(); self.refreshButtons(); self.setNeedsStatusBarAppearanceUpdate()
            self.note.text = "휴대폰을 천천히 움직여 실제 방 바닥을 인식시켜 주세요."
            self.resumeCamera()
        }
    }

    private func changeOrientation(_ mask: UIInterfaceOrientationMask) {
        orientationMask = mask; setNeedsUpdateOfSupportedInterfaceOrientations()
        view.window?.windowScene?.requestGeometryUpdate(.iOS(interfaceOrientations: mask)) { [weak self] _ in
            Task { @MainActor in self?.note.text = "시스템의 화면 방향 고정을 해제한 뒤 휴대폰을 돌려 주세요." }
        }
    }

    private func showCredit() {
        guard let credit = sceneData?.credit else { return }
        let controller = UIAlertController(title: "모델 출처",message: credit,preferredStyle: .alert)
        controller.addAction(UIAlertAction(title: "닫기",style: .default)); present(controller,animated: true)
    }

    private func refreshMenu() {
        guard let data = sceneData else { return }
        var actions = [UIAction(title: "배치 전체", state: selected == nil ? .on : .off) { [weak self] _ in self?.select(nil) }]
        for (i,item) in data.items.enumerated() {
            actions.append(UIAction(title: item.label, state: selected == i ? .on : .off) { [weak self] _ in self?.select(i) })
        }
        chooseButton.menu = UIMenu(children: actions)
        chooseButton.configuration?.title = "편집 대상 · " + (selected.map { data.items[$0].label } ?? "배치 전체")
    }
    private func select(_ index: Int?) {
        cancelMove(); let old = selected; selected = index
        if let old { tint(old) }; if let index { tint(index) }
        refreshMenu(); refreshButtons()
        note.text = index.map { (sceneData?.items[$0].label ?? "가구") + " 선택됨" } ?? "배치 전체를 선택했습니다."
    }
    private func refreshButtons() {
        landing.superview?.isHidden = isUsingCamera
        camera.isHidden = !isUsingCamera; header.isHidden = !isUsingCamera; panel.isHidden = !isUsingCamera
        startButton.isHidden = sceneData == nil
        reticle.isHidden = !isUsingCamera || (hasPlaced && !moving)
        chooseButton.isHidden = !hasPlaced || (sceneData?.items.count ?? 0) < 2
        rotateButton.isHidden = !hasPlaced || moving
        cancelButton.isHidden = anchor == nil
        cancelButton.configuration?.title = moving ? "취소" : "바닥 다시 지정"
        creditButton.isHidden = sceneData?.credit?.isEmpty ?? true
        moveButton.configuration?.title = anchor == nil ? "이 바닥 지정" : ((!hasPlaced || moving) ? "여기에 놓기" : "위치 옮기기")
        moveButton.isEnabled = (!hasPlaced || moving) ? validTarget : tracked
        rotateButton.isEnabled = tracked
        if let message = recoveryMessage, isUsingCamera {
            note.text = message
            moveButton.configuration?.title = "바닥 다시 찾기"
            moveButton.isEnabled = !sessionInterrupted
            rotateButton.isHidden = true; chooseButton.isHidden = true; cancelButton.isHidden = true
            reticle.isHidden = true
        }
    }
    private func tint(_ index: Int, invalid: Bool = false) {
        let node = nodes[index]
        guard let mesh = node.geometry else { return }
        // The shell has its own material, leaving every authored face color intact.
        var outline = node.childNode(withName:"selection-outline",recursively:false)
        if selected == index && outline == nil, let shell = mesh.copy() as? SCNGeometry {
            let material = SCNMaterial()
            material.lightingModel = .constant; material.diffuse.contents = selectedColor
            material.cullMode = .front; material.writesToDepthBuffer = false
            material.shaderModifiers = [.geometry: "_geometry.position.xyz += normalize(_geometry.normal) * 0.005;"]
            shell.materials = Array(repeating:material,count:shell.elements.count)
            let edge = SCNNode(geometry:shell)
            edge.name = "selection-outline"; edge.renderingOrder = 1
            node.addChildNode(edge); outline = edge
        }
        outline?.isHidden = selected != index || invalid
        if invalid {
            if mesh.firstMaterial !== invalidMaterial {
                mesh.materials = Array(repeating:invalidMaterial,count:mesh.elements.count)
            }
        } else if mesh.firstMaterial === invalidMaterial { mesh.materials = originalMaterials[index] }
    }
    private func applyPose(_ i: Int, _ pose: LayoutPose) {
        nodes[i].simdPosition = SIMD3(pose.x,0,-pose.z)
        nodes[i].eulerAngles.y = -pose.yaw * .pi / 180
    }
    private func cancelMove() {
        if moving, let i = selected { applyPose(i,poses[i]); tint(i) }
        moving = false; validTarget = false; refreshButtons()
    }
    private func rotate() {
        guard tracked, hasPlaced, let data = sceneData else { return }
        if let i = selected {
            let p = poses[i], next = LayoutPose(x: p.x,z: p.z,yaw: (p.yaw+45).truncatingRemainder(dividingBy: 360))
            if let reason = data.issue(index: i, pose: next, poses: poses) { note.text = reason; return }
            poses[i] = next; applyPose(i,next)
        } else { group.eulerAngles.y -= .pi / 4 }
    }
    private var tracked: Bool {
        guard isUsingCamera, let frame = camera.session.currentFrame,
              ProcessInfo.processInfo.systemUptime - frame.timestamp < 2 else { return false }
        if case .normal = frame.camera.trackingState { return true }
        return false
    }
    private var center: CGPoint { CGPoint(x: camera.bounds.midX,y: camera.bounds.midY) }
    private struct FloorSample {
        let position: SIMD3<Float>
        let planeID: UUID
        let decision: FloorPlacement.Decision
    }
    private func surface(_ plane: ARPlaneAnchor) -> FloorPlacement.Surface {
        guard plane.alignment == .horizontal else { return .other }
        switch plane.classification {
        case .floor: return .floor
        case .none: return .unclassified
        default: return .other
        }
    }
    private func floorDecision(_ plane: ARPlaneAnchor, at height: Float, frame: ARFrame) -> FloorPlacement.Decision {
        let lowest = frame.anchors.compactMap { anchor -> Float? in
            guard let candidate = anchor as? ARPlaneAnchor, surface(candidate) != .other else { return nil }
            return candidate.transform.columns.3.y
        }.min()
        return FloorPlacement.decision(surface: surface(plane), height: height, lowestVisible: lowest)
    }
    private func sampleFloor(at point: CGPoint) -> FloorSample? {
        guard tracked, let frame = camera.session.currentFrame,
              let query = camera.raycastQuery(from: point, allowing: .existingPlaneGeometry, alignment: .horizontal),
              let hit = camera.session.raycast(query).first, let plane = hit.anchor as? ARPlaneAnchor else { return nil }
        let p = hit.worldTransform.columns.3
        guard p.y < frame.camera.transform.columns.3.y else { return nil }
        let decision = floorDecision(plane, at: p.y, frame: frame)
        guard decision != .reject else { return nil }
        return FloorSample(position: SIMD3(p.x,p.y,p.z), planeID: plane.identifier, decision: decision)
    }
    private func confirmFloor(_ sample: FloorSample) {
        guard tracked, recoveryMessage == nil, anchor == nil, let frame = camera.session.currentFrame,
              let plane = frame.anchors.first(where: { $0.identifier == sample.planeID }) as? ARPlaneAnchor,
              abs(plane.transform.columns.3.y - sample.position.y) <= 0.08,
              floorDecision(plane, at: sample.position.y, frame: frame) != .reject else {
            updateAim(at: center); return
        }
        var transform = matrix_identity_float4x4
        transform.columns.3 = SIMD4(sample.position.x, sample.position.y, sample.position.z, 1)
        let reference = ARAnchor(name: "Room-AR placement", transform: transform)
        validTarget = false; group.isHidden = true
        anchor = reference; anchorMissingSince = nil; camera.session.add(anchor: reference)
        note.text = "바닥 높이를 고정했습니다. 배치의 중심을 놓을 곳을 비추세요."
        refreshButtons()
    }
    private func chooseFloor() {
        guard let sample = sampleFloor(at: center), presentedViewController == nil else { return }
        if sample.decision == .accept { confirmFloor(sample); return }
        let ask = UIAlertController(title: "중앙 표시가 실제 방 바닥에 있나요?",
            message: "표시한 면의 종류를 확인하지 못했습니다. 침대나 탁자 위라면 취소하고 노출된 바닥을 비춰 주세요.",
            preferredStyle: .alert)
        ask.addAction(UIAlertAction(title: "취소", style: .cancel))
        ask.addAction(UIAlertAction(title: "바닥으로 지정", style: .default) { [weak self] _ in self?.confirmFloor(sample) })
        present(ask, animated: true)
    }
    private func floorTarget(at point: CGPoint) -> SIMD3<Float>? {
        guard tracked, let parent = group.parent,
              let ray = camera.raycastQuery(from: point, allowing: .existingPlaneGeometry, alignment: .horizontal)
        else { return nil }
        return FloorPlacement.target(origin: ray.origin, direction: ray.direction, height: parent.simdWorldPosition.y)
    }
    private func candidate(at hit: SIMD3<Float>, item: Int) -> LayoutPose? {
        guard group.parent != nil else { return nil }
        let local = group.simdConvertPosition(hit,from: nil)
        guard abs(local.y) <= 0.15 else { return nil }
        return LayoutPose(x: local.x,z: -local.z,yaw: poses[item].yaw)
    }
    private func primary() {
        if recoveryMessage != nil {
            guard !sessionInterrupted else { return }
            resetPlacement()
            return
        }
        if anchor == nil { chooseFloor(); return }
        if hasPlaced && !moving {
            moving = true; validTarget = false; updateAim(at: center); refreshButtons(); return
        }
        confirm(at: center)
    }
    private func confirm(at point: CGPoint) {
        guard recoveryMessage == nil else { return }
        guard let hit = floorTarget(at: point), let data = sceneData else { updateAim(at: point); return }
        if let i = selected, hasPlaced {
            guard let p = candidate(at: hit,item: i) else { note.text = "처음 놓은 방 바닥과 같은 높이를 비춰 주세요."; return }
            if let problem = data.issue(index: i,pose: p,poses: poses) { note.text = problem; tint(i,invalid: true); return }
            poses[i] = p; applyPose(i,p); tint(i)
        } else {
            guard let parent = group.parent else { return }
            let local = parent.simdConvertPosition(hit, from: nil)
            group.simdPosition = SIMD3(local.x,0,local.z)
            group.isHidden = false
            hasPlaced = true
        }
        moving = false; validTarget = false; refreshButtons()
        note.text = selected == nil ? "가구를 눌러 선택하거나 편집 대상에서 고르세요." : "선택한 가구를 옮겼습니다."
    }
    @objc private func tapCamera(_ recognizer: UITapGestureRecognizer) {
        guard recoveryMessage == nil else { return }
        let point = recognizer.location(in: camera)
        guard anchor != nil else { return }
        if !hasPlaced || moving { confirm(at: point); return }
        guard tracked, nodes.count > 1 else { return }
        let opts: [SCNHitTestOption: Any] = [.backFaceCulling: false, .searchMode: SCNHitTestSearchMode.all.rawValue]
        for hit in camera.hitTest(point,options: opts) {
            if let i = nodes.firstIndex(where: { $0 === hit.node }) { select(i); return }
        }
    }
    private func updateAim(at point: CGPoint) {
        guard !hasPlaced || moving else { return }
        validTarget = false
        if anchor == nil {
            guard let sample = sampleFloor(at: point) else {
                note.text = "침대 옆이나 문가의 드러난 바닥에 중앙 표시를 맞추고 천천히 비춰 주세요."
                return
            }
            validTarget = true
            note.text = sample.decision == .accept ? "방 바닥이 감지됐습니다. ‘이 바닥 지정’을 눌러 높이를 고정하세요."
                : "중앙 표시가 실제 바닥 위인지 확인하고 ‘이 바닥 지정’을 누르세요."
            return
        }
        guard let hit = floorTarget(at: point) else {
            if let i = selected { applyPose(i,poses[i]); tint(i) }
            note.text = "휴대폰을 아래로 기울여 배치할 위치를 가리켜 주세요."
            return
        }
        if let i = selected, let data = sceneData, hasPlaced {
            guard let p = candidate(at: hit,item: i) else {
                applyPose(i,poses[i]); tint(i); note.text = "처음 놓은 방 바닥과 같은 높이를 비춰 주세요."; return
            }
            let problem = data.issue(index: i,pose: p,poses: poses)
            applyPose(i,p); tint(i,invalid: problem != nil)
            if let problem { note.text = problem; return }
        }
        validTarget = true
        note.text = moving && selected != nil ? "지정한 바닥 높이에서 가구를 놓을 위치를 고르세요."
            : "배치의 중심을 놓을 곳을 가리킨 뒤 ‘여기에 놓기’를 누르세요."
    }
    @objc private func tick(_ link: CADisplayLink) {
        guard link.timestamp - lastTick > 0.08 else { return }
        lastTick = link.timestamp
        guard recoveryMessage == nil else { refreshButtons(); return }
        if let anchor {
            if let anchorNode = camera.node(for: anchor) {
                anchorMissingSince = nil
                if group.parent !== anchorNode { anchorNode.addChildNode(group) }
            } else if tracked {
                if let since = anchorMissingSince, link.timestamp - since > 4 {
                    requireRecovery("방의 기준점을 찾을 수 없습니다. 바닥을 다시 찾아 배치를 놓아 주세요.")
                    return
                }
                if anchorMissingSince == nil { anchorMissingSince = link.timestamp }
            }
        }
        updateAim(at: center); refreshButtons()
    }
    func suspendCamera() {
        guard isUsingCamera else { return }
        timer?.invalidate(); timer = nil; camera.session.pause(); camera.isPlaying = false
    }
    func resumeCamera() {
        guard isUsingCamera, timer == nil else { return }
        let config = ARWorldTrackingConfiguration(); config.planeDetection = [.horizontal]
        let options: ARSession.RunOptions = resetWorldOnRun ? [.resetTracking, .removeExistingAnchors] : []
        resetWorldOnRun = false; camera.isPlaying = true
        camera.session.run(config, options: options)
        let link = CADisplayLink(target: self, selector: #selector(tick(_:)))
        link.preferredFramesPerSecond = 15; link.add(to: .main,forMode: .common); timer = link
    }
    private func requireRecovery(_ message: String) {
        guard isUsingCamera else { return }
        cancelMove()
        recoveryMessage = message; refreshButtons()
    }

    private func clearFloor() {
        if let anchor { camera.session.remove(anchor: anchor) }
        anchor = nil; anchorMissingSince = nil; hasPlaced = false
        group.removeFromParentNode(); group.simdPosition = .zero; group.isHidden = true
        if let selected { self.selected = nil; tint(selected) }
        moving = false; validTarget = false
        refreshMenu(); refreshButtons()
    }
    private func resetPlacement() {
        suspendCamera()
        recoveryMessage = nil; clearFloor()
        resetWorldOnRun = true; resumeCamera()
    }
    nonisolated func renderer(_ renderer: SCNSceneRenderer, nodeFor anchor: ARAnchor) -> SCNNode? {
        anchor.name == "Room-AR placement" ? SCNNode() : nil
    }
    nonisolated func sessionWasInterrupted(_ session: ARSession) {
        Task { @MainActor [weak self] in
            guard let self, self.isUsingCamera else { return }
            self.sessionInterrupted = true
            self.requireRecovery("카메라가 일시 중단되었습니다.")
        }
    }
    nonisolated func sessionInterruptionEnded(_ session: ARSession) {
        Task { @MainActor [weak self] in
            guard let self, self.isUsingCamera else { return }
            self.sessionInterrupted = false
            self.requireRecovery("카메라가 준비됐습니다. 실제 바닥을 다시 찾아 배치를 놓아 주세요.")
        }
    }
    nonisolated func session(_ session: ARSession, didFailWithError error: Error) {
        Task { @MainActor [weak self] in
            guard let self, self.isUsingCamera else { return }
            self.sessionInterrupted = false
            self.requireRecovery("카메라 추적에 실패했습니다. 밝고 무늬가 있는 바닥에서 다시 시도해 주세요.")
        }
    }
    private func leaveCamera() {
        suspendCamera(); isUsingCamera = false; wantsCamera = false
        if let anchor { camera.session.remove(anchor: anchor) }
        anchor = nil; selected = nil; moving = false; hasPlaced = false; validTarget = false
        group.removeFromParentNode(); group.eulerAngles = SCNVector3Zero
        nodes.forEach { $0.removeFromParentNode() }; nodes = []
        if orientationMask != .allButUpsideDown { changeOrientation(.allButUpsideDown) }
        refreshButtons(); setNeedsStatusBarAppearanceUpdate()
    }
}
