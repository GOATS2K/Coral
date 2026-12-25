import SwiftUI

/// First launch and after signing out: the Coral mark, one glass group, one coral button.
/// This screen is always dark.
struct SignInView: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dynamicTypeSize) private var typeSize
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var server: String
    @State private var username: String
    @State private var password = ""
    @State private var showPassword = false
    @State private var error: SignInError?
    @State private var busy = false
    /// The server lets this device in without a password (local network or Tailscale): Sign in works with only
    /// the server address, like the web and desktop clients.
    @State private var local: Bool
    /// The fields show although the server lets this device in without them: "Use a username and password" was picked,
    /// or the user had typed in them before the server answered.
    @State private var withPassword: Bool
    /// The username filled in at the start, from the last sign-in.
    private let savedUsername: String
    /// False in previews and shots: they keep their starting state.
    private let asksServer: Bool
    @FocusState private var field: Field?
    @Namespace private var ns
    enum Field { case server, username, password }

    /// Which field an error points at (outlined) and the one line under the group.
    struct SignInError { let field: Field?; let message: String }

    /// The app's sign-in screen: the last server, and the last username unless that was a local sign-in.
    init() {
        let d = UserDefaults.standard
        self.init(server: d.string(forKey: "server") ?? "",
                  username: d.bool(forKey: "localSignIn") ? "" : d.string(forKey: "username") ?? "", asksServer: true)
    }

    /// A given state, for previews and shots.
    init(server: String, username: String = "", local: Bool = false, withPassword: Bool = false,
         error: SignInError? = nil, asksServer: Bool = false) {
        self.asksServer = asksServer
        savedUsername = username
        _server = State(initialValue: server)
        _username = State(initialValue: username)
        _local = State(initialValue: local)
        _withPassword = State(initialValue: withPassword)
        _error = State(initialValue: error)
    }

    /// Sign in without a password: the server allows it and the card is in place of the fields.
    private var localSignIn: Bool { local && !withPassword }

    /// Whether the user has typed in Username or Password: then the card leaves the fields alone when the server answers.
    /// A saved username is not typed.
    nonisolated static func typed(username: String, savedUsername: String, password: String) -> Bool {
        !password.isEmpty || !username.isEmpty && username != savedUsername
    }

    // Sign in colours.
    static let coral = Color(uiColor: UIColor(hex: 0xFF6B5E))
    static let onCoral = Color(uiColor: UIColor(hex: 0x10141A))
    static let label = Color(uiColor: UIColor(hex: 0x9AA4B0))
    static let text = Color(uiColor: UIColor(hex: 0xEEF2F6))
    static let alert = Color(uiColor: UIColor(hex: 0xFF9B90))
    /// Accent text over the wash, in coral's hue.
    static let accentText = Color(uiColor: UIColor(hue: 5, saturation: 0.85, lightness: 0.85))

    private var filled: Bool { !server.isEmpty && (localSignIn || !username.isEmpty && !password.isEmpty) }
    /// With the keyboard up, or at the accessibility text sizes, the mark shrinks into a header.
    private var wantsCompact: Bool { field != nil || typeSize.isAccessibilitySize }
    /// The header on screen: `wantsCompact`, with Reduce Motion the large one an update later (see the onChange).
    @State private var compact = false

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                if compact {
                    HStack(spacing: 8) {
                        mark.frame(width: 72, height: 72).padding(.leading, -8)
                        title(28)
                        Spacer(minLength: 0)
                    }
                    .padding(.top, 16)
                    .padding(.bottom, 24)
                    .transition(Self.crossfade)
                } else {
                    VStack(spacing: -8) {
                        mark.frame(width: 176, height: 176)
                            .shadow(color: Self.coral.opacity(0.18), radius: 20, y: 18)
                        title(34)
                    }
                    .padding(.top, 97)
                    .padding(.bottom, 39)
                    // With Reduce Motion the form takes its new place at once, so the large header can't fade out over it.
                    .transition(reduceMotion ? .asymmetric(insertion: Self.crossfade, removal: .identity) : Self.crossfade)
                }
                form
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 16)
        }
        // It scrolls only when the text is too large for the screen.
        .scrollBounceBehavior(.basedOnSize)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background { Background() }
        .animation(reduceMotion ? nil : .spring(response: 0.4, dampingFraction: 0.86), value: compact)
        .animation(reduceMotion ? nil : .easeInOut(duration: 0.2), value: localSignIn)
        .environment(\.colorScheme, .dark)
        .modifier(StatusBarScheme(scheme: .dark))
        .onChange(of: error?.message) { _, message in
            if let message { AccessibilityNotification.Announcement(message).post() }
        }
        .onChange(of: wantsCompact, initial: true) { old, new in
            // The keyboard's slide carries along a layout change made while it closes, also with Reduce Motion on. So
            // with Reduce Motion the large header comes one update later, and the form takes its place at once. The
            // small header comes at once: the keyboard starts to rise only after that update.
            if reduceMotion, old, !new { Task { compact = new } } else { compact = new }
        }
        .onChange(of: server) {
            // Another server: the fields are back until it has answered.
            local = false
            withPassword = false
        }
        .onChange(of: localSignIn) { _, card in
            guard card else { return }
            // The card is in place of the fields: what belongs to them goes.
            if error?.field == .username || error?.field == .password { error = nil }
            if field != .server { field = nil }
        }
        .task(id: server) {
            // Ask once typing pauses. Until the answer, Sign in needs a username and password.
            guard asksServer else { return }
            guard let url = CoralAPI.normalize(server) else { return }
            try? await Task.sleep(for: .milliseconds(400))
            guard !Task.isCancelled else { return }
            let available = await CoralAPI.localSignInAvailable(server: url)
            guard !Task.isCancelled else { return }
            if available, Self.typed(username: username, savedUsername: savedUsername, password: password) { withPassword = true }
            local = available
            if localSignIn {
                AccessibilityNotification.Announcement("Sign in available. No password needed on this network.").post()
            }
        }
    }

    /// The card and the fields crossfade, and so do the large and the small mark. With Reduce Motion nothing slides: the
    /// rest takes its new place at once.
    private static let crossfade = AnyTransition.opacity.animation(.easeInOut(duration: 0.2))

    /// The large and the small header share their mark and title, so these fly between the two. With Reduce Motion each
    /// header has its own, and they fade where they stand.
    private func headerID(_ part: String) -> String { reduceMotion ? "\(part)-\(compact)" : part }

    private var mark: some View {
        Image("coral-mark").resizable().scaledToFit()
            .matchedGeometryEffect(id: headerID("mark"), in: ns)
            .accessibilityHidden(true)
    }

    private func title(_ size: CGFloat) -> some View {
        Text("Coral").font(.system(size: size, weight: .bold)).tracking(-0.02 * size)
            .foregroundStyle(Self.text)
            .matchedGeometryEffect(id: headerID("title"), in: ns)
            .accessibilityAddTraits(.isHeader)
    }

    private var form: some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(spacing: 0) {
                row(.server, icon: "field-server", divider: !localSignIn) {
                    TextField("", text: $server, prompt: prompt("Server"))
                        .keyboardType(.URL).textContentType(.URL).submitLabel(.next).accessibilityIdentifier("server")
                        .onSubmit { field = localSignIn ? nil : .username }
                }
                if !localSignIn {
                    Group {
                        row(.username, icon: "field-user", divider: true) {
                            TextField("", text: $username, prompt: prompt("Username"))
                                .textContentType(.username).submitLabel(.next).accessibilityIdentifier("username")
                                .onSubmit { field = .password }
                        }
                        row(.password, icon: "field-lock", divider: false) {
                            // One field throughout: swapping a SecureField out makes iOS offer to save the password.
                            // Shown, the field's own dots go clear and the text is drawn over it.
                            SecureField("", text: $password, prompt: prompt("Password"))
                                .foregroundStyle(showPassword ? Color.clear : Self.text)
                                .overlay(alignment: .leading) {
                                    if showPassword { Text(password).foregroundStyle(Self.text).lineLimit(1).allowsHitTesting(false).accessibilityHidden(true) }
                                }
                                .accessibilityValue(showPassword ? password : "")
                                .textContentType(.password).submitLabel(.go).accessibilityIdentifier("password")
                                .onSubmit { Task { await signIn() } }
                        } trailing: {
                            Button { showPassword.toggle() } label: {
                                Image(showPassword ? "field-eye-off" : "field-eye").resizable().frame(width: 22, height: 22)
                                    .foregroundStyle(Self.label).frame(width: 44, height: 44)
                            }
                            .buttonStyle(.plain)
                            .padding(.trailing, -6)
                            .accessibilityLabel(showPassword ? "Hide password" : "Show password")
                        }
                    }
                    .transition(Self.crossfade)
                }
            }
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .tint(Self.coral)
            .modifier(GlassGroup())

            if localSignIn { availableCard.padding(.top, 12).transition(Self.crossfade) }

            if let error {
                // 15/20: SF sets 15pt lines about 18pt apart, so 2pt between lines and half of it above and below.
                Text(error.message).font(.subheadline).lineSpacing(2).padding(.vertical, 1).foregroundStyle(Self.alert)
                    .padding(.top, 12).padding(.horizontal, 4)
                    .accessibilityAddTraits(.isStaticText)
                    .accessibilityIdentifier("signin-error")
            }

            Button { Task { await signIn() } } label: {
                HStack(spacing: 10) {
                    if busy { Spinner() }
                    Text(busy ? "Signing in" : "Sign in")
                }
                .font(.headline)
                .foregroundStyle(filled ? Self.onCoral : Self.text.opacity(0.58))
                .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 50)
                .background(Capsule().fill(filled ? Self.coral : Color.white.opacity(0.10)))
                .shadow(color: filled ? Self.coral.opacity(0.35) : .clear, radius: 12, y: 8)
            }
            .buttonStyle(PressStyle())
            .disabled(busy || !filled)
            .padding(.top, 16)

            if local {
                Button { switchFields() } label: {
                    Text(withPassword ? "Sign in without a password" : "Use a username and password")
                        .font(.subheadline).foregroundStyle(Self.accentText).multilineTextAlignment(.center)
                        .padding(.horizontal, 12).frame(minHeight: 44).contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .disabled(busy)
                .frame(maxWidth: .infinity)
                .padding(.top, 8)
            }
        }
    }

    /// In place of Username and Password when the server lets this device in without them.
    private var availableCard: some View {
        HStack(alignment: .firstTextBaseline, spacing: 12) {
            Image(systemName: "lock.open").font(.body).frame(minWidth: 22).foregroundStyle(Self.text)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text("Sign in available").font(.headline).foregroundStyle(Self.text)
                Text("No password needed on this network.").font(.subheadline).foregroundStyle(Self.label)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .padding(.horizontal, 16).padding(.vertical, 14)
        .modifier(GlassGroup())
        .accessibilityElement(children: .combine)
        .accessibilityIdentifier("signin-available")
    }

    /// The glass behind the fields and the card.
    private struct GlassGroup: ViewModifier {
        private let shape = RoundedRectangle(cornerRadius: 16, style: .continuous)
        func body(content: Content) -> some View {
            content.background(shape.fill(Color.white.opacity(0.07)))
                .clipShape(shape)
                .overlay(shape.strokeBorder(Color.white.opacity(0.10), lineWidth: 1))
        }
    }

    private func prompt(_ s: String) -> Text { Text(s).foregroundStyle(Self.label) }

    private func row<C: View>(_ f: Field, icon: String, divider: Bool, @ViewBuilder _ content: () -> C) -> some View {
        row(f, icon: icon, divider: divider, content, trailing: { EmptyView() })
    }

    /// One 52pt row of the group; an error outlines it and puts the warning before any trailing button.
    private func row<C: View, T: View>(_ f: Field, icon: String, divider: Bool, @ViewBuilder _ content: () -> C, @ViewBuilder trailing: () -> T) -> some View {
        let bad = error?.field == f
        return HStack(spacing: 12) {
            Image(icon).resizable().frame(width: 22, height: 22).foregroundStyle(bad ? Self.alert : Self.label)
            HStack(spacing: 0) {
                HStack(spacing: 0) { content() }
                    .font(.body).foregroundStyle(Self.text).focused($field, equals: f)
                    .frame(maxWidth: .infinity, alignment: .leading)
                if bad {
                    Image("field-warning").resizable().frame(width: 20, height: 20).foregroundStyle(Self.alert)
                        .accessibilityLabel("Problem with this field")
                        // 6pt between the warning and a button after it.
                        .padding(.trailing, T.self == EmptyView.self ? 0 : 6)
                }
                trailing()
            }
            .padding(.trailing, 12)
            .padding(.vertical, 6).frame(minHeight: 52)
            .overlay(alignment: .bottom) { if divider { Color.white.opacity(0.14).frame(height: 0.5) } }
        }
        .padding(.leading, 16)
        .contentShape(Rectangle())
        .onTapGesture { field = f }
        .overlay {
            if bad { RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Self.alert, lineWidth: 1.5) }
        }
    }

    /// The button under Sign in: from the card to the fields, or back.
    private func switchFields() {
        if withPassword {
            password = ""
            field = nil
            withPassword = false
        } else {
            withPassword = true
            field = .username
        }
    }

    private func signIn() async {
        guard !busy, filled else { return }
        busy = true
        error = nil
        field = nil
        defer { busy = false }
        guard CoralAPI.normalize(server) != nil else {
            error = SignInError(field: .server, message: "Enter a valid server address")
            return
        }
        let wasLocal = localSignIn, asked = server
        do {
            // With the card showing, a username saved from before stays out of it.
            try await app.signIn(server: server, username: wasLocal ? "" : username, password: wasLocal ? "" : password)
        } catch APIError.unreachable {
            error = SignInError(field: .server, message: "Can’t reach this server")
        } catch APIError.forbidden(let message) where wasLocal {
            // The server refused it after all (it turned local sign-in off, or this address isn't trusted).
            Log.auth.error("local sign in refused: \(message, privacy: .public)")
            // A late refusal says nothing about an address typed since.
            guard server == asked else { return }
            local = false
            self.error = SignInError(field: .password, message: "Enter your username and password")
        } catch APIError.unauthorized {
            error = SignInError(field: .password, message: "Username or password is incorrect")
        } catch APIError.needsSetup {
            error = SignInError(field: .server, message: "This server isn’t set up yet. Finish setting it up in a browser.")
        } catch {
            Log.auth.error("sign in failed: \(error.localizedDescription, privacy: .public)")
            self.error = SignInError(field: nil, message: "Couldn’t sign in. Check the server log.")
        }
    }

    /// The wash: a warm glow from the top over the ground, with the dot grid.
    private struct Background: View {
        var body: some View {
            GeometryReader { g in
                let rx = g.size.width * 1.3, ry = g.size.height * 0.62
                ZStack {
                    Color(uiColor: UIColor(hex: 0x0F1318))
                        .frame(width: g.size.width, height: g.size.height)
                    // CSS radial-gradient(130% 62% at 50% 0%): an ellipse rx × ry centred on the top edge.
                    EllipticalGradient(stops: [.init(color: Color(uiColor: UIColor(hex: 0x4A2420)), location: 0),
                                               .init(color: Color(uiColor: UIColor(hex: 0x2A1A1C)), location: 0.42),
                                               .init(color: Color(uiColor: UIColor(hex: 0x0F1318)), location: 1)],
                                       center: .center, startRadiusFraction: 0, endRadiusFraction: 0.5)
                        .frame(width: 2 * rx, height: 2 * ry)
                        .position(x: g.size.width / 2, y: 0)
                    DotGrid().opacity(0.35)
                }
                .frame(width: g.size.width, height: g.size.height)
                .clipped()
            }
            .ignoresSafeArea()
        }
    }

    /// Signing in: an 18pt ring inside the button.
    private struct Spinner: View {
        @State private var turning = false
        var body: some View {
            ZStack {
                Circle().strokeBorder(SignInView.onCoral.opacity(0.3), lineWidth: 2.5)
                Circle().inset(by: 1.25).trim(from: 0, to: 0.25).stroke(SignInView.onCoral, style: StrokeStyle(lineWidth: 2.5, lineCap: .butt))
                    .rotationEffect(.degrees(turning ? 360 : 0))
            }
            // 18pt plus a 2.5pt border on each side: 23pt outside.
            .frame(width: 23, height: 23)
            .onAppear { withAnimation(.linear(duration: 0.8).repeatForever(autoreverses: false)) { turning = true } }
            .accessibilityHidden(true)
        }
    }
}


#Preview("Empty") { SignInView(server: "").environment(AppModel()) }
#Preview("Local sign-in") { SignInView(server: "http://192.168.1.20:5031", local: true).environment(AppModel()) }
#Preview("Local sign-in, with a password") {
    SignInView(server: "http://192.168.1.20:5031", local: true, withPassword: true).environment(AppModel())
}
#Preview("Local sign-in, large text") {
    SignInView(server: "http://192.168.1.20:5031", local: true).environment(AppModel()).dynamicTypeSize(.accessibility3)
}
#Preview("Local sign-in refused") {
    SignInView(server: "http://192.168.1.20:5031",
               error: .init(field: .password, message: "Enter your username and password")).environment(AppModel())
}
