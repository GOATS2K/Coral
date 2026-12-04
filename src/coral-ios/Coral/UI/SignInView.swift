import SwiftUI

/// First launch and after signing out (canvas R18Login): the Coral mark, one glass group, one coral button.
/// The boards are dark only, so this screen is always dark.
struct SignInView: View {
    @Environment(AppModel.self) private var app
    @State private var server = UserDefaults.standard.string(forKey: "server") ?? ""
    @State private var username = UserDefaults.standard.string(forKey: "username") ?? ""
    @State private var password = ""
    @State private var showPassword = false
    @State private var error: SignInError?
    @State private var busy = false
    @FocusState private var field: Field?
    @Namespace private var ns
    enum Field { case server, username, password }

    /// Which field an error points at (R18LoginError outlines it) and the one line under the group.
    struct SignInError { let field: Field?; let message: String }

    // R18Login colours.
    static let coral = Color(uiColor: UIColor(hex: 0xFF6B5E))
    static let onCoral = Color(uiColor: UIColor(hex: 0x10141A))
    static let label = Color(uiColor: UIColor(hex: 0x9AA4B0))
    static let text = Color(uiColor: UIColor(hex: 0xEEF2F6))
    static let alert = Color(uiColor: UIColor(hex: 0xFF9B90))

    private var filled: Bool { !server.isEmpty && !username.isEmpty && !password.isEmpty }
    /// R18LoginTyping: with the keyboard up the mark shrinks into a header.
    private var compact: Bool { field != nil }

    var body: some View {
        VStack(spacing: 0) {
            if compact {
                HStack(spacing: 8) {
                    mark.frame(width: 72, height: 72).padding(.leading, -8)
                    title(28)
                    Spacer(minLength: 0)
                }
                .padding(.top, 16)
                .padding(.bottom, 24)
            } else {
                VStack(spacing: -8) {
                    mark.frame(width: 176, height: 176)
                        .shadow(color: Self.coral.opacity(0.18), radius: 20, y: 18)
                    title(34)
                }
                .padding(.top, 97)
                .padding(.bottom, 39)
            }
            form
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 16)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background { Background() }
        .ignoresSafeArea(.keyboard)
        .animation(.spring(response: 0.4, dampingFraction: 0.86), value: compact)
        .environment(\.colorScheme, .dark)
        .modifier(StatusBarScheme(scheme: .dark))
    }

    private var mark: some View {
        Image("coral-mark").resizable().scaledToFit()
            .matchedGeometryEffect(id: "mark", in: ns)
            .accessibilityHidden(true)
    }

    private func title(_ size: CGFloat) -> some View {
        Text("Coral").font(.system(size: size, weight: .bold)).tracking(-0.02 * size)
            .foregroundStyle(Self.text)
            .matchedGeometryEffect(id: "title", in: ns)
            .accessibilityAddTraits(.isHeader)
    }

    private var form: some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(spacing: 0) {
                row(.server, icon: "field-server", divider: true) {
                    TextField("", text: $server, prompt: prompt("Server"))
                        .keyboardType(.URL).textContentType(.URL).submitLabel(.next).accessibilityIdentifier("server")
                        .onSubmit { field = .username }
                }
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
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .tint(Self.coral)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Color.white.opacity(0.07)))
            .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Color.white.opacity(0.10), lineWidth: 1))

            if let error {
                // 15/20 like the boards: SF sets 15pt lines about 18pt apart, so 2pt between lines and half of it above and below.
                Text(error.message).font(.system(size: 15)).lineSpacing(2).padding(.vertical, 1).foregroundStyle(Self.alert)
                    .padding(.top, 12).padding(.horizontal, 4)
                    .accessibilityAddTraits(.isStaticText)
            }

            Button { Task { await signIn() } } label: {
                HStack(spacing: 10) {
                    if busy { Spinner() }
                    Text(busy ? "Signing in" : "Sign in")
                }
                .font(.system(size: 17, weight: .semibold))
                .foregroundStyle(filled ? Self.onCoral : Self.text.opacity(0.58))
                .frame(maxWidth: .infinity).frame(height: 50)
                .background(Capsule().fill(filled ? Self.coral : Color.white.opacity(0.10)))
                .shadow(color: filled ? Self.coral.opacity(0.35) : .clear, radius: 12, y: 8)
            }
            .buttonStyle(PressStyle())
            .disabled(busy || !filled)
            .padding(.top, 16)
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
                    .font(.system(size: 17)).foregroundStyle(Self.text).focused($field, equals: f)
                    .frame(maxWidth: .infinity, alignment: .leading)
                if bad {
                    Image("field-warning").resizable().frame(width: 20, height: 20).foregroundStyle(Self.alert)
                        .accessibilityLabel("Problem with this field")
                        // R20LoginWrongPassword: 6pt between the warning and a button after it.
                        .padding(.trailing, T.self == EmptyView.self ? 0 : 6)
                }
                trailing()
            }
            .padding(.trailing, 12)
            .frame(height: 52)
            .overlay(alignment: .bottom) { if divider { Color.white.opacity(0.14).frame(height: 0.5) } }
        }
        .padding(.leading, 16)
        .contentShape(Rectangle())
        .onTapGesture { field = f }
        .overlay {
            if bad { RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Self.alert, lineWidth: 1.5) }
        }
    }

    private func signIn() async {
        guard !busy, filled else { return }
        busy = true
        error = nil
        field = nil
        defer { busy = false }
        guard CoralAPI.normalize(server) != nil else {
            error = SignInError(field: .server, message: "Please enter a valid server address")
            return
        }
        do {
            try await app.signIn(server: server, username: username, password: password)
        } catch APIError.unreachable {
            error = SignInError(field: .server, message: "Can’t reach this server")
        } catch APIError.unauthorized {
            error = SignInError(field: .password, message: "Username or password is incorrect")
        } catch APIError.needsSetup {
            error = SignInError(field: .server, message: "This server hasn’t been set up yet. Use Coral’s web UI to complete setup.")
        } catch {
            console("sign in failed: \(error)")
            self.error = SignInError(field: nil, message: "Something went wrong signing you in. Check your server logs for details.")
        }
    }

    /// R18Login's wash: a warm glow from the top over the ground, with the dot grid.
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

    /// R18LoginSigningIn: an 18pt ring inside the button.
    private struct Spinner: View {
        @State private var turning = false
        var body: some View {
            ZStack {
                Circle().strokeBorder(SignInView.onCoral.opacity(0.3), lineWidth: 2.5)
                Circle().inset(by: 1.25).trim(from: 0, to: 0.25).stroke(SignInView.onCoral, style: StrokeStyle(lineWidth: 2.5, lineCap: .butt))
                    .rotationEffect(.degrees(turning ? 360 : 0))
            }
            // The board's span is 18px plus its 2.5px border on each side (content-box): 23pt outside.
            .frame(width: 23, height: 23)
            .onAppear { withAnimation(.linear(duration: 0.8).repeatForever(autoreverses: false)) { turning = true } }
            .accessibilityHidden(true)
        }
    }
}

/// Raised from the avatar beside search: who you are, theme, stream quality, sign out.
struct AccountSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent

    var body: some View {
        @Bindable var app = app
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 14) {
                Text(String(app.username.prefix(1)).uppercased()).font(.system(size: 22, weight: .semibold)).foregroundStyle(Theme.onCoral)
                    .frame(width: 52, height: 52).background(Circle().fill(accent.coral))
                VStack(alignment: .leading, spacing: 1) {
                    Text(app.username).font(.system(size: 20, weight: .semibold))
                    Text(app.server).font(.system(size: 13)).foregroundStyle(Theme.dim).lineLimit(1)
                }
            }
            .padding(.bottom, 18)
            .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
            label("Appearance")
            Segmented(options: ThemeChoice.allCases, selection: $app.theme)
            label("Streaming")
            Segmented(options: StreamQuality.allCases, selection: $app.quality)
            Button { app.signOut() } label: {
                Text("Sign out").font(.system(size: 17, weight: .semibold)).foregroundStyle(accent.coral)
                    .frame(maxWidth: .infinity).frame(height: 52)
                    .overlay(Capsule().strokeBorder(Theme.line))
            }
            .buttonStyle(PressStyle())
            .padding(.top, 26)
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 24).padding(.top, 28)
        .presentationDetents([.height(420)])
        .presentationDragIndicator(.visible)
        .presentationBackground { Rectangle().fill(.ultraThinMaterial).overlay(Theme.glass) }
        .presentationCornerRadius(28)
    }

    private func label(_ s: String) -> some View {
        Text(s).font(.system(size: 13)).foregroundStyle(Theme.dim).padding(.top, 18).padding(.bottom, 8)
    }
}

struct Segmented<T: RawRepresentable & Hashable>: View where T.RawValue == String {
    @Environment(Accent.self) private var accent
    let options: [T]
    @Binding var selection: T
    @Namespace private var ns

    var body: some View {
        HStack(spacing: 0) {
            ForEach(options, id: \.self) { o in
                Button { withAnimation(.spring(response: 0.3, dampingFraction: 0.85)) { selection = o } } label: {
                    Text(o.rawValue).font(.system(size: 15, weight: o == selection ? .semibold : .regular))
                        .foregroundStyle(o == selection ? Theme.onCoral : Theme.dim)
                        .frame(maxWidth: .infinity).frame(height: 36)
                        .background {
                            if o == selection { RoundedRectangle(cornerRadius: 11, style: .continuous).fill(accent.coral).matchedGeometryEffect(id: "seg", in: ns) }
                        }
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(o == selection ? .isSelected : [])
            }
        }
        .padding(3)
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.edge))
    }
}
