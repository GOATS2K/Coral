import SwiftUI

// MARK: Building blocks

/// Large-title page over the dot grid, cards 16pt from the edges and 24pt apart.
struct SettingsPage<Content: View>: View {
    var largeTitle = true
    @ViewBuilder let content: Content
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) { content }
                .padding(.horizontal, 16).padding(.top, 16).padding(.bottom, 40)
        }
        .scrollContentBackground(.hidden)
        .background { AppBackground(active: false).ignoresSafeArea() }
        .navigationBarTitleDisplayMode(largeTitle ? .large : .inline)
        .foregroundStyle(Theme.fg)
    }
}

enum SettingsColor {
    /// Card: white .07 with a white .1 ring on dark; white .62 with an ink .07 ring on light.
    static let card = Color(UIColor { $0.userInterfaceStyle == .light ? .white.withAlphaComponent(0.62) : .white.withAlphaComponent(0.07) })
    static let ring = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.07) : .white.withAlphaComponent(0.1) })
    static let line = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.098) : .white.withAlphaComponent(0.14) })
    static let tile = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.082) : .white.withAlphaComponent(0.12) })
    /// The card's colour as an opaque fill, for rows that slide over a swipe action (Sessions).
    static let cardOpaque = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0xF4F6F8) : UIColor(hex: 0x20252C) })
    /// Row values and footnotes.
    static let value = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x5B6673) : UIColor(hex: 0xB0B9C4) })
}

struct SettingsCard<Content: View>: View {
    @ViewBuilder let content: Content
    var footer: (() -> String)? = nil

    init(@ViewBuilder content: () -> Content, footer: (() -> String)? = nil) {
        self.content = content()
        self.footer = footer
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            VStack(spacing: 0) { content }
                .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SettingsColor.card))
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SettingsColor.ring, lineWidth: 1))
                .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            if let footer {
                Text(footer()).font(.footnote).foregroundStyle(SettingsColor.value).padding(.horizontal, 16)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}

struct SettingsSection<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content
    init(_ title: String, @ViewBuilder content: () -> Content) { self.title = title; self.content = content() }
    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accessoryDim).padding(.horizontal, 16)
                .accessibilityAddTraits(.isHeader)
            content
        }
    }
}

struct SettingsSeparator: View {
    var inset: CGFloat
    var body: some View { SettingsColor.line.frame(height: 0.5).padding(.leading, inset) }
}

struct Chevron: View {
    var body: some View {
        Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(SettingsColor.value)
            .accessibilityHidden(true)
    }
}

/// 52pt row: optional 30pt icon tile, title, value, chevron; hairline under all but the last row.
struct SettingsLink<Destination: View>: View {
    @Environment(\.dynamicTypeSize) private var size
    @ScaledMetric(relativeTo: .body) private var tile: CGFloat = 30
    var icon: String? = nil
    let title: String
    var value: String? = nil
    var last = false
    /// The title stops growing here: "recommendations" at the largest size is wider than an iPhone SE.
    var largest = DynamicTypeSize.accessibility5
    /// Set while offline for a row that needs the server: drawn at .4, and a tap
    /// calls this instead of opening the page.
    var offline: (() -> Void)? = nil
    @ViewBuilder let destination: () -> Destination

    var body: some View {
        VStack(spacing: 0) {
            if let offline {
                Button(action: offline) { row.opacity(0.4) }
                    .buttonStyle(RowStyle())
            } else {
                NavigationLink { destination() } label: { row }
                    .buttonStyle(RowStyle())
            }
            if !last { SettingsSeparator(inset: icon == nil || size.isAccessibilitySize ? 16 : 58) }
        }
    }

    @ViewBuilder private var iconTile: some View {
        if let icon {
            Image(systemName: icon).font(.subheadline).dynamicTypeSize(...DynamicTypeSize.accessibility1)
                .frame(width: min(tile, 44), height: min(tile, 44))
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(SettingsColor.tile))
        }
    }

    private var row: some View {
        HStack(spacing: 12) {
            // Larger Text (HIG): at accessibility sizes the title has the whole width, under the icon and the chevron,
            // and the value goes under it.
            if size.isAccessibilitySize {
                VStack(alignment: .leading, spacing: 2) {
                    if icon != nil { HStack { iconTile; Spacer(); Chevron() }.padding(.bottom, 4) }
                    Text(title).font(.body).dynamicTypeSize(...largest)
                    if let value { Text(value).font(.body).foregroundStyle(SettingsColor.value) }
                }
                .multilineTextAlignment(.leading)
                if icon == nil { Spacer(minLength: 8) }
            } else {
                iconTile
                // A long title (Hidden from recommendations next to its count) wraps rather than cuts off (HIG).
                Text(title).font(.body).lineLimit(2).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 8)
                if let value { Text(value).font(.body).foregroundStyle(SettingsColor.value).lineLimit(1).fixedSize() }
            }
            if icon == nil || !size.isAccessibilitySize { Chevron() }
        }
        .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
    }
}

/// A number with − and +; under its title at the accessibility sizes.
struct SettingsStepperRow: View {
    let title: String
    let text: String
    let label: String
    @Binding var value: Int
    let range: ClosedRange<Int>
    var body: some View {
        LargeTextRow {
            Text(title).font(.body)
        } trailing: {
            HStack(spacing: 8) {
                Text(text).font(.body).monospacedDigit().fixedSize()
                PlusMinus(label: label, value: $value, range: range)
            }
        }
        .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
    }
}

struct SettingsValueRow: View {
    let title: String
    let value: String
    var last = false
    /// About: a long press copies the value (as iOS Settings › General › About), and digits line up.
    var copyable = false
    var body: some View {
        VStack(spacing: 0) {
            ViewThatFits(in: .horizontal) {
                HStack {
                    Text(title).font(.body).lineLimit(1)
                    Spacer()
                    valueText.lineLimit(1)
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(.body)
                    valueText
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
            .accessibilityElement(children: .combine)
            if !last { SettingsSeparator(inset: 16) }
        }
    }

    @ViewBuilder private var valueText: some View {
        let text = Text(value).font(.body).foregroundStyle(SettingsColor.value)
        if copyable { text.monospacedDigit().textSelection(.enabled) } else { text }
    }
}

/// About: the app's and the server's version, "0.2.0 · 4e4eeea · 16 Dec 2026" (version, short commit, commit date).
/// The Server value is "Offline", "Older version" or "Unknown" when it can't be read, and nil (an empty row of the
/// same height) while it loads.
struct AboutSection: View {
    let app: String
    let server: String?
    var body: some View {
        SettingsSection("About") {
            SettingsCard {
                SettingsValueRow(title: "App", value: app, copyable: true)
                SettingsValueRow(title: "Server", value: server ?? "", last: true, copyable: true)
            }
        }
    }
}

/// A checklist like iOS Settings: the chosen row gets an accent checkmark.
struct Checklist<T: RawRepresentable & Hashable>: View where T.RawValue == String {
    @Environment(Accent.self) private var accent
    let options: [T]
    @Binding var selection: T
    var body: some View {
        ForEach(Array(options.enumerated()), id: \.element) { i, o in
            VStack(spacing: 0) {
                Button { selection = o } label: {
                    HStack {
                        Text(o.rawValue).font(.body)
                        Spacer()
                        if o == selection { Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(accent.coral) }
                    }
                    .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                }
                .buttonStyle(RowStyle())
                .accessibilityAddTraits(o == selection ? .isSelected : [])
                if i < options.count - 1 { SettingsSeparator(inset: 16) }
            }
        }
    }
}

/// "now", "5 min ago", "2 h ago", "yesterday", "4 days ago", "3 weeks ago", "2 months ago".
func ago(_ date: Date, now: Date = .now) -> String {
    let s = max(0, now.timeIntervalSince(date))
    switch s {
    case ..<60: return "now"
    case ..<3600: return "\(Int(s / 60)) min ago"
    case ..<86_400: return "\(Int(s / 3600)) h ago"
    case ..<172_800: return "yesterday"
    case ..<(86_400 * 14): return "\(Int(s / 86_400)) days ago"
    case ..<(86_400 * 60): return "\(Int(s / (86_400 * 7))) weeks ago"
    default:
        let m = Int(s / (86_400 * 30))
        return m < 24 ? "\(m) months ago" : "\(m / 12) years ago"
    }
}

